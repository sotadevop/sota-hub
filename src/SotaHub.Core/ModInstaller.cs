namespace SotaHub.Core;

/// <summary>Minecraft has the mods open, so they can't be changed now.</summary>
public sealed class GameOpenException(PrismInstance instance)
    : HubException($"Minecraft is still open in {instance.Name}. Close it and try again.");

/// <summary>
/// Puts Minecraft mods into one Prism instance. No list of installed mods has to be kept: every mod says in its file
/// what it is, so mods that were added by hand or in Prism are found too.
/// </summary>
/// <param name="keepFolder">Where a replaced mod goes when it is not on GitHub and so couldn't be downloaded again.</param>
public sealed class ModInstaller(HttpClient http, GitHubLogin login, string keepFolder) : IAppInstaller
{
    /// <summary>Prism switches a mod off by adding this to the name of its file.</summary>
    private const string Off = ".disabled";

    /// <summary>These are part of every instance, not mods of their own.</summary>
    private static readonly string[] BuiltIn = ["minecraft", "fabricloader", "java", "mixinextras"];

    /// <summary>What people call the helper mods. Fabric only gives their short names.</summary>
    private static readonly Dictionary<string, string> Names = new()
    {
        ["fabric-api"] = "Fabric API",
        ["architectury"] = "Architectury API",
        ["forgeconfigapiport"] = "Forge Config API Port",
        ["fabric-language-kotlin"] = "Fabric Language Kotlin",
        ["cloth-config"] = "Cloth Config API",
    };

    private sealed record ModFile(string Path, ModInfo? Info)
    {
        public bool IsOff => Path.EndsWith(Off, StringComparison.OrdinalIgnoreCase);
        public string JarName => System.IO.Path.GetFileName(IsOff ? Path[..^Off.Length] : Path);
    }

    /// <summary>The instance that all mods go into. Null until the person has chosen one.</summary>
    public PrismInstance? Instance { get; set; }

    public HubApp Offer(HubApp app) => Instance is not { } instance
        ? app
        : app with { Releases = [.. app.Releases.Where(r => r.Minecraft is null || VersionRange.Allows("~" + r.Minecraft, instance.Minecraft) != false)] };

    public async Task<InstalledApp?> FindInstalledAsync(HubApp app, CancellationToken cancel = default)
    {
        if (Instance is not { } instance) return null;
        var mods = Scan(instance);
        // Should there be several, the one that Minecraft loads counts.
        if (Copies(app, app.ModId!, mods).OrderBy(m => m.IsOff).FirstOrDefault() is not { } copy) return null;
        var warning = copy.IsOff || copy.Info is null ? null : WhyNot(app, copy.Info, instance) ?? Conflict(app, copy, mods);
        return new InstalledApp(copy.Path, await Installer.FindReleaseAsync(app, copy.Path, cancel), copy.IsOff, warning);
    }

    public async Task InstallAsync(HubApp app, AppRelease release, IProgress<long>? progress = null, CancellationToken cancel = default)
    {
        var instance = Instance ?? throw new HubException("Choose a Minecraft instance first.");
        if (instance.IsRunning()) throw new GameOpenException(instance);
        var token = await Installer.TokenForAsync(app, login, cancel);
        // Neither Prism nor Minecraft looks at a file with this ending.
        var download = Path.Combine(instance.ModsFolder, release.FileName + ".download");
        try
        {
            Directory.CreateDirectory(instance.ModsFolder);
            await Downloader.DownloadAsync(http, release, download, token, progress, cancel);
            var info = ModInfo.Read(download) ?? throw new HubException($"This file of {app.Name} isn't a Fabric mod, so it wasn't installed.");
            if (WhyNot(app, info, instance) is { } reason) throw new HubException(reason);

            // It may have been started during the download.
            if (instance.IsRunning()) throw new GameOpenException(instance);
            cancel.ThrowIfCancellationRequested();
            var old = Copies(app, info.Id, Scan(instance)).ToList();
            // A mod that is switched off in Prism stays off.
            var isOff = old.Count > 0 && old.All(m => m.IsOff);
            await ReplaceAsync(app, old, download, Path.Combine(instance.ModsFolder, release.FileName + (isOff ? Off : "")));
        }
        catch (Exception e)
        {
            Downloader.Discard(download);
            if (e is IOException or UnauthorizedAccessException) throw new HubException($"{app.Name} couldn't be saved: {e.Message}", e);
            throw;
        }
    }

    /// <summary>Removes the mod. Its settings and the worlds stay.</summary>
    public async Task UninstallAsync(HubApp app, CancellationToken cancel = default)
    {
        if (Instance is not { } instance) return;
        if (instance.IsRunning()) throw new GameOpenException(instance);
        try
        {
            await ReplaceAsync(app, [.. Copies(app, app.ModId!, Scan(instance))], null, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new HubException($"{app.Name} couldn't be removed: {e.Message}", e);
        }
    }

    /// <summary>
    /// Takes the old files out of the way, puts the new one in, and only then removes the old ones. Two files of the same mod
    /// must never be there together, and when something fails in between, everything is put back.
    /// </summary>
    private async Task ReplaceAsync(HubApp app, List<ModFile> old, string? download, string? target)
    {
        var aside = new List<(string From, string To)>();
        var unknown = new HashSet<string>();
        foreach (var mod in old)
        {
            if (await Installer.FindReleaseAsync(app, mod.Path, CancellationToken.None) is null) unknown.Add(mod.Path);
        }

        try
        {
            foreach (var mod in old)
            {
                File.Move(mod.Path, mod.Path + ".old", overwrite: true);
                aside.Add((mod.Path, mod.Path + ".old"));
            }

            if (download is not null) File.Move(download, target!, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            foreach (var (from, to) in aside) File.Move(to, from);
            throw;
        }

        foreach (var (from, to) in aside)
        {
            if (unknown.Contains(from)) Keep(to, Path.GetFileName(from));
            else Downloader.Discard(to);
        }
    }

    private void Keep(string path, string name)
    {
        Directory.CreateDirectory(keepFolder);
        File.Move(path, Path.Combine(keepFolder, $"{DateTime.Now:yyyy-MM-dd HHmmss} {name}"), overwrite: true);
    }

    private static List<ModFile> Scan(PrismInstance instance) => !Directory.Exists(instance.ModsFolder)
        ? []
        : [.. Directory.EnumerateFiles(instance.ModsFolder)
            .Where(f => f.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".jar" + Off, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase).Select(f => new ModFile(f, ModInfo.Read(f)))];

    /// <summary>The files of this mod: by what they say they are, or by their name when they are too damaged to say it.</summary>
    private static IEnumerable<ModFile> Copies(HubApp app, string id, List<ModFile> mods) => mods.Where(m => m.Info is { } info
        ? info.Id == id
        : app.Releases.Any(r => r.FileName.Equals(m.JarName, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Why the mod can't run in this instance at all, or null when it can.</summary>
    private static string? WhyNot(HubApp app, ModInfo mod, PrismInstance instance)
    {
        foreach (var (id, name, version) in new[] { ("minecraft", "Minecraft", instance.Minecraft), ("fabricloader", "Fabric Loader", instance.Fabric) })
        {
            if (mod.Needs.TryGetValue(id, out var ranges) && VersionRange.Allows(ranges, version) == false)
            {
                return $"This version of {app.Name} needs {name} {VersionRange.Describe(ranges)}, but {instance.Name} has {version}.";
            }
        }

        return null;
    }

    /// <summary>What has to change in the other mods before Minecraft starts, or null when all is well.</summary>
    private static string? Conflict(HubApp app, ModFile file, List<ModFile> all)
    {
        var mod = file.Info!;
        var active = all.Where(m => !m.IsOff && m.Info is not null).ToList();
        if (active.Count(m => m.Info!.Id == mod.Id) > 1) return $"{app.Name} is in this instance more than once. Remove the extra one in Prism.";

        var present = active.Select(m => m.Info!).ToList();
        var packedAdded = false;
        var problems = new List<string>();
        foreach (var (id, ranges) in mod.Needs.Where(n => !BuiltIn.Contains(n.Key)))
        {
            var found = Find(id);
            if (found.Count == 0 && !packedAdded)
            {
                // Reading the packed mods takes longer and is rarely needed.
                present.AddRange(active.SelectMany(m => ModInfo.ReadPacked(m.Path)));
                packedAdded = true;
                found = Find(id);
            }

            if (found.Any(f => f.Id != id || VersionRange.Allows(ranges, f.Version) != false)) continue;
            var wanted = $"{Names.GetValueOrDefault(id, id)} {VersionRange.Describe(ranges)}".TrimEnd();
            problems.Add(found.Count == 0
                ? $"{app.Name} needs {wanted}, which is missing. In Prism, edit the instance and add it under Mods."
                : $"{app.Name} needs {wanted}, but version {found[0].Version} is installed. Update it in Prism.");
        }

        problems.AddRange(mod.Breaks
            .Where(b => present.Any(p => p.Id == b.Key && VersionRange.Allows(b.Value, p.Version) == true))
            .Select(b => $"{app.Name} doesn't work together with {Names.GetValueOrDefault(b.Key, b.Key)}. Remove one of them."));
        return problems.Count == 0 ? null : string.Join(Environment.NewLine, problems);

        List<ModInfo> Find(string id) => [.. present.Where(p => p.Id == id || p.Provides.Contains(id))];
    }
}
