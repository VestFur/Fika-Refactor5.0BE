using FikaServer.Models.Fika.WebSocket;
using FikaServer.Services.Cache;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Ws;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Servers.Ws;

namespace FikaServer.Helpers;

[Injectable]
public class PlayerRelationsHelper(ISptLogger<PlayerRelationsHelper> logger,
    PlayerRelationsService playerRelationsService, SaveServer saveServer,
    SptWebSocketConnectionHandler webSocketHandler, FriendRequestsService friendRequestsService)
{
    /// <summary>
    /// 获取玩家的好友列表
    /// </summary>
    /// <param name="profileId"></param>
    /// <returns>好友列表</returns>
    public List<string> GetFriendsList(MongoId profileId)
    {
        // 调用方可能在遍历返回的列表时剔除过期好友。
        return playerRelationsService.GetFriendsSnapshot(profileId);
    }

    public void RemoveInvalidFriend(MongoId profileId, string invalidId)
    {
        playerRelationsService.RemoveFriendValue(profileId, invalidId);
    }

    /// <summary>
    /// 移除一条好友关系
    /// </summary>
    /// <param name="fromProfileId">发起请求的 profileId</param>
    /// <param name="toProfileId">目标 profileId</param>
    /// <exception cref="NotImplementedException"></exception>
    public void RemoveFriend(MongoId fromProfileId, MongoId toProfileId)
    {
        var (removedFrom, removedTo, targetExists) =
            playerRelationsService.RemoveFriend(fromProfileId, toProfileId);
        if (!removedFrom)
        {
            logger.Warning($"{fromProfileId} tried to remove {toProfileId} from their friend list unsuccessfully");
        }

        // 另一个档案可能已被删除。从调用方移除过期好友
        // 不得为该档案创建幽灵记录。
        if (targetExists && !removedTo)
        {
            logger.Warning($"{toProfileId} tried to remove {fromProfileId} from their friend list unsuccessfully");
        }

        if (saveServer.GetProfiles().TryGetValue(fromProfileId, out var profile) &&
            profile.ProfileInfo != null && profile.CharacterData?.PmcData?.Info != null)
        {
            webSocketHandler.SendMessageAsync(toProfileId, new WsFriendListRemove()
            {
                EventIdentifier = new(),
                EventType = NotificationEventType.youAreRemovedFromFriendList,
                Profile = profile.ToFriendData()
            });
        }
    }

    /// <summary>
    /// 获取玩家的屏蔽列表
    /// </summary>
    /// <param name="profileId"></param>
    /// <returns>屏蔽列表</returns>
    public List<string> GetIgnoreList(MongoId profileId)
    {
        return playerRelationsService.GetIgnoreSnapshot(profileId);
    }

    /// <summary>
    /// 返回屏蔽了该玩家的玩家列表
    /// </summary>
    /// <param name="profileId">要检查的玩家</param>
    /// <returns>屏蔽该玩家的玩家列表</returns>
    /// <exception cref="NotImplementedException"></exception>
    public List<string> GetInIgnoreList(MongoId profileId)
    {
        return playerRelationsService.GetIgnoredBy(profileId);
    }

    public bool RemoveFriendRequest(MongoId from, MongoId to, ERemoveFriendReason reason)
    {
        if (!friendRequestsService.HasFriendRequest(from, to, out var response))
        {
            logger.Error($"{from} tried to remove a friend request from {to} but it doesn't exist. Reason: {reason}");
            return false;
        }

        friendRequestsService.RemoveFriendRequest(response!);

        switch (reason)
        {
            case ERemoveFriendReason.Accept:
                {
                    var profile = saveServer.GetProfile(to);
                    webSocketHandler.SendMessageAsync(from, new WsFriendListRemove()
                    {
                        EventIdentifier = new(),
                        EventType = NotificationEventType.friendListRequestAccept,
                        Profile = profile.ToFriendData()
                    });
                }
                break;
            case ERemoveFriendReason.Cancel:
                {
                    var profile = saveServer.GetProfile(from);
                    webSocketHandler.SendMessageAsync(to, new WsFriendListRemove()
                    {
                        EventIdentifier = new(),
                        EventType = NotificationEventType.friendListRequestCancel,
                        Profile = profile.ToFriendData()
                    });
                }
                break;
            case ERemoveFriendReason.Decline:
                {
                    var profile = saveServer.GetProfile(to);
                    webSocketHandler.SendMessageAsync(from, new WsFriendListRemove()
                    {
                        EventIdentifier = new(),
                        EventType = NotificationEventType.friendListRequestDecline,
                        Profile = profile.ToFriendData()
                    });
                }
                break;
        }

        return true;
    }

    /// <summary>
    /// 将新关系加入缓存并保存
    /// </summary>
    /// <param name="from"></param>
    /// <param name="to"></param>
    public void AddFriend(MongoId from, MongoId to)
    {
        playerRelationsService.AddFriend(from, to);
    }

    public void AddToIgnoreList(MongoId from, MongoId to)
    {
        if (!playerRelationsService.AddIgnore(from, to))
        {
            logger.Warning($"{from} already has {to} in their ignore list");
            return;
        }

        var profile = saveServer.GetProfile(from);
        ArgumentNullException.ThrowIfNull(profile);

        webSocketHandler.SendMessageAsync(to, new WsIgnoreListAdd()
        {
            EventIdentifier = new(),
            EventType = NotificationEventType.youAreAddToIgnoreList,
            Id = from,
            Profile = profile.ToFriendData()
        });
    }

    public void RemoveFromIgnoreList(MongoId from, MongoId to)
    {
        if (!playerRelationsService.RemoveIgnore(from, to))
        {
            logger.Warning($"{from} tried to remove {to} from their ignore list but it was unsuccesful");
            return;
        }

        var profile = saveServer.GetProfile(from);
        ArgumentNullException.ThrowIfNull(profile);

        webSocketHandler.SendMessageAsync(to, new WsIgnoreListAdd()
        {
            EventIdentifier = new(),
            EventType = NotificationEventType.youAreRemoveFromIgnoreList,
            Id = from,
            Profile = profile.ToFriendData()
        });
    }

    public enum ERemoveFriendReason
    {
        Accept,
        Cancel,
        Decline
    }
}
