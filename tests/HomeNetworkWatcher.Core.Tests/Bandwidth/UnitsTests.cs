using HomeNetworkWatcher.Core.Bandwidth;

namespace HomeNetworkWatcher.Core.Tests.Bandwidth;

[TestClass]
public sealed class UnitsTests
{
    [TestMethod]
    [DataRow(0d, "0 B")]
    [DataRow(-5d, "0 B")]
    [DataRow(1023d, "1023 B")]
    [DataRow(1024d, "1 KB")]
    [DataRow(1536d, "1.5 KB")]
    [DataRow(12.5 * 1024 * 1024, "12.5 MB")]
    [DataRow(150d * 1024 * 1024, "150 MB")]
    [DataRow(1.234 * 1024 * 1024 * 1024, "1.23 GB")]
    [DataRow(3d * 1024 * 1024 * 1024 * 1024 * 1024, "3072 TB")]
    public void ByteCount_Formatted_UsesBinaryStepsAndThreeDigits(double bytes, string expected)
    {
        Assert.AreEqual(expected, Units.Bytes(bytes));
    }

    [TestMethod]
    [DataRow(0d, "0 bps")]
    [DataRow(12.5, "100 bps")]
    [DataRow(125d, "1 Kbps")]
    [DataRow(125_000d, "1 Mbps")]
    [DataRow(1_562_500d, "12.5 Mbps")]
    [DataRow(37_500_000d, "300 Mbps")]
    [DataRow(125_000_000d, "1 Gbps")]
    [DataRow(-1d, "0 bps")]
    public void BytesPerSecond_FormattedAsSpeed_ShowsBitsPerSecond(double bytesPerSecond, string expected)
    {
        Assert.AreEqual(expected, Units.Speed(bytesPerSecond));
    }
}
