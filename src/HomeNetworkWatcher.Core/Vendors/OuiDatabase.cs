using System.IO.Compression;
using System.Text.RegularExpressions;
using HomeNetworkWatcher.Core.Net;

namespace HomeNetworkWatcher.Core.Vendors;

public interface IVendorLookup
{
    /// <summary>The maker registered for the address's first three bytes, or null if it isn't listed.</summary>
    string? Lookup(string mac);
}

/// <summary>
/// The IEEE list of hardware makers (MA-L / OUI registry), bundled in the app so lookups never go online.
/// </summary>
public sealed partial class OuiDatabase : IVendorLookup
{
    private readonly Dictionary<string, string> _vendors;

    public OuiDatabase(Dictionary<string, string> vendors) => _vendors = vendors;

    public int Count => _vendors.Count;

    /// <summary>Loads the copy built into the app.</summary>
    public static OuiDatabase LoadBundled()
    {
        using var stream = typeof(OuiDatabase).Assembly.GetManifestResourceStream("oui.txt.gz")
            ?? throw new InvalidOperationException("The bundled vendor list is missing.");
        using var gzip = new GZipStream(stream, CompressionMode.Decompress);
        return Parse(new StreamReader(gzip));
    }

    /// <summary>Reads "OUI&lt;tab&gt;Company" lines; blank and malformed lines are skipped.</summary>
    public static OuiDatabase Parse(TextReader reader)
    {
        var vendors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        while (reader.ReadLine() is { } line)
        {
            var tab = line.IndexOf('\t');
            if (tab != 6)
            {
                continue;
            }

            var name = line[(tab + 1)..].Trim();
            if (name.Length > 0)
            {
                vendors[line[..6]] = name;
            }
        }

        return new OuiDatabase(vendors);
    }

    public string? Lookup(string mac) =>
        _vendors.TryGetValue(MacAddress.Oui(mac), out var name) ? ShortName(name) : null;

    /// <summary>"Apple, Inc." becomes "Apple"; "TP-LINK TECHNOLOGIES CO.,LTD." becomes "TP-Link Technologies".</summary>
    public static string ShortName(string name)
    {
        var shortened = name.Trim();
        for (var i = 0; i < 3; i++)
        {
            var next = Suffix().Replace(shortened, "").Trim().TrimEnd(',', '.', ' ').Trim();
            if (next.Length == 0 || next == shortened)
            {
                break;
            }

            shortened = next;
        }

        // Many entries are all capitals; give them ordinary capitals but keep short acronyms like "HP", "LG".
        if (shortened.Any(char.IsLetter) && !shortened.Any(char.IsLower))
        {
            shortened = string.Join(' ', shortened.Split(' ').Select(TitleWord));
        }

        return shortened;
    }

    private static string TitleWord(string word)
    {
        var letters = word.Count(char.IsLetter);
        if (letters <= 3)
        {
            return word;
        }

        return string.Join('-', word.Split('-').Select(part =>
            part.Length <= 3 ? part : char.ToUpperInvariant(part[0]) + part[1..].ToLowerInvariant()));
    }

    [GeneratedRegex(@"[,\s]*\b(inc|incorporated|corp|corporation|co|company|ltd|limited|llc|l\.l\.c|gmbh|ag|s\.?a|b\.?v|oy|ab|pte|pty|plc|srl|s\.r\.l|kg)\b\.?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Suffix();
}
