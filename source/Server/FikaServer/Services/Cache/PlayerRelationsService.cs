using FikaServer.Models.Fika;
using FikaServer.Models.Fika.Config;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Utils;
using System.Collections.Concurrent;

namespace FikaServer.Services.Cache;

[Injectable(InjectionType.Singleton)]
public class PlayerRelationsService(ProfileHelper profileHelper, FikaPaths fikaPaths, JsonUtil jsonUtil, ISptLogger<PlayerRelationsService> logger)
{
    private const int SaveDebounceMilliseconds = 300;
    private readonly string _playerRelationsFullPath = fikaPaths.DatabasePath;
    private ConcurrentDictionary<MongoId, FikaPlayerRelations> _playerRelations = [];
    // ConcurrentDictionary 只保护字典结构；Friends/Ignore 仍是普通 List，
    // 因此内层列表的读写、序列化快照与反向索引都由这把锁保护。
    private readonly object _relationsLock = new();
    // 串行化实际写盘，避免后台防抖写与启动阶段的直接写互相覆盖。
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private readonly object _saveTimerLock = new();
    private Timer? _saveTimer;
    // 被屏蔽者 -> 屏蔽他的 profile 集合；由 _relationsLock 保护，
    // 让 GetInIgnoreList 不再每次扫描所有 profile。
    private readonly Dictionary<string, HashSet<string>> _ignoredBy = new(StringComparer.Ordinal);

    public List<MongoId> Keys
    {
        get
        {
            lock (_relationsLock)
            {
                return [.. _playerRelations.Keys];
            }
        }
    }

    public List<FikaPlayerRelations> Values
    {
        get
        {
            lock (_relationsLock)
            {
                return [.. _playerRelations.Values];
            }
        }
    }

    public async Task OnPreLoad()
    {
        if (!Directory.Exists(_playerRelationsFullPath))
        {
            Directory.CreateDirectory(_playerRelationsFullPath);
        }

        var file = $"{_playerRelationsFullPath}/playerRelations.json";
        if (!File.Exists(file))
        {
            await SaveProfileRelationsAsync();
        }
        else
        {
            var loaded = await jsonUtil.DeserializeFromFileAsync<ConcurrentDictionary<MongoId, FikaPlayerRelations>>(file)
                ?? throw new InvalidOperationException("Could not deserialize player relations!");
            lock (_relationsLock)
            {
                _playerRelations = loaded;
                RebuildIgnoredByUnsafe();
            }
        }
    }

    public async Task OnPostLoad()
    {
        var profiles = profileHelper.GetProfiles();
        var shouldSave = false;

        lock (_relationsLock)
        {
            // 已删除的账号不得留下关系记录。尤其是，
            // 否则 GetFriendsList 可能会遇到过期的好友，并在
            // 尝试清理调用方列表时重新创建该记录。
            foreach (var profileId in _playerRelations.Keys)
            {
                if (!profiles.ContainsKey(profileId) && _playerRelations.TryRemove(profileId, out _))
                {
                    shouldSave = true;
                }
            }

            foreach (var profileId in profiles.Keys)
            {
                if (!_playerRelations.TryGetValue(profileId, out var value))
                {
                    value = new FikaPlayerRelations();
                    if (!_playerRelations.TryAdd(profileId, value))
                    {
                        logger.Error($"Failed to add {profileId} to relations database");
                        continue;
                    }
                    shouldSave = true;

                    continue;
                }

                var Friends = value.Friends;

                foreach (var friend in Friends.ToList())
                {
                    if (!friend.TryParseMongoId(out var friendId) || !profiles.ContainsKey(friendId))
                    {
                        Friends.Remove(friend);
                        shouldSave = true;
                    }
                }

                var Ignored = value.Ignore;

                foreach (var ignore in Ignored.ToList())
                {
                    if (!ignore.TryParseMongoId(out var ignoredId) || !profiles.ContainsKey(ignoredId))
                    {
                        Ignored.Remove(ignore);
                        shouldSave = true;
                    }
                }
            }

            RebuildIgnoredByUnsafe();
        }

        if (shouldSave)
        {
            await SaveProfileRelationsAsync();
        }
    }

    /// <summary>
    /// 把整份关系文件的写入合并到后台（短时间内的多次变更只写最后一次），
    /// 不再在好友/屏蔽操作的请求线程上同步重写整份 JSON。
    /// </summary>
    public void SaveProfileRelations()
    {
        ScheduleSave();
    }

    public async Task SaveProfileRelationsAsync()
    {
        await _saveGate.WaitAsync();
        try
        {
            string json;
            lock (_relationsLock)
            {
                json = jsonUtil.Serialize(_playerRelations, true);
            }

            await File.WriteAllTextAsync($"{_playerRelationsFullPath}/playerRelations.json", json);
        }
        finally
        {
            _saveGate.Release();
        }
    }

    private void ScheduleSave()
    {
        lock (_saveTimerLock)
        {
            _saveTimer ??= new Timer(static state => ((PlayerRelationsService)state!).FlushScheduled(), this,
                Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _saveTimer.Change(SaveDebounceMilliseconds, Timeout.Infinite);
        }
    }

    private void FlushScheduled()
    {
        _ = FlushScheduledAsync();
    }

    private async Task FlushScheduledAsync()
    {
        try
        {
            await SaveProfileRelationsAsync();
        }
        catch (Exception exception)
        {
            logger.Error("Failed to save player relations", exception);
        }
    }

    public FikaPlayerRelations GetStoredValue(string profileId)
    {
        bool added = false;
        FikaPlayerRelations relations;
        lock (_relationsLock)
        {
            if (_playerRelations.TryGetValue(profileId, out var existing))
            {
                return existing;
            }

            relations = new FikaPlayerRelations();
            if (_playerRelations.TryAdd(profileId, relations))
            {
                added = true;
            }
            else
            {
                logger.Error($"Failed to add {profileId} to relations database");
                relations = _playerRelations[profileId];
            }
        }

        if (added)
        {
            SaveProfileRelations();
        }

        return relations;
    }

    public bool TryGetStoredValue(MongoId profileId, out FikaPlayerRelations? value)
    {
        lock (_relationsLock)
        {
            return _playerRelations.TryGetValue(profileId, out value);
        }
    }

    public void StoreValue(MongoId profileId, FikaPlayerRelations value)
    {
        bool added;
        lock (_relationsLock)
        {
            added = _playerRelations.TryAdd(profileId, value);
            if (added)
            {
                IndexIgnoreListUnsafe(profileId, value);
            }
        }

        if (!added)
        {
            logger.Error($"Failed to add {profileId} to relations database");
            return;
        }

        SaveProfileRelations();
    }

    /// <summary>好友列表快照。与原 GetStoredValue 一样，缺失时创建空记录。</summary>
    public List<string> GetFriendsSnapshot(MongoId profileId)
    {
        bool added = false;
        List<string> snapshot;
        lock (_relationsLock)
        {
            snapshot = [.. GetOrCreateUnsafe(profileId, ref added).Friends];
        }

        if (added)
        {
            SaveProfileRelations();
        }

        return snapshot;
    }

    /// <summary>屏蔽列表快照。与原 GetStoredValue 一样，缺失时创建空记录。</summary>
    public List<string> GetIgnoreSnapshot(MongoId profileId)
    {
        bool added = false;
        List<string> snapshot;
        lock (_relationsLock)
        {
            snapshot = [.. GetOrCreateUnsafe(profileId, ref added).Ignore];
        }

        if (added)
        {
            SaveProfileRelations();
        }

        return snapshot;
    }

    /// <summary>返回屏蔽了该 profile 的玩家列表（走反向索引）。</summary>
    public List<string> GetIgnoredBy(MongoId profileId)
    {
        string key = profileId;
        lock (_relationsLock)
        {
            if (_ignoredBy.TryGetValue(key, out var ignorers))
            {
                return [.. ignorers];
            }

            return [];
        }
    }

    public bool RemoveFriendValue(MongoId profileId, string invalidId)
    {
        bool added = false;
        bool removed;
        lock (_relationsLock)
        {
            removed = GetOrCreateUnsafe(profileId, ref added).Friends.Remove(invalidId);
        }

        if (added || removed)
        {
            SaveProfileRelations();
        }

        return removed;
    }

    /// <summary>
    /// 移除一对好友关系。目标档案不存在时不为其创建幽灵记录；
    /// 返回目标档案是否存在，便于调用方保留原来的告警日志。
    /// </summary>
    public (bool RemovedFrom, bool RemovedTo, bool TargetExists) RemoveFriend(MongoId fromProfileId, MongoId toProfileId)
    {
        bool addedFrom = false;
        bool removedFrom;
        var removedTo = false;
        var targetExists = false;

        lock (_relationsLock)
        {
            var fromRelations = GetOrCreateUnsafe(fromProfileId, ref addedFrom);
            removedFrom = fromRelations.Friends.Remove(toProfileId);

            // 另一个档案可能已被删除。从调用方移除过期好友
            // 不得为该档案创建幽灵记录。
            if (_playerRelations.TryGetValue(toProfileId, out var toRelations))
            {
                targetExists = true;
                removedTo = toRelations.Friends.Remove(fromProfileId);
            }
        }

        if (addedFrom || removedFrom || removedTo)
        {
            SaveProfileRelations();
        }

        return (removedFrom, removedTo, targetExists);
    }

    public void AddFriend(MongoId fromProfileId, MongoId toProfileId)
    {
        bool added = false;
        lock (_relationsLock)
        {
            var fromRelations = GetOrCreateUnsafe(fromProfileId, ref added);
            if (!fromRelations.Friends.Contains(toProfileId))
            {
                fromRelations.Friends.Add(toProfileId);
            }

            var toRelations = GetOrCreateUnsafe(toProfileId, ref added);
            if (!toRelations.Friends.Contains(fromProfileId))
            {
                toRelations.Friends.Add(fromProfileId);
            }
        }

        SaveProfileRelations();
    }

    /// <summary>加入屏蔽列表；返回 false 表示该玩家已被屏蔽。</summary>
    public bool AddIgnore(MongoId fromProfileId, MongoId toProfileId)
    {
        bool added = false;
        bool addedIgnore;
        lock (_relationsLock)
        {
            var relations = GetOrCreateUnsafe(fromProfileId, ref added);
            if (relations.Ignore.Contains(toProfileId))
            {
                addedIgnore = false;
            }
            else
            {
                relations.Ignore.Add(toProfileId);
                AddIgnoredByUnsafe(fromProfileId, toProfileId);
                addedIgnore = true;
            }
        }

        if (added || addedIgnore)
        {
            SaveProfileRelations();
        }

        return addedIgnore;
    }

    /// <summary>移出屏蔽列表；返回 false 表示该玩家本来不在屏蔽列表里。</summary>
    public bool RemoveIgnore(MongoId fromProfileId, MongoId toProfileId)
    {
        bool added = false;
        bool removed;
        lock (_relationsLock)
        {
            var relations = GetOrCreateUnsafe(fromProfileId, ref added);
            removed = relations.Ignore.Remove(toProfileId);
            if (removed)
            {
                RemoveIgnoredByUnsafe(fromProfileId, toProfileId);
            }
        }

        if (added || removed)
        {
            SaveProfileRelations();
        }

        return removed;
    }

    private FikaPlayerRelations GetOrCreateUnsafe(MongoId profileId, ref bool added)
    {
        if (_playerRelations.TryGetValue(profileId, out var relations))
        {
            return relations;
        }

        relations = new FikaPlayerRelations();
        if (_playerRelations.TryAdd(profileId, relations))
        {
            added = true;
            return relations;
        }

        logger.Error($"Failed to add {profileId} to relations database");
        return _playerRelations[profileId];
    }

    private void IndexIgnoreListUnsafe(MongoId profileId, FikaPlayerRelations relations)
    {
        string ignorer = profileId;
        foreach (var ignored in relations.Ignore)
        {
            if (string.IsNullOrEmpty(ignored))
            {
                continue;
            }

            if (!_ignoredBy.TryGetValue(ignored, out var ignorers))
            {
                ignorers = new HashSet<string>(StringComparer.Ordinal);
                _ignoredBy[ignored] = ignorers;
            }

            ignorers.Add(ignorer);
        }
    }

    private void AddIgnoredByUnsafe(MongoId fromProfileId, MongoId toProfileId)
    {
        string ignorer = fromProfileId;
        string ignored = toProfileId;
        if (!_ignoredBy.TryGetValue(ignored, out var ignorers))
        {
            ignorers = new HashSet<string>(StringComparer.Ordinal);
            _ignoredBy[ignored] = ignorers;
        }

        ignorers.Add(ignorer);
    }

    private void RemoveIgnoredByUnsafe(MongoId fromProfileId, MongoId toProfileId)
    {
        string ignorer = fromProfileId;
        string ignored = toProfileId;
        if (!_ignoredBy.TryGetValue(ignored, out var ignorers))
        {
            return;
        }

        ignorers.Remove(ignorer);
        if (ignorers.Count == 0)
        {
            _ignoredBy.Remove(ignored);
        }
    }

    private void RebuildIgnoredByUnsafe()
    {
        _ignoredBy.Clear();
        foreach (var relations in _playerRelations)
        {
            IndexIgnoreListUnsafe(relations.Key, relations.Value);
        }
    }
}
