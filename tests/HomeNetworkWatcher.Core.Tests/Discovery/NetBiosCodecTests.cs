using System.Buffers.Binary;
using System.Text;
using HomeNetworkWatcher.Core.Discovery;

namespace HomeNetworkWatcher.Core.Tests.Discovery;

[TestClass]
public sealed class NetBiosCodecTests
{
    [TestMethod]
    public void Id_NodeStatusRequestBuilt_HasWildcardNameAndNbstatQuestion()
    {
        var request = NetBiosCodec.BuildNodeStatusRequest(0xBEEF);

        Assert.HasCount(50, request);
        Assert.AreEqual(0xBEEF, BinaryPrimitives.ReadUInt16BigEndian(request));
        Assert.AreEqual(1, BinaryPrimitives.ReadUInt16BigEndian(request.AsSpan(4)), "one question");
        Assert.AreEqual(32, request[12], "encoded name length");
        Assert.AreEqual((byte)'C', request[13], "'*' high nibble");
        Assert.AreEqual((byte)'K', request[14], "'*' low nibble");
        Assert.IsTrue(request.AsSpan(15, 30).ToArray().All(b => b == (byte)'A'), "the rest of the name is zero bytes, encoded as 'A'");
        Assert.AreEqual(0, request[45]);
        Assert.AreEqual(0x21, BinaryPrimitives.ReadUInt16BigEndian(request.AsSpan(46)), "NBSTAT");
        Assert.AreEqual(0x01, BinaryPrimitives.ReadUInt16BigEndian(request.AsSpan(48)), "class IN");
    }

    [TestMethod]
    public void ReplyWithGroupAndUniqueNames_Parsed_ReturnsUniqueComputerName()
    {
        var reply = NodeStatusReply(
            ("WORKGROUP", 0x00, true),
            ("DESKTOP-ABC", 0x20, false),
            ("DESKTOP-ABC", 0x00, false));

        Assert.AreEqual("DESKTOP-ABC", NetBiosCodec.ParseComputerName(reply));
    }

    [TestMethod]
    public void ReplyWithOnlyServerName_Parsed_FallsBackToIt()
    {
        var reply = NodeStatusReply(("WORKGROUP", 0x00, true), ("NAS-BOX", 0x20, false));

        Assert.AreEqual("NAS-BOX", NetBiosCodec.ParseComputerName(reply));
    }

    [TestMethod]
    public void ReplyWithOnlyGroupNames_Parsed_ReturnsNull()
    {
        var reply = NodeStatusReply(("WORKGROUP", 0x00, true), ("WORKGROUP", 0x1E, true));

        Assert.IsNull(NetBiosCodec.ParseComputerName(reply));
    }

    [TestMethod]
    public void RequestInsteadOfReply_Parsed_ReturnsNull()
    {
        Assert.IsNull(NetBiosCodec.ParseComputerName(NetBiosCodec.BuildNodeStatusRequest(1)));
    }

    [TestMethod]
    public void ReplyCutShortAnywhere_Parsed_ReturnsNullWithoutThrowing()
    {
        var full = NodeStatusReply(("DESKTOP-ABC", 0x00, false));

        // The last name ends 18 bytes after the count byte; any cut before that leaves no usable name.
        for (var length = 0; length < full.Length; length++)
        {
            Assert.IsNull(NetBiosCodec.ParseComputerName(full.AsSpan(0, length)), $"cut at {length} bytes");
        }
    }

    private static byte[] NodeStatusReply(params (string Name, byte Suffix, bool Group)[] names)
    {
        var bytes = new List<byte> { 0x12, 0x34, 0x84, 0x00, 0, 0, 0, 1, 0, 0, 0, 0 };
        var request = NetBiosCodec.BuildNodeStatusRequest(0);
        bytes.AddRange(request.AsSpan(12, 34).ToArray()); // the same encoded '*' name
        bytes.AddRange([0x00, 0x21, 0x00, 0x01, 0, 0, 0, 0]);
        var dataLength = 1 + (names.Length * 18);
        bytes.AddRange([(byte)(dataLength >> 8), (byte)dataLength, (byte)names.Length]);
        foreach (var (name, suffix, group) in names)
        {
            bytes.AddRange(Encoding.ASCII.GetBytes(name.PadRight(15)));
            bytes.Add(suffix);
            bytes.AddRange([group ? (byte)0x84 : (byte)0x04, 0x00]);
        }

        return bytes.ToArray();
    }
}
