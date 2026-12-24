using HomeNetworkWatcher.Core.Model;

namespace HomeNetworkWatcher.Core.Inventory;

/// <summary>Guesses what sort of device something is from its names, model and maker.</summary>
public static class DeviceClassifier
{
    private static readonly (DeviceKind Kind, string[] Words)[] Rules =
    [
        (DeviceKind.Printer, ["printer", "laserjet", "officejet", "deskjet", "envy photo", "pixma", "epson", "brother", "lexmark", "xerox", "kyocera"]),
        (DeviceKind.GameConsole, ["xbox", "playstation", "ps4", "ps5", "nintendo", "switch", "steam deck"]),
        (DeviceKind.TvOrStreamer, ["roku", "chromecast", "apple tv", "appletv", "fire tv", "firetv", "shield", "bravia", "vizio", "webos", "tizen", "smart tv", "-tv", " tv", "tv-", "television", "tivo", "hisense", "tcl"]),
        (DeviceKind.Speaker, ["echo", "alexa", "google home", "nest mini", "nest audio", "nest hub", "homepod", "sonos", "bose", "speaker"]),
        (DeviceKind.Camera, ["camera", "cam-", "-cam", "ipcam", "doorbell", "wyze", "arlo", "blink", "ring", "reolink", "eufy"]),
        (DeviceKind.Storage, ["synology", "qnap", "nas", "diskstation", "wd my cloud", "mycloud"]),
        (DeviceKind.Tablet, ["ipad", "tablet", "galaxy tab", "kindle", "fire hd"]),
        (DeviceKind.Phone, ["iphone", "android", "pixel", "galaxy", "oneplus", "motorola", "moto ", "phone", "huawei", "xiaomi", "oppo"]),
        (DeviceKind.Computer, ["macbook", "imac", "mac mini", "mac-mini", "laptop", "desktop", "thinkpad", "surface", "-pc", "pc-", "workstation", "chromebook", "raspberry", "raspberrypi"]),
        (DeviceKind.SmartHome, ["espressif", "tuya", "shelly", "kasa", "hue", "philips lighting", "signify", "ecobee", "nest", "myq", "smartthings", "lifx", "wemo", "govee", "meross", "switchbot", "thermostat", "plug", "bulb"]),
        (DeviceKind.Router, ["router", "gateway", "access point", "mesh", "eero", "orbi", "deco", "velop", "unifi"]),
    ];

    public static DeviceKind Classify(Device device)
    {
        if (device.IsThisPc)
        {
            return DeviceKind.ThisPc;
        }

        if (device.IsGateway)
        {
            return DeviceKind.Router;
        }

        var text = " " + string.Join(" | ", new[] { device.CustomName, device.Model }
            .Concat(device.DiscoveredNames.Values)
            .Append(device.Vendor)
            .Where(s => !string.IsNullOrWhiteSpace(s)))
            .ToLowerInvariant() + " ";

        foreach (var (kind, words) in Rules)
        {
            if (words.Any(w => ContainsWord(text, w)))
            {
                return kind;
            }
        }

        return DeviceKind.Unknown;
    }

    /// <summary>Plain words must stand alone ("ring" isn't in "string"); words with punctuation match anywhere.</summary>
    private static bool ContainsWord(string text, string word)
    {
        if (!word.All(c => char.IsLetterOrDigit(c) || c == ' '))
        {
            return text.Contains(word, StringComparison.Ordinal);
        }

        var index = 0;
        while ((index = text.IndexOf(word, index, StringComparison.Ordinal)) >= 0)
        {
            var before = index == 0 ? ' ' : text[index - 1];
            var afterIndex = index + word.Length;
            var after = afterIndex >= text.Length ? ' ' : text[afterIndex];
            if (!char.IsLetter(before) && !char.IsLetter(after))
            {
                return true;
            }

            index++;
        }

        return false;
    }

    public static string Describe(DeviceKind kind) => kind switch
    {
        DeviceKind.ThisPc => "This PC",
        DeviceKind.Router => "Router",
        DeviceKind.Computer => "Computer",
        DeviceKind.Phone => "Phone",
        DeviceKind.Tablet => "Tablet",
        DeviceKind.TvOrStreamer => "TV or streamer",
        DeviceKind.Speaker => "Speaker",
        DeviceKind.Printer => "Printer",
        DeviceKind.Camera => "Camera",
        DeviceKind.GameConsole => "Game console",
        DeviceKind.SmartHome => "Smart home",
        DeviceKind.Storage => "Storage",
        _ => "",
    };
}
