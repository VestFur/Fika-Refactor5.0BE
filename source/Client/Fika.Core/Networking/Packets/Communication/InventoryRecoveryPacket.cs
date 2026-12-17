using EFT;
using Fika.Core.Main.Utils;

namespace Fika.Core.Networking.Packets.Communication;

/// <summary>
/// 主机对 <see cref="InventoryRecoveryRequestPacket"/> 的答复：该玩家的完整权威库存。
/// 客机在恢复期间应用它，覆盖因回执丢失而分叉的本地物品栏。
/// </summary>
public struct InventoryRecoveryPacket : INetSerializable
{
    public int NetId;
    public ushort RequestId;
    public InventoryDescriptor Descriptor;

    public void Serialize(NetDataWriter writer)
    {
        writer.Put(NetId);
        writer.Put(RequestId);
        writer.PutEFTInventoryDescriptor(Descriptor);
    }

    public void Deserialize(NetDataReader reader)
    {
        NetId = reader.GetInt();
        RequestId = reader.GetUShort();
        Descriptor = reader.GetEFTInventoryDescriptor();
    }
}
