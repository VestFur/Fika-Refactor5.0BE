using Fika.Core.Networking.LiteNetLib.Utils;

namespace Fika.Core.Networking.Packets.Generic.SubPackets;

public sealed class RawProfilePayload
{
	public int OriginalLength;

	public byte[] Compressed;

	public void WriteTo(NetDataWriter writer)
	{
		writer.Put(OriginalLength);
		if (OriginalLength != 0)
		{
			writer.PutByteArray(Compressed);
		}
	}
}
