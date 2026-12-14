using EFT;

namespace Fika.Core.Networking.Packets.Generic.SubPackets;

public struct PlayerInfoPacket
{
	public Profile Profile;

	public RawProfilePayload RawProfile;

	public MongoID ControllerId;

	public MongoID? ItemId;

	public byte[] HealthByteArray;

	public ushort FirstOperationId;

	public EHandsControllerType ControllerType;

	public bool IsStationary;

	public bool IsZombie;
}
