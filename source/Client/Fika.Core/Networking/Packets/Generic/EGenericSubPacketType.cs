namespace Fika.Core.Networking.Packets.Generic;

public enum EGenericSubPacketType : byte
{
	ClientExtract,
	ClientConnected,
	ClientDisconnected,
	ExfilCountdown,
	UpdateBackendData,
	SecretExfilFound,
	BorderZone,
	Mine,
	DisarmTripwire,
	MuffledState,
	SpawnBTR,
	CharacterSync,
	InventoryOperation,
	OperationCallback,
	Ping,
	SendCharacter,
	SyncableItem,
	SpawnAI,
	DialogEntry,
	CharacterAck,
	CharacterSyncAck
}
