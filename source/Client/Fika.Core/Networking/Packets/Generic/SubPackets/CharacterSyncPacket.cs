using System;
using System.Collections.Generic;
using Fika.Core.Main.Players;
using Fika.Core.Main.Utils;
using Fika.Core.Networking.LiteNetLib.Utils;
using Fika.Core.Networking.Pooling;

namespace Fika.Core.Networking.Packets.Generic.SubPackets;

public sealed class CharacterSyncPacket : IPoolSubPacket, IDisposable
{
	public ushort Version;

	public List<int> PlayerIds = new List<int>(32);

	private CharacterSyncPacket()
	{
	}

	public static CharacterSyncPacket CreateInstance()
	{
		return new CharacterSyncPacket();
	}

	public static CharacterSyncPacket FromValue(Dictionary<int, FikaPlayer> players)
	{
		CharacterSyncPacket packet = GenericSubPacketPoolManager.Instance.GetPacket<CharacterSyncPacket>(EGenericSubPacketType.CharacterSync);
		packet.Version = CharacterSyncVersion.Next();
		foreach (var (item, _) in players)
		{
			packet.PlayerIds.Add(item);
		}
		return packet;
	}

	public void Deserialize(NetDataReader reader)
	{
		Version = reader.GetUShort();
		ushort uShort = reader.GetUShort();
		if (uShort > 0)
		{
			for (int i = 0; i < uShort; i++)
			{
				PlayerIds.Add(reader.GetInt());
			}
		}
	}

	public void Serialize(NetDataWriter writer)
	{
		writer.Put(Version);
		writer.Put((ushort)PlayerIds.Count);
		foreach (int playerId in PlayerIds)
		{
			writer.Put(playerId);
		}
	}

	public void Execute(FikaPlayer player = null)
	{
		FikaClient fikaClient = (FikaSingleton<FikaClient>.Instantiated ? FikaSingleton<FikaClient>.Instance : null);
		if (!(fikaClient == null))
		{
			_ = FikaBackendUtils.IsClient;
			fikaClient.OnCharacterSyncPacketReceived(this);
		}
	}

	public void Dispose()
	{
		PlayerIds.Clear();
	}
}
