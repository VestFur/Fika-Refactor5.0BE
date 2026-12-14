using System;
using Fika.Core.Main.Players;
using Fika.Core.Networking.LiteNetLib.Utils;
using Fika.Core.Networking.Pooling;

namespace Fika.Core.Networking.Packets.Generic.SubPackets;

public sealed class CharacterSyncAckPacket : IPoolSubPacket, IDisposable
{
	public ushort Version;

	private CharacterSyncAckPacket()
	{
	}

	public static CharacterSyncAckPacket CreateInstance()
	{
		return new CharacterSyncAckPacket();
	}

	public static CharacterSyncAckPacket FromValue(ushort version)
	{
		CharacterSyncAckPacket packet = GenericSubPacketPoolManager.Instance.GetPacket<CharacterSyncAckPacket>(EGenericSubPacketType.CharacterSyncAck);
		packet.Version = version;
		return packet;
	}

	public void Serialize(NetDataWriter writer)
	{
		writer.Put(Version);
	}

	public void Deserialize(NetDataReader reader)
	{
		Version = reader.GetUShort();
	}

	public void Execute(FikaPlayer player = null)
	{
		(FikaSingleton<FikaClient>.Instantiated ? FikaSingleton<FikaClient>.Instance : null)?.NoteCharacterSyncAck(Version);
	}

	public void Dispose()
	{
		Version = 0;
	}
}
