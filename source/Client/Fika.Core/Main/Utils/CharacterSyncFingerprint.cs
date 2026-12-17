using System;
using System.Collections.Generic;
using EFT;
using Fika.Core.Main.Components;

namespace Fika.Core.Main.Utils;

/// <summary>
/// 角色同步的小确认包所用的名册指纹。
/// 指纹只覆盖 netId + ProfileId + ControllerId + FirstOperationId；
/// 主机和客机必须用同一套算法，且按 netId 排序后再计算。
/// </summary>
internal static class CharacterSyncFingerprint
{
    private const ulong Offset = 14695981039346656037UL;
    private const ulong Prime = 1099511628211UL;

    internal static ulong ComputeFromCoopHandler(CoopHandler handler, IEnumerable<int> expectedIds, out int missing)
    {
        missing = 0;
        if (handler == null || expectedIds == null)
        {
            return Offset;
        }

        List<int> ids = new();
        foreach (int netId in expectedIds)
        {
            ids.Add(netId);
        }
        ids.Sort();

        ulong hash = Offset;
        AppendInt(ref hash, ids.Count);
        foreach (int netId in ids)
        {
            if (!handler.TryGetCharacterSyncIdentity(netId, out string profileId, out MongoID controllerId,
                    out ushort firstOperationId))
            {
                missing++;
                AppendEntry(ref hash, netId, string.Empty, default, 0);
                continue;
            }
            AppendEntry(ref hash, netId, profileId, controllerId, firstOperationId);
        }
        return hash;
    }

    private static void AppendEntry(ref ulong hash, int netId, string profileId, MongoID controllerId,
        ushort firstOperationId)
    {
        AppendInt(ref hash, netId);
        AppendString(ref hash, profileId);
        AppendString(ref hash, controllerId.ToString());
        AppendUInt(ref hash, firstOperationId);
    }

    private static void AppendInt(ref ulong hash, int value)
    {
        AppendUInt(ref hash, unchecked((uint)value));
    }

    private static void AppendUInt(ref ulong hash, uint value)
    {
        for (int i = 0; i < 4; i++)
        {
            AppendByte(ref hash, (byte)(value >> (i * 8)));
        }
    }

    private static void AppendString(ref ulong hash, string value)
    {
        if (value == null)
        {
            AppendInt(ref hash, -1);
            return;
        }

        AppendInt(ref hash, value.Length);
        for (int i = 0; i < value.Length; i++)
        {
            AppendUInt(ref hash, value[i]);
        }
    }

    private static void AppendByte(ref ulong hash, byte value)
    {
        hash ^= value;
        hash *= Prime;
    }
}
