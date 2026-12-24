using System.Buffers.Binary;
using System.Net;
using System.Text;

namespace HomeNetworkWatcher.Core.Discovery;

/// <summary>Just enough DNS to ask "what is the name of this address?" (a PTR query) and read the answer.</summary>
public static class DnsCodec
{
    public const ushort TypePtr = 12;

    public static string ReverseName(IPAddress address)
    {
        var b = address.GetAddressBytes();
        return $"{b[3]}.{b[2]}.{b[1]}.{b[0]}.in-addr.arpa";
    }

    public static byte[] BuildPtrQuery(IPAddress address, ushort id)
    {
        var bytes = new List<byte>(64);
        Span<byte> header = stackalloc byte[12];
        BinaryPrimitives.WriteUInt16BigEndian(header, id);
        BinaryPrimitives.WriteUInt16BigEndian(header[4..], 1); // one question
        bytes.AddRange(header.ToArray());
        foreach (var label in ReverseName(address).Split('.'))
        {
            bytes.Add((byte)label.Length);
            bytes.AddRange(Encoding.ASCII.GetBytes(label));
        }

        bytes.Add(0);
        bytes.AddRange([0, (byte)TypePtr, 0, 1]); // PTR, class IN
        return bytes.ToArray();
    }

    /// <summary>
    /// Returns the PTR name answered for <paramref name="address"/>, looking in every section because mDNS
    /// responders sometimes put it under "additional". Null if the reply is malformed or has none.
    /// </summary>
    public static string? ParsePtrAnswer(ReadOnlySpan<byte> message, IPAddress address)
    {
        try
        {
            if (message.Length < 12 || (message[2] & 0x80) == 0)
            {
                return null; // not a response
            }

            var questions = BinaryPrimitives.ReadUInt16BigEndian(message[4..]);
            var records = BinaryPrimitives.ReadUInt16BigEndian(message[6..])
                + BinaryPrimitives.ReadUInt16BigEndian(message[8..])
                + BinaryPrimitives.ReadUInt16BigEndian(message[10..]);
            var offset = 12;
            for (var i = 0; i < questions; i++)
            {
                ReadName(message, ref offset);
                offset += 4;
            }

            var wanted = ReverseName(address);
            string? first = null;
            for (var i = 0; i < records; i++)
            {
                var owner = ReadName(message, ref offset);
                var type = BinaryPrimitives.ReadUInt16BigEndian(message[offset..]);
                var length = BinaryPrimitives.ReadUInt16BigEndian(message[(offset + 8)..]);
                offset += 10;
                if (offset + length > message.Length)
                {
                    return first;
                }

                if (type == TypePtr)
                {
                    var rdata = offset;
                    var target = ReadName(message, ref rdata);
                    if (string.Equals(owner, wanted, StringComparison.OrdinalIgnoreCase))
                    {
                        return target;
                    }

                    first ??= target;
                }

                offset += length;
            }

            return first;
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or IndexOutOfRangeException or InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>Reads a possibly compressed name and moves <paramref name="offset"/> past it.</summary>
    internal static string ReadName(ReadOnlySpan<byte> message, ref int offset)
    {
        var labels = new List<string>();
        var position = offset;
        var jumped = false;
        for (var hops = 0; hops < 64; hops++)
        {
            var length = message[position];
            if (length == 0)
            {
                if (!jumped)
                {
                    offset = position + 1;
                }

                return string.Join('.', labels);
            }

            if ((length & 0xC0) == 0xC0)
            {
                var pointer = ((length & 0x3F) << 8) | message[position + 1];
                if (!jumped)
                {
                    offset = position + 2;
                }

                jumped = true;
                position = pointer;
                continue;
            }

            labels.Add(Encoding.UTF8.GetString(message.Slice(position + 1, length)));
            position += length + 1;
        }

        throw new InvalidDataException("Name has too many parts.");
    }
}
