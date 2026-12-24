using System.Text.Json;
using System.Text.Json.Serialization;
using HomeNetworkWatcher.Core.Bandwidth;
using HomeNetworkWatcher.Core.Model;

namespace HomeNetworkWatcher.Core.Storage;

/// <summary>
/// Keeps the device list, settings and daily app usage as JSON files under one folder
/// (on Windows: %LOCALAPPDATA%\HomeNetworkWatcher). Every write goes to a temporary file first,
/// so a crash never leaves half a file.
/// </summary>
public sealed class JsonStore
{
    public const int UsageDaysKept = 60;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly object _lock = new();

    public JsonStore(string root)
    {
        Root = root;
        Directory.CreateDirectory(UsageFolder);
    }

    public string Root { get; }
    public string UsageFolder => Path.Combine(Root, "usage");
    private string InventoryFile => Path.Combine(Root, "inventory.json");
    private string SettingsFile => Path.Combine(Root, "settings.json");

    public Model.Inventory LoadInventory() => Load<Model.Inventory>(InventoryFile) ?? new Model.Inventory();

    public void SaveInventory(Model.Inventory inventory) => Save(InventoryFile, inventory);

    public WatcherSettings LoadSettings() => (Load<WatcherSettings>(SettingsFile) ?? new WatcherSettings()).Normalized();

    public void SaveSettings(WatcherSettings settings) => Save(SettingsFile, settings);

    public DailyUsage? LoadUsage(DateOnly day) => Load<DailyUsage>(UsageFile(day));

    public void SaveUsage(DailyUsage usage)
    {
        Save(UsageFile(usage.Day), usage);
        var oldest = usage.Day.AddDays(-UsageDaysKept);
        foreach (var file in Directory.EnumerateFiles(UsageFolder, "*.json"))
        {
            if (DateOnly.TryParseExact(Path.GetFileNameWithoutExtension(file), "yyyy-MM-dd", out var day) && day < oldest)
            {
                TryDelete(file);
            }
        }
    }

    private string UsageFile(DateOnly day) => Path.Combine(UsageFolder, $"{day:yyyy-MM-dd}.json");

    private T? Load<T>(string file)
        where T : class
    {
        lock (_lock)
        {
            if (!File.Exists(file))
            {
                return null;
            }

            try
            {
                return JsonSerializer.Deserialize<T>(File.ReadAllText(file), Json);
            }
            catch (JsonException)
            {
                // Keep the damaged file for inspection and start fresh rather than refusing to open.
                TryMove(file, file + ".damaged");
                return null;
            }
        }
    }

    private void Save<T>(string file, T value)
    {
        lock (_lock)
        {
            var temp = file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(value, Json));
            File.Move(temp, file, overwrite: true);
        }
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static void TryMove(string from, string to)
    {
        try
        {
            File.Move(from, to, overwrite: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
