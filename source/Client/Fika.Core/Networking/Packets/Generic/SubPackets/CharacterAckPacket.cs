using System;
using Fika.Core.Main.Players;
using Fika.Core.Networking.LiteNetLib.Utils;
using Fika.Core.Networking.Pooling;

namespace Fika.Core.Networking.Packets.Generic.SubPackets;

public sealed class CharacterAckPacket : IPoolSubPacket, IDisposable
{
	public int NetId;

	private CharacterAckPacket()
	{
	}

	public static CharacterAckPacket CreateInstance()
	{
		return new CharacterAckPacket();
	}

	public static CharacterAckPacket FromValue(int netId)
	{
		CharacterAckPacket packet = GenericSubPacketPoolManager.Instance.GetPacket<CharacterAckPacket>(EGenericSubPacketType.CharacterAck);
		packet.NetId = netId;
		return packet;
	}

	public void Serialize(NetDataWriter writer)
	{
		writer.Put(NetId);
	}

	public void Deserialize(NetDataReader reader)
	{
		NetId = reader.GetInt();
	}

	public void Execute(FikaPlayer player = null)
	{
		(FikaSingleton<FikaClient>.Instantiated ? FikaSingleton<FikaClient>.Instance : null)?.OnCharacterAckReceived(NetId);
	}

	public void Dispose()
	{
		NetId = 0;
	}
}
