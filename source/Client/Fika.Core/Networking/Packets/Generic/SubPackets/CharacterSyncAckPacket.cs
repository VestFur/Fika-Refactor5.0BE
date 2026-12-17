using System;
using Fika.Core.Main.Players;
using Fika.Core.Networking.LiteNetLib.Utils;
using Fika.Core.Networking.Pooling;

namespace Fika.Core.Networking.Packets.Generic.SubPackets;

public sealed class CharacterSyncAckPacket : IPoolSubPacket, IDisposable
{
	public ushort Version;

	public ulong Fingerprint;

	private CharacterSyncAckPacket()
	{
	}

	public static CharacterSyncAckPacket CreateInstance()
	{
		return new CharacterSyncAckPacket();
	}

	public static CharacterSyncAckPacket FromValue(ushort version, ulong fingerprint)
	{
		CharacterSyncAckPacket packet = GenericSubPacketPoolManager.Instance.GetPacket<CharacterSyncAckPacket>(EGenericSubPacketType.CharacterSyncAck);
		packet.Version = version;
		packet.Fingerprint = fingerprint;
		return packet;
	}

	public void Serialize(NetDataWriter writer)
	{
		writer.Put(Version);
		writer.Put(Fingerprint);
	}

	public void Deserialize(NetDataReader reader)
	{
		Version = reader.GetUShort();
		Fingerprint = reader.GetULong();
	}

	public void Execute(FikaPlayer player = null)
	{
		(FikaSingleton<FikaClient>.Instantiated ? FikaSingleton<FikaClient>.Instance : null)?.NoteCharacterSyncAck(Version);
	}

	public void Dispose()
	{
		Version = 0;
		Fingerprint = 0;
	}
}
