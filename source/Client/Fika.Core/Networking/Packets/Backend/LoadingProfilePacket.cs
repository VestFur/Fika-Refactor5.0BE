using System.Collections.Generic;
using EFT;
using Fika.Core.Networking.Packets.Generic.SubPackets;

namespace Fika.Core.Networking.Packets.Backend;

public sealed class LoadingProfilePacket : INetSerializable
{
    public Dictionary<Profile, bool> Profiles;

    /// <summary>
    /// 主机侧缓存的可复用原始字节，不参与线格式；缺失时回退到 PutProfile。
    /// </summary>
    public Dictionary<Profile, RawProfilePayload> RawProfiles;

    public void Deserialize(NetDataReader reader)
    {
        var count = reader.GetInt();
        if (count > 0)
        {
            Profiles = new(count);
            for (var i = 0; i < count; i++)
            {
                var profile = reader.GetProfile();
                var isLeader = reader.GetBool();
                Profiles.Add(profile, isLeader);
            }
        }
    }

    public void Serialize(NetDataWriter writer)
    {
        if (Profiles != null)
        {
            var count = Profiles.Count;
            writer.Put(count);
            if (count > 0)
            {
                foreach (var kvp in Profiles)
                {
                    if (RawProfiles != null && RawProfiles.TryGetValue(kvp.Key, out var raw) && raw != null && raw.Compressed != null)
                    {
                        raw.WriteTo(writer);
                    }
                    else
                    {
                        writer.PutProfile(kvp.Key);
                    }
                    writer.Put(kvp.Value);
                }
            }
            return;
        }

        writer.Put(0);
    }
}
