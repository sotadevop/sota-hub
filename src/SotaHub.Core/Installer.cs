using System.Security.Cryptography;

namespace SotaHub.Core;

/// <summary>What only the operating system can do. The Windows app supplies the real version, the tests a fake one.</summary>
public interface ISystemShell
{
    bool IsRunning(string exePath);

    /// <summary>Asks the running copies of this program to close. Returns false if one is still open afterwards.</summary>
    Task<bool> CloseAsync(string exePath, CancellationToken cancel);

    void Start(string exePath);

    /// <summary>Throws an IOException or UnauthorizedAccessException when that isn't possible, for example because a file is open.</summary>
    void MoveToRecycleBin(string folder);

    void AddStartMenuEntry(string name, string exePath, string description);

    void RemoveStartMenuEntry(string name);
}

/// <summary>What is on this computer.</summary>
/// <param name="Release">Null when the file matches none of the known releases.</param>
/// <param name="IsOff">A mod that was switched off in Prism.</param>
/// <param name="Warning">Why a mod would stop Minecraft from starting, for example because another mod is missing.</param>
public sealed record InstalledApp(string File, AppRelease? Release, bool IsOff = false, string? Warning = null);

/// <summary>Puts one kind of app on this computer: programs or Minecraft mods.</summary>
public interface IAppInstaller
{
    /// <summary>The app with only the versions that can be used here.</summary>
    HubApp Offer(HubApp app);

    Task<InstalledApp?> FindInstalledAsync(HubApp app, CancellationToken cancel = default);

    /// <summary>Installs, updates or goes back to a version. The old version stays untouched until the new file is complete and checked.</summary>
    /// <param name="progress">Receives the number of bytes downloaded so far.</param>
    Task InstallAsync(HubApp app, AppRelease release, IProgress<long>? progress = null, CancellationToken cancel = default);

    Task UninstallAsync(HubApp app, CancellationToken cancel = default);
}

/// <summary>
/// Installs each app as Programs\Name\Name.exe. That is inside the user's own folder, so no
/// administrator rights are needed, and it is where GroupLauncher already installs itself.
/// </summary>
public sealed class Installer(HttpClient http, ISystemShell shell, GitHubLogin login, InstalledPrograms programs) : IAppInstaller
{
    public HubApp Offer(HubApp app) => app;

    public string ExePath(HubApp app) => programs.ExePath(app.Name);

    /// <summary>
    /// Recognises the installed version by the file's checksum, so copies that were installed by hand are found too.
    /// A file that is none of the releases, for example one built by hand, is not removed together with SotaHub.
    /// </summary>
    public async Task<InstalledApp?> FindInstalledAsync(HubApp app, CancellationToken cancel = default)
    {
        var exe = ExePath(app);
        var release = File.Exists(exe) ? await FindReleaseAsync(app, exe, cancel) : null;
        programs.Note(app.Name, isOurs: release is not null);
        return File.Exists(exe) ? new InstalledApp(exe, release) : null;
    }

    /// <summary>Which version a file is, or null if it is none of them.</summary>
    internal static async Task<AppRelease?> FindReleaseAsync(HubApp app, string path, CancellationToken cancel)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, cancel));
        return app.Releases.FirstOrDefault(r => r.Sha256 == hash);
    }

    public async Task InstallAsync(HubApp app, AppRelease release, IProgress<long>? progress = null, CancellationToken cancel = default)
    {
        programs.CheckFree(app.Name);
        var exe = ExePath(app);
        var folder = Path.GetDirectoryName(exe)!;
        var isNew = !Directory.Exists(folder);
        var download = exe + ".download";
        var token = await TokenForAsync(app, login, cancel);
        var reopen = false;
        try
        {
            Directory.CreateDirectory(folder);
            await Downloader.DownloadAsync(http, release, download, token, progress, cancel);
            // A program that was open is opened again, like a taskbar that has to be there all the time.
            var wasOpen = File.Exists(exe) && shell.IsRunning(exe);
            if (File.Exists(exe) && !await shell.CloseAsync(exe, cancel))
            {
                throw new HubException($"{app.Name} is still open. Close it and try again.");
            }

            reopen = wasOpen;
            cancel.ThrowIfCancellationRequested();
            File.Move(download, exe, overwrite: true);
            shell.AddStartMenuEntry(app.Name, exe, app.Description);
        }
        catch (Exception e)
        {
            Downloader.Discard(download);
            if (isNew && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
            if (e is IOException or UnauthorizedAccessException) throw new HubException($"{app.Name} couldn't be saved: {e.Message}", e);
            throw;
        }
        finally
        {
            // Also when the new version could not be saved: then the old one is still there.
            if (reopen && File.Exists(exe)) shell.Start(exe);
        }
    }

    internal static async Task<string?> TokenForAsync(HubApp app, GitHubLogin login, CancellationToken cancel) => app.IsPrivate
        ? await login.GetTokenAsync(cancel) ?? throw new HubException($"Sign in to GitHub again to get {app.Name}.")
        : null;

    public Task UninstallAsync(HubApp app, CancellationToken cancel = default) => programs.RemoveAsync(app.Name, cancel);
}
