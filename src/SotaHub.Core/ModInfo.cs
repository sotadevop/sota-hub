using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace SotaHub.Core;

/// <summary>What a Fabric mod says about itself in the fabric.mod.json inside its .jar.</summary>
/// <param name="Provides">Other names it can stand in for.</param>
/// <param name="Needs">Per mod, the versions of which one has to fit.</param>
/// <param name="Breaks">Mods it doesn't work together with.</param>
internal sealed record ModInfo(
    string Id,
    string Version,
    IReadOnlyList<string> Provides,
    IReadOnlyDictionary<string, string[]> Needs,
    IReadOnlyDictionary<string, string[]> Breaks)
{
    private const string FileName = "fabric.mod.json";

    /// <summary>Null when the file is no Fabric mod or can't be read.</summary>
    public static ModInfo? Read(string path) => Open(path, jar => Read(jar));

    /// <summary>The mods packed inside this one. Fabric loads them too.</summary>
    public static IReadOnlyList<ModInfo> ReadPacked(string path) => Open(path, jar =>
    {
        var found = new List<ModInfo>();
        AddPacked(jar, found);
        return found;
    }) ?? [];

    private static T? Open<T>(string path, Func<ZipArchive, T?> read) where T : class
    {
        try
        {
            // Minecraft may be running and have the file open.
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var jar = new ZipArchive(file);
            return read(jar);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    private static void AddPacked(ZipArchive jar, List<ModInfo> found)
    {
        foreach (var entry in jar.Entries.Where(e => e.FullName.StartsWith("META-INF/jars/", StringComparison.Ordinal) && e.Name.EndsWith(".jar", StringComparison.Ordinal)))
        {
            using var copy = new MemoryStream();
            using (var packed = entry.Open()) packed.CopyTo(copy);
            using var inner = new ZipArchive(copy);
            if (Read(inner) is { } info) found.Add(info);
            AddPacked(inner, found);
        }
    }

    private static ModInfo? Read(ZipArchive jar)
    {
        if (jar.GetEntry(FileName) is not { } entry) return null;
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        // Some mods have line breaks inside a text. Fabric accepts that, but it isn't valid JSON.
        var json = string.Concat(reader.ReadToEnd().Select(c => char.IsControl(c) ? ' ' : c));
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            var root = document.RootElement;
            return new ModInfo(
                root.GetProperty("id").GetString()!,
                root.GetProperty("version").GetString()!,
                root.TryGetProperty("provides", out var provides) ? Texts(provides) : [],
                Ranges(root, "depends"),
                Ranges(root, "breaks"));
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    private static Dictionary<string, string[]> Ranges(JsonElement root, string name) => root.TryGetProperty(name, out var ranges)
        ? ranges.EnumerateObject().DistinctBy(r => r.Name).ToDictionary(r => r.Name, r => Texts(r.Value))
        : [];

    private static string[] Texts(JsonElement value) => value.ValueKind == JsonValueKind.Array
        ? [.. value.EnumerateArray().Select(v => v.GetString()!)]
        : [value.GetString()!];
}
