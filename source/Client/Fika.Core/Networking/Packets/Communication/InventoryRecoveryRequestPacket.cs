namespace Fika.Core.Networking.Packets.Communication;

/// <summary>
/// 客机在库存操作回执丢失/超时后请求主机下发当前玩家的权威库存快照。
/// </summary>
public struct InventoryRecoveryRequestPacket : INetSerializable
{
    public int NetId;
    public ushort RequestId;

    public void Serialize(NetDataWriter writer)
    {
        writer.Put(NetId);
        writer.Put(RequestId);
    }

    public void Deserialize(NetDataReader reader)
    {
        NetId = reader.GetInt();
        RequestId = reader.GetUShort();
    }
}
