using System;
using Fika.Core.Networking.Packets;
using Fika.Core.Networking.Packets.Generic;
using Fika.Core.Networking.Packets.Generic.SubPackets;

namespace Fika.Core.Networking.Pooling;

internal sealed class GenericSubPacketPoolManager : BasePacketPoolManager<EGenericSubPacketType, IPoolSubPacket>
{
	public static GenericSubPacketPoolManager Instance { get; } = new GenericSubPacketPoolManager();

	public static void Release()
	{
		Instance.ClearPool();
	}

	private GenericSubPacketPoolManager()
	{
		_subPacketFactories = new Func<IPoolSubPacket>[21]
		{
			ClientExtract.CreateInstance,
			ClientConnected.CreateInstance,
			ClientDisconnected.CreateInstance,
			ExfilCountdown.CreateInstance,
			UpdateBackendData.CreateInstance,
			SecretExfilFound.CreateInstance,
			BorderZoneEvent.CreateInstance,
			MineEvent.CreateInstance,
			DisarmTripwire.CreateInstance,
			MuffledState.CreateInstance,
			BtrSpawn.CreateInstance,
			CharacterSyncPacket.CreateInstance,
			InventoryPacket.CreateInstance,
			OperationCallbackPacket.CreateInstance,
			PingPacket.CreateInstance,
			SendCharacterPacket.CreateInstance,
			SyncableItemPacket.CreateInstance,
			SpawnAI.CreateInstance,
			DialogEntryPacket.CreateInstance,
			CharacterAckPacket.CreateInstance,
			CharacterSyncAckPacket.CreateInstance
		};
	}
}
