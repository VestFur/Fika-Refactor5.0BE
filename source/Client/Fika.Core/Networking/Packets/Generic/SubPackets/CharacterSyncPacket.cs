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

	public ulong Fingerprint;

	/// <summary>
	/// 仅在赛前加载屏障期间要求客机回指纹确认；开局后角色表只做低频刷新。
	/// </summary>
	public bool RequiresConfirmation;

	public List<int> PlayerIds = new List<int>(32);

	private CharacterSyncPacket()
	{
	}

	public static CharacterSyncPacket CreateInstance()
	{
		return new CharacterSyncPacket();
	}

	public static CharacterSyncPacket FromValue(Dictionary<int, FikaPlayer> players, bool requiresConfirmation,
		ulong fingerprint)
	{
		CharacterSyncPacket packet = GenericSubPacketPoolManager.Instance.GetPacket<CharacterSyncPacket>(EGenericSubPacketType.CharacterSync);
		packet.Fingerprint = fingerprint;
		packet.Version = CharacterSyncVersion.ForFingerprint(packet.Fingerprint);
		packet.RequiresConfirmation = requiresConfirmation;
		List<int> ids = new(players.Count);
		foreach (int item in players.Keys)
		{
			ids.Add(item);
		}
		ids.Sort();
		foreach (int item in ids)
		{
			packet.PlayerIds.Add(item);
		}
		return packet;
	}

	public void Deserialize(NetDataReader reader)
	{
		Version = reader.GetUShort();
		Fingerprint = reader.GetULong();
		RequiresConfirmation = reader.GetBool();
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
		writer.Put(Fingerprint);
		writer.Put(RequiresConfirmation);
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
		Fingerprint = 0;
		RequiresConfirmation = false;
	}
}
