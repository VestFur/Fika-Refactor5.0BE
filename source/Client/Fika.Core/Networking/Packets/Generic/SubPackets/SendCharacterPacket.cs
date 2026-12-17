using System;
using Fika.Core.Main.Components;
using Fika.Core.Main.Players;
using Fika.Core.Main.Utils;
using Fika.Core.Networking.LiteNetLib.Utils;
using Fika.Core.Networking.Pooling;
using UnityEngine;

namespace Fika.Core.Networking.Packets.Generic.SubPackets;

public sealed class SendCharacterPacket : IPoolSubPacket, IDisposable
{
	public PlayerInfoPacket PlayerInfoPacket;

	public bool IsAlive;

	public bool IsAI;

	public Vector3 Position;

	public int NetId;

	public RevivalState RevivalState;

	private SendCharacterPacket()
	{
	}

	public static SendCharacterPacket CreateInstance()
	{
		return new SendCharacterPacket();
	}

	public static SendCharacterPacket FromValue(PlayerInfoPacket playerInfoPacket, bool isAlive, bool isAi, Vector3 position, int netId, RevivalState? revivalState = null)
	{
		SendCharacterPacket packet = GenericSubPacketPoolManager.Instance.GetPacket<SendCharacterPacket>(EGenericSubPacketType.SendCharacter);
		packet.PlayerInfoPacket = playerInfoPacket;
		packet.IsAlive = isAlive;
		packet.IsAI = isAi;
		packet.Position = position;
		packet.NetId = netId;
		packet.RevivalState = revivalState ?? new RevivalState
		{
			IsAlive = isAlive,
			BleedoutRemaining = -1f
		};
		return packet;
	}

	public void Execute(FikaPlayer player = null)
	{
		CoopHandler coopHandler = FikaSingleton<IFikaNetworkManager>.Instance.CoopHandler;
		if (coopHandler != null)
		{
			FikaGlobals.LogWarning($"[CharSync] applying character netId={NetId} profile={PlayerInfoPacket.Profile?.ProfileId} isAI={IsAI} alive={IsAlive} raw={PlayerInfoPacket.RawProfile != null}", "Execute");
			if (FikaBackendUtils.IsServer && FikaSingleton<FikaServer>.Instantiated)
			{
				FikaSingleton<FikaServer>.Instance.CacheRawCharacterPayload(NetId, PlayerInfoPacket.RawProfile);
			}
			coopHandler.RecordCharacterSyncIdentity(NetId, PlayerInfoPacket.Profile, PlayerInfoPacket.ControllerId,
				PlayerInfoPacket.FirstOperationId);
			coopHandler.QueueProfile(PlayerInfoPacket.Profile, PlayerInfoPacket.HealthByteArray, Position, NetId, IsAlive, IsAI, PlayerInfoPacket.ControllerId, PlayerInfoPacket.FirstOperationId, PlayerInfoPacket.IsZombie, PlayerInfoPacket.ItemId, PlayerInfoPacket.ControllerType, RevivalState, PlayerInfoPacket.IsStationary);
			if (FikaBackendUtils.IsClient && FikaSingleton<FikaClient>.Instantiated)
			{
				FikaSingleton<FikaClient>.Instance.MaybeConfirmCharacterRoster("character " + NetId);
			}
		}
	}

	public void Deserialize(NetDataReader reader)
	{
		PlayerInfoPacket = reader.GetPlayerInfoPacket();
		IsAlive = reader.GetBool();
		IsAI = reader.GetBool();
		Position = reader.GetUnmanaged<Vector3>();
		NetId = reader.GetInt();
		RevivalState.Deserialize(reader);
	}

	public void Serialize(NetDataWriter writer)
	{
		writer.PutPlayerInfoPacket(PlayerInfoPacket);
		writer.Put(IsAlive);
		writer.Put(IsAI);
		writer.PutUnmanaged(Position);
		writer.Put(NetId);
		RevivalState.Serialize(writer);
	}

	public void Dispose()
	{
		PlayerInfoPacket = default;
		IsAlive = false;
		IsAI = false;
		Position = default;
		NetId = 0;
		RevivalState = default;
	}
}
