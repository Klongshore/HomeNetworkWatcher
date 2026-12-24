using System.Buffers.Binary;
using System.Net;
using System.Text;
using HomeNetworkWatcher.Core.Discovery;

namespace HomeNetworkWatcher.Core.Tests.Discovery;

[TestClass]
public sealed class DnsCodecTests
{
    private static readonly IPAddress Phone = IPAddress.Parse("192.168.1.20");

    [TestMethod]
    public void Ipv4Address_ReverseNamed_ReversesOctetsUnderInAddrArpa()
    {
        Assert.AreEqual("20.1.168.192.in-addr.arpa", DnsCodec.ReverseName(Phone));
    }

    [TestMethod]
    public void Address_PtrQueryBuilt_HasHeaderQuestionAndPtrType()
    {
        var query = DnsCodec.BuildPtrQuery(Phone, 0x1234);

        Assert.AreEqual(0x1234, BinaryPrimitives.ReadUInt16BigEndian(query));
        Assert.AreEqual(0, BinaryPrimitives.ReadUInt16BigEndian(query.AsSpan(2)), "flags: a plain query");
        Assert.AreEqual(1, BinaryPrimitives.ReadUInt16BigEndian(query.AsSpan(4)), "one question");
        Assert.AreEqual(0, BinaryPrimitives.ReadUInt16BigEndian(query.AsSpan(6)));

        var offset = 12;
        Assert.AreEqual("20.1.168.192.in-addr.arpa", DnsCodec.ReadName(query, ref offset));
        Assert.AreEqual(DnsCodec.TypePtr, BinaryPrimitives.ReadUInt16BigEndian(query.AsSpan(offset)));
        Assert.AreEqual(1, BinaryPrimitives.ReadUInt16BigEndian(query.AsSpan(offset + 2)), "class IN");
        Assert.AreEqual(query.Length, offset + 4);
    }

    [TestMethod]
    public void AnswerWithCompressedOwner_Parsed_ReturnsPtrName()
    {
        var reply = new DnsReply(answers: 1);
        reply.Question(Phone);
        reply.Pointer(12).Record(DnsCodec.TypePtr, Name("Sams-iPhone", "local"));

        Assert.AreEqual("Sams-iPhone.local", DnsCodec.ParsePtrAnswer(reply.ToArray(), Phone));
    }

    [TestMethod]
    public void PtrOnlyInAdditionalSectionWithCompressedTarget_Parsed_ReturnsPtrName()
    {
        var reply = new DnsReply(answers: 1, additional: 1);
        reply.Question(Phone);
        var printerName = reply.Length;
        reply.Labels("printer", "local").Record(1, [192, 168, 1, 30]);
        var localLabel = printerName + 1 + "printer".Length;
        var target = Name("Office-Printer").SkipLast(1).Concat(new byte[] { 0xC0, (byte)localLabel }).ToArray();
        reply.Pointer(12).Record(DnsCodec.TypePtr, target);

        Assert.AreEqual("Office-Printer.local", DnsCodec.ParsePtrAnswer(reply.ToArray(), Phone));
    }

    [TestMethod]
    public void PtrsForSeveralAddresses_Parsed_ReturnsTheOneAskedFor()
    {
        var reply = new DnsReply(answers: 2, questions: 0);
        reply.Labels("30", "1", "168", "192", "in-addr", "arpa").Record(DnsCodec.TypePtr, Name("Other", "local"));
        reply.Labels("20", "1", "168", "192", "in-addr", "arpa").Record(DnsCodec.TypePtr, Name("Sams-iPhone", "local"));

        Assert.AreEqual("Sams-iPhone.local", DnsCodec.ParsePtrAnswer(reply.ToArray(), Phone));
    }

    [TestMethod]
    public void QueryInsteadOfReply_Parsed_ReturnsNull()
    {
        Assert.IsNull(DnsCodec.ParsePtrAnswer(DnsCodec.BuildPtrQuery(Phone, 7), Phone));
    }

    [TestMethod]
    public void ReplyCutShortAnywhere_Parsed_ReturnsNullWithoutThrowing()
    {
        var reply = new DnsReply(answers: 1);
        reply.Question(Phone);
        reply.Pointer(12).Record(DnsCodec.TypePtr, Name("Sams-iPhone", "local"));
        var full = reply.ToArray();

        for (var length = 0; length < full.Length; length++)
        {
            Assert.IsNull(DnsCodec.ParsePtrAnswer(full.AsSpan(0, length), Phone), $"cut at {length} bytes");
        }
    }

    [TestMethod]
    public void NamePointingAtItself_Parsed_ReturnsNull()
    {
        var reply = new DnsReply(answers: 0, questions: 1);
        reply.Pointer(12);

        Assert.IsNull(DnsCodec.ParsePtrAnswer(reply.ToArray(), Phone));
    }

    private static byte[] Name(params string[] labels)
    {
        var bytes = new List<byte>();
        foreach (var label in labels)
        {
            bytes.Add((byte)label.Length);
            bytes.AddRange(Encoding.ASCII.GetBytes(label));
        }

        bytes.Add(0);
        return bytes.ToArray();
    }

    /// <summary>Writes a DNS response by hand, one piece at a time.</summary>
    private sealed class DnsReply
    {
        private readonly List<byte> _bytes = [];

        public DnsReply(int answers, int additional = 0, int questions = -1)
        {
            _bytes.AddRange([0x00, 0x00, 0x84, 0x00]); // id 0, response + authoritative
            Count(questions < 0 ? (answers > 0 ? 1 : 0) : questions);
            Count(answers);
            Count(0);
            Count(additional);
        }

        public int Length => _bytes.Count;

        public DnsReply Question(IPAddress address)
        {
            Labels(DnsCodec.ReverseName(address).Split('.'));
            Count(DnsCodec.TypePtr);
            Count(1);
            return this;
        }

        public DnsReply Labels(params string[] labels)
        {
            _bytes.AddRange(Name(labels));
            return this;
        }

        public DnsReply Pointer(int offset)
        {
            _bytes.AddRange([(byte)(0xC0 | (offset >> 8)), (byte)offset]);
            return this;
        }

        public DnsReply Record(ushort type, byte[] data)
        {
            Count(type);
            Count(0x8001); // class IN with the mDNS cache-flush bit
            _bytes.AddRange([0, 0, 0x0E, 0x10]); // TTL
            Count(data.Length);
            _bytes.AddRange(data);
            return this;
        }

        public byte[] ToArray() => _bytes.ToArray();

        private void Count(int value) => _bytes.AddRange([(byte)(value >> 8), (byte)value]);
    }
}
