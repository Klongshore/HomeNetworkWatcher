using System.Net;
using HomeNetworkWatcher.Core.Model;

namespace HomeNetworkWatcher.Core.Discovery;

/// <summary>Turns raw protocol names into something readable, and drops ones that say nothing.</summary>
public static class NameCleaner
{
    private static readonly string[] LocalSuffixes = [".local", ".lan", ".home", ".localdomain", ".home.arpa", ".internal", ".router", ".domain"];

    public static string? Clean(string? raw, NameSource source)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var name = new string(raw.Where(c => !char.IsControl(c)).ToArray()).Trim().TrimEnd('.');
        if (source is NameSource.Mdns or NameSource.Dns)
        {
            foreach (var suffix in LocalSuffixes)
            {
                if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    name = name[..^suffix.Length];
                    break;
                }
            }

            if (source == NameSource.Dns && name.Contains('.', StringComparison.Ordinal))
            {
                // A router's DNS often adds its own domain ("phone.myrouter.net"); the host name is the first part.
                name = name.Split('.')[0];
            }
        }

        if (name.Length == 0 || IPAddress.TryParse(name, out _) || LooksLikeAddressName(name))
        {
            return null;
        }

        return name.Length > 64 ? name[..64] : name;
    }

    /// <summary>Names like "192-168-1-20" or "ip-192-168-1-20" only repeat the address.</summary>
    private static bool LooksLikeAddressName(string name)
    {
        var digits = name.Count(char.IsDigit);
        var letters = name.Count(char.IsLetter);
        return digits >= 4 && letters <= 2;
    }
}
