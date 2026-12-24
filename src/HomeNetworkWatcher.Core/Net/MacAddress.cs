using System.Globalization;

namespace HomeNetworkWatcher.Core.Net;

/// <summary>Helpers for 48-bit MAC (hardware) addresses, kept as lowercase "aa:bb:cc:dd:ee:ff" text.</summary>
public static class MacAddress
{
    /// <summary>Formats raw bytes; returns null unless there are exactly six.</summary>
    public static string? Format(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != 6)
        {
            return null;
        }

        return string.Join(":", bytes.ToArray().Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));
    }

    /// <summary>Accepts "AA-BB-CC-DD-EE-FF", "aa:bb:cc:dd:ee:ff" or "aabbccddeeff".</summary>
    public static string? Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var hex = new string(text.Where(Uri.IsHexDigit).ToArray());
        var separators = text.Count(c => c is ':' or '-' or '.');
        if (hex.Length != 12 || hex.Length + separators != text.Trim().Length)
        {
            return null;
        }

        var bytes = Convert.FromHexString(hex);
        return Format(bytes);
    }

    public static byte[] ToBytes(string mac) => Convert.FromHexString(mac.Replace(":", "", StringComparison.Ordinal));

    /// <summary>
    /// True for addresses a device makes up itself (the "locally administered" bit), which is what phones,
    /// tablets and laptops use for Wi-Fi privacy. They can't be looked up in the vendor list.
    /// </summary>
    public static bool IsRandomized(string mac) => (ToBytes(mac)[0] & 0x02) != 0;

    /// <summary>
    /// True for addresses that can belong to one device on the network: not all zeros,
    /// not broadcast and not multicast.
    /// </summary>
    public static bool IsUsableUnicast(string? mac)
    {
        if (mac is null)
        {
            return false;
        }

        var bytes = ToBytes(mac);
        return (bytes[0] & 0x01) == 0 && bytes.Any(b => b != 0);
    }

    /// <summary>The first three bytes as six uppercase hex digits, the key of the IEEE vendor list.</summary>
    public static string Oui(string mac) => mac.Replace(":", "", StringComparison.Ordinal)[..6].ToUpperInvariant();
}
