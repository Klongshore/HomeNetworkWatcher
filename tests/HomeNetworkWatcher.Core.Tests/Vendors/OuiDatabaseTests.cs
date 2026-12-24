using HomeNetworkWatcher.Core.Vendors;

namespace HomeNetworkWatcher.Core.Tests.Vendors;

[TestClass]
public sealed class OuiDatabaseTests
{
    private const string Sample =
        "3C2EF9\tApple, Inc.\n" +
        "\n" +
        "not a vendor line\n" +
        "12345\tToo Short\n" +
        "001122\t   \n" +
        "0019E0\tTP-LINK TECHNOLOGIES CO.,LTD.\n";

    [TestMethod]
    public void TextWithBlankAndMalformedLines_Parsed_KeepsOnlyValidEntries()
    {
        var database = OuiDatabase.Parse(new StringReader(Sample));

        Assert.AreEqual(2, database.Count);
    }

    [TestMethod]
    public void ListedAddress_LookedUp_ReturnsShortVendorName()
    {
        var database = OuiDatabase.Parse(new StringReader(Sample));

        Assert.AreEqual("Apple", database.Lookup("3c:2e:f9:12:34:56"));
        Assert.AreEqual("TP-Link Technologies", database.Lookup("00:19:e0:00:00:01"));
    }

    [TestMethod]
    public void UnlistedAddress_LookedUp_ReturnsNull()
    {
        var database = OuiDatabase.Parse(new StringReader(Sample));

        Assert.IsNull(database.Lookup("aa:bb:cc:00:00:01"));
    }

    [TestMethod]
    [DataRow("Apple, Inc.", "Apple")]
    [DataRow("TP-LINK TECHNOLOGIES CO.,LTD.", "TP-Link Technologies")]
    [DataRow("Espressif Inc.", "Espressif")]
    [DataRow("XEROX CORPORATION", "Xerox")]
    [DataRow("Nintendo Co.,Ltd", "Nintendo")]
    [DataRow("Samsung Electronics Co.,Ltd", "Samsung Electronics")]
    [DataRow("Raspberry Pi Trading Ltd", "Raspberry Pi Trading")]
    [DataRow("AVM GmbH", "AVM")]
    [DataRow("HP INC.", "HP")]
    [DataRow("Sonos, Inc.", "Sonos")]
    [DataRow("Intel Corporate", "Intel Corporate")]
    [DataRow("LG Electronics", "LG Electronics")]
    public void RegistryName_Shortened_DropsCompanySuffixesAndShouting(string registered, string expected)
    {
        Assert.AreEqual(expected, OuiDatabase.ShortName(registered));
    }

    [TestMethod]
    public void BundledList_Loaded_HasTheFullRegistryAndFindsApple()
    {
        var database = OuiDatabase.LoadBundled();

        Assert.IsGreaterThan(30000, database.Count);
        Assert.AreEqual("Apple", database.Lookup("3c:2e:f9:00:00:01"));
        Assert.AreEqual("Espressif", database.Lookup("00:4b:12:00:00:01"));
    }
}
