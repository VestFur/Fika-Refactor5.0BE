using System;
using Fika.Core.Networking.Packets.Communication;
using Fika.Core.Networking.Packets.Generic;

namespace Fika.Core.Networking;

/// <summary>
/// Fika 的 LiteNetLib 通道规划。通道 0 承载普通的游戏/生态同步流量，
/// 通道 1 只承载库存操作、操作回执和权威库存恢复流量。控制通道在
/// <c>LiteNetManager.PollEvents</c> 中优先处理，避免 30 秒确认定时器
/// 被每帧最大网络事件预算或 bot 状态洪流拖到超时。
/// </summary>
internal static class FikaChannels
{
    internal const byte Control = 1;

    internal static bool IsControl(EGenericSubPacketType type) =>
        type == EGenericSubPacketType.InventoryOperation ||
        type == EGenericSubPacketType.OperationCallback;

    internal static byte ForGeneric(EGenericSubPacketType type) =>
        IsControl(type) ? Control : (byte)0;

    internal static byte For<T>(ref T packet) where T : INetSerializable
    {
        var type = typeof(T);
        if (type == typeof(InventoryResyncPacket) ||
            type == typeof(ResyncInventoryIdPacket) ||
            type == typeof(InventoryRecoveryRequestPacket) ||
            type == typeof(InventoryRecoveryPacket))
        {
            return Control;
        }

        return 0;
    }
}
