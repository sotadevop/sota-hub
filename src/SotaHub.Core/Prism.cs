using System.Globalization;
using System.Text;
using System.Text.Json;

namespace SotaHub.Core;

/// <summary>One Minecraft setup in Prism Launcher that uses the mod loader Fabric.</summary>
/// <param name="Id">Its folder, which stays the same when the person renames the instance.</param>
/// <param name="GameFolder">What Minecraft itself calls ".minecraft": the mods, worlds and settings are in it.</param>
public sealed record PrismInstance(string Id, string Name, string GameFolder, string Minecraft, string Fabric)
{
    public string ModsFolder => Path.Combine(GameFolder, "mods");

    /// <summary>Minecraft keeps its log open for writing as long as it runs, so opening it without allowing others to write fails then.</summary>
    public bool IsRunning()
    {
        try
        {
            using var log = new FileStream(Path.Combine(GameFolder, "logs", "latest.log"), FileMode.Open, FileAccess.Read, FileShare.Read);
            return false;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException)
        {
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }
}

/// <summary>Reads what Prism Launcher keeps on this computer. SotaHub never writes to Prism's own files, only to the mods folders.</summary>
public static class Prism
{
    private const string SettingsFile = "prismlauncher.cfg";

    /// <summary>The folder with Prism's settings: the one the person chose, or where Prism itself looks for it. Null when there is none.</summary>
    public static string? FindFolder(string? chosen, string roamingFolder) =>
        new[] { chosen, Environment.GetEnvironmentVariable("PRISMLAUNCHER_DATA_DIR"), Path.Combine(roamingFolder, "PrismLauncher") }
            .Select(folder => string.IsNullOrEmpty(folder) ? null : Check(folder)).FirstOrDefault(folder => folder is not null);

    /// <summary>Prism's data folder when the given one is it, or is the folder of a portable Prism. Otherwise null.</summary>
    public static string? Check(string folder) =>
        new[] { folder, Path.Combine(folder, "UserData") }.FirstOrDefault(f => File.Exists(Path.Combine(f, SettingsFile)));

    /// <summary>The instances that use Fabric, sorted by name. What can't be read is left out.</summary>
    public static IReadOnlyList<PrismInstance> LoadInstances(string prismFolder)
    {
        var settings = ReadSettings(Path.Combine(prismFolder, SettingsFile));
        List<string> folders = [settings.GetValueOrDefault("InstanceDir") is { Length: > 0 } main ? main : "instances"];
        try
        {
            folders.AddRange(JsonSerializer.Deserialize<string[]>(settings.GetValueOrDefault("AdditionalInstanceDirs", "[]")) ?? []);
        }
        catch (JsonException)
        {
            // Then only the main folder counts.
        }

        return [.. folders.Where(f => f.Length > 0)
            // Path.Combine leaves a full path as it is, as Prism does.
            .Select(f => Path.GetFullPath(Path.Combine(prismFolder, f)))
            .Distinct().Where(Directory.Exists).SelectMany(Directory.GetDirectories)
            .Select(LoadInstance).OfType<PrismInstance>()
            .OrderBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    private static PrismInstance? LoadInstance(string folder)
    {
        var settings = Path.Combine(folder, "instance.cfg");
        if (!File.Exists(settings)) return null;
        var parts = new Dictionary<string, string>();
        try
        {
            using var pack = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "mmc-pack.json")));
            foreach (var part in pack.RootElement.GetProperty("components").EnumerateArray())
            {
                if (part.TryGetProperty("disabled", out var off) && off.ValueKind == JsonValueKind.True) continue;
                if (part.TryGetProperty("version", out var version)) parts[part.GetProperty("uid").GetString()!] = version.GetString()!;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException
            or InvalidOperationException or ArgumentException)
        {
            return null;
        }

        if (!parts.TryGetValue("net.minecraft", out var minecraft) || !parts.TryGetValue("net.fabricmc.fabric-loader", out var fabric)) return null;
        var name = ReadSettings(settings).GetValueOrDefault("name") is { Length: > 0 } given ? given : Path.GetFileName(folder);

        // The same choice as Prism makes: "minecraft", unless there is only a ".minecraft".
        var game = Path.Combine(folder, "minecraft");
        var hidden = Path.Combine(folder, ".minecraft");
        return new PrismInstance(folder, name, Directory.Exists(hidden) && !Directory.Exists(game) ? hidden : game, minecraft, fabric);
    }

    /// <summary>The [General] part of an INI file as Qt writes it.</summary>
    private static Dictionary<string, string> ReadSettings(string path)
    {
        var values = new Dictionary<string, string>();
        string[] lines;
        try
        {
            lines = File.ReadAllLines(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return values;
        }

        foreach (var line in lines)
        {
            if (line.StartsWith('['))
            {
                if (line.Trim() == "[General]") continue;
                break;
            }

            var middle = line.IndexOf('=');
            if (middle > 0) values[line[..middle].Trim()] = Unescape(line[(middle + 1)..].Trim());
        }

        return values;
    }

    private static string Unescape(string value)
    {
        if (value.Length > 1 && value[0] == '"' && value[^1] == '"') value = value[1..^1];
        var text = new StringBuilder();
        for (var i = 0; i < value.Length; i++)
        {
            if (value[i] != '\\' || ++i == value.Length)
            {
                if (i < value.Length) text.Append(value[i]);
                continue;
            }

            if (value[i] != 'x')
            {
                text.Append(value[i] switch { 'n' => '\n', 't' => '\t', 'r' => '\r', var other => other });
                continue;
            }

            // \xe4 is how older versions of Qt write a letter such as ä.
            var end = i + 1;
            while (end < value.Length && end < i + 5 && char.IsAsciiHexDigit(value[end])) end++;
            if (ushort.TryParse(value[(i + 1)..end], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code)) text.Append((char)code);
            i = end - 1;
        }

        return text.ToString();
    }
}
