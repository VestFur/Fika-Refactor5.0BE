namespace Fika.Core.Networking.Packets.Generic.SubPackets;

internal static class CharacterSyncVersion
{
	private static ushort _current;

	internal static ushort Current => _current;

	internal static ushort Next()
	{
		_current++;
		if (_current == 0)
		{
			_current = 1;
		}
		return _current;
	}
}
