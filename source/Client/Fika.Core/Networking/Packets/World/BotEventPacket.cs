namespace Fika.Core.Networking.Packets.World;

/// <summary>
/// BK (analysis/icebreaker-blackdivision)：客机把自己本机 <c>HandlerBotsEvent.OnTrigger</c>
/// 已经抬升的 botEvent id 交给主机，由主机在自己的 <c>GlobalEventDispatcher</c> 上按原生形状重放。
/// <para>
/// 原生 <c>HandlerBotsEvent</c> 不使用 <c>TriggerEvent</c> 里的 origin player / 位置 / 载荷，
/// 它只把 <c>_botsEventId</c> 交给 <c>GlobalEventDispatcher.OnEvent(string)</c>，因此本数据包
/// 只携带这一个 id。
/// </para>
/// <para>
/// 线路兼容性：这是一个新的数据包类型。Fika 的 LiteNetLib 分发以类型名的 CRC16 为键，
/// 未知键会在反序列化时抛异常，因此不认识它的对端无法忽略它；兼容性闸门就是握手，
/// <see cref="FikaProtocol.Revision"/> 随本数据包一起提升。
/// </para>
/// </summary>
public struct BotEventPacket : INetSerializable
{
    /// <summary>客机 <c>HandlerBotsEvent._botsEventId</c> 的字符串（轮机房为 hides0..hides3）。</summary>
    public string EventId;

    public void Serialize(NetDataWriter writer)
    {
        writer.Put(EventId ?? string.Empty);
    }

    public void Deserialize(NetDataReader reader)
    {
        // 事件 id 是短字符串（hides0..hides3）；限制长度，避免对端投喂超大长度。
        EventId = reader.GetString(64);
    }
}
