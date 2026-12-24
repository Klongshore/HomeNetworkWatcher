using System.Buffers.Binary;
using System.Text;

namespace HomeNetworkWatcher.Core.Discovery;

/// <summary>NetBIOS "node status" request and reply (UDP 137): how Windows PCs and NAS boxes say their name.</summary>
public static class NetBiosCodec
{
    public static byte[] BuildNodeStatusRequest(ushort id)
    {
        var bytes = new byte[12 + 34 + 4];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, id);
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(4), 1); // one question
        bytes[12] = 32;
        var name = new byte[16];
        name[0] = (byte)'*';
        for (var i = 0; i < 16; i++)
        {
            bytes[13 + (i * 2)] = (byte)('A' + (name[i] >> 4));
            bytes[14 + (i * 2)] = (byte)('A' + (name[i] & 0x0F));
        }

        bytes[45] = 0;
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(46), 0x21); // NBSTAT
        BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(48), 0x01); // IN
        return bytes;
    }

    /// <summary>The computer name in a node status reply: its first unique name of type 0x00.</summary>
    public static string? ParseComputerName(ReadOnlySpan<byte> message)
    {
        try
        {
            if (message.Length < 12 + 2 + 10 + 1 || (message[2] & 0x80) == 0)
            {
                return null;
            }

            var offset = 12;
            if ((message[offset] & 0xC0) == 0xC0)
            {
                offset += 2;
            }
            else
            {
                offset += message[offset] + 2; // length byte, encoded name, terminating zero
            }

            offset += 10; // type, class, ttl, data length
            var count = message[offset++];
            string? fallback = null;
            for (var i = 0; i < count && offset + 18 <= message.Length; i++, offset += 18)
            {
                var name = Encoding.ASCII.GetString(message.Slice(offset, 15)).TrimEnd(' ', '\0');
                var suffix = message[offset + 15];
                var isGroup = (message[offset + 16] & 0x80) != 0;
                if (suffix == 0x00 && !isGroup && name.Length > 0)
                {
                    return name;
                }

                if (suffix == 0x20 && !isGroup && name.Length > 0)
                {
                    fallback ??= name;
                }
            }

            return fallback;
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            return null;
        }
    }
}
