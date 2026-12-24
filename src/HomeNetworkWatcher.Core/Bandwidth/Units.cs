using System.Globalization;

namespace HomeNetworkWatcher.Core.Bandwidth;

public static class Units
{
    /// <summary>1,536 → "1.5 KB". Uses 1,024 steps, like Windows Explorer.</summary>
    public static string Bytes(double bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var value = Math.Max(0, bytes);
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        var format = unit == 0 || value >= 100 ? "0" : value >= 10 ? "0.#" : "0.##";
        return value.ToString(format, CultureInfo.InvariantCulture) + " " + units[unit];
    }

    /// <summary>Bytes per second shown as bits per second ("Mbps"), the unit internet plans are sold in.</summary>
    public static string Speed(double bytesPerSecond)
    {
        string[] units = ["bps", "Kbps", "Mbps", "Gbps"];
        var value = Math.Max(0, bytesPerSecond) * 8;
        var unit = 0;
        while (value >= 1000 && unit < units.Length - 1)
        {
            value /= 1000;
            unit++;
        }

        var format = unit == 0 || value >= 100 ? "0" : value >= 10 ? "0.#" : "0.##";
        return value.ToString(format, CultureInfo.InvariantCulture) + " " + units[unit];
    }
}
