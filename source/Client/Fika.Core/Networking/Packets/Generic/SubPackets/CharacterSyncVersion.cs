namespace Fika.Core.Networking.Packets.Generic.SubPackets;

internal static class CharacterSyncVersion
{
	private static ushort _current;
	private static ulong _lastFingerprint;
	private static bool _hasFingerprint;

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

	/// <summary>
	/// 内容不变时保持同一个版本号，避免主机每秒重发表导致客机永远在追新的 ack 版本。
	/// </summary>
	internal static ushort ForFingerprint(ulong fingerprint)
	{
		if (!_hasFingerprint || fingerprint != _lastFingerprint)
		{
			_hasFingerprint = true;
			_lastFingerprint = fingerprint;
			return Next();
		}
		return _current;
	}
}
