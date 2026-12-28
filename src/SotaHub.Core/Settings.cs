using System.Text.Json;
using System.Text.Json.Serialization;

namespace SotaHub.Core;

/// <summary>The person's choices per app, kept in one small JSON file.</summary>
public sealed class Settings
{
    private readonly string _path;
    private readonly Dictionary<string, AppChoice> _apps;

    private Settings(string path, Dictionary<string, AppChoice> apps)
    {
        _path = path;
        _apps = apps;
    }

    /// <summary>Starts with the defaults, stable and no automatic updates.</summary>
    public static Settings Load(string path) => new(path, JsonFile.Load<Dictionary<string, AppChoice>>(path) ?? []);

    public AppChoice this[string appId] => _apps.GetValueOrDefault(appId) ?? new AppChoice();

    public void Save(string appId, AppChoice choice)
    {
        _apps[appId] = choice;
        JsonFile.Save(_path, _apps);
    }
}

/// <param name="Channel">Which newest version to follow, unless StayOn names one version.</param>
/// <param name="StayOn">For example "1.0.1".</param>
public sealed record AppChoice(Channel Channel = Channel.Stable, bool AutoUpdate = false, string? StayOn = null);

/// <summary>Where the Minecraft mods go. A file of its own, so that an older SotaHub can still read the choices per app.</summary>
/// <param name="PrismFolder">Only set when the person had to show where Prism keeps its data.</param>
/// <param name="Instance">The folder of the chosen instance.</param>
public sealed record MinecraftChoice(string? PrismFolder = null, string? Instance = null)
{
    public static MinecraftChoice Load(string path) => JsonFile.Load<MinecraftChoice>(path) ?? new MinecraftChoice();

    public void Save(string path) => JsonFile.Save(path, this);
}

internal static class JsonFile
{
    private static readonly JsonSerializerOptions Format = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    /// <summary>Null when the file is missing or unreadable.</summary>
    public static T? Load<T>(string path) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Format);
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static void Save<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".new", JsonSerializer.Serialize(value, Format));
        File.Move(path + ".new", path, overwrite: true);
    }
}
