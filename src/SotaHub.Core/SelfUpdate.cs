namespace SotaHub.Core;

/// <summary>
/// Replaces SotaHub with a newer version of itself. Windows doesn't let a running program be overwritten or
/// deleted, but it can be renamed. So the running file steps aside, the new one takes its place and is started,
/// and the new version removes the old file.
/// </summary>
/// <param name="signature">Knows whether a new version really comes from sota.</param>
/// <param name="exe">The file SotaHub was started from. It is updated where it is.</param>
public sealed class SelfUpdate(HttpClient http, Catalog catalog, ReleaseSignature signature, string exe, AppVersion running)
{
    private string Download => exe + ".download";
    private string Old => exe + ".old";

    public AppVersion Running => running;

    /// <summary>The newest finished version with its signed checksum, or null when this one is the newest.</summary>
    public async Task<AppRelease?> FindAsync(CancellationToken cancel = default)
    {
        var newest = (await catalog.LoadOwnReleasesAsync(cancel)).FirstOrDefault(r => !r.IsPrerelease);
        if (newest is null || newest.Version.CompareTo(running) <= 0) return null;

        var list = await catalog.LoadNextToAsync(newest, ReleaseSignature.ListName, cancel);
        var signed = await catalog.LoadNextToAsync(newest, ReleaseSignature.SignatureName, cancel);
        var checksum = list is null || signed is null ? null : signature.ChecksumOf(newest.FileName, newest.Version, list, signed);
        return checksum is null
            ? throw new HubException($"SotaHub {newest.Version} on GitHub isn't signed by sota, so it wasn't installed. Ask sota before you install it by hand.")
            : newest with { Sha256 = checksum };
    }

    /// <summary>Puts the checked new version next to the running one. Nothing is replaced yet.</summary>
    /// <param name="progress">Receives the number of bytes downloaded so far.</param>
    public async Task DownloadAsync(AppRelease release, IProgress<long>? progress = null, CancellationToken cancel = default)
    {
        try
        {
            await Downloader.DownloadAsync(http, release, Download, token: null, progress, cancel);
        }
        catch (Exception e)
        {
            Downloader.Discard(Download);
            if (e is IOException or UnauthorizedAccessException) throw CannotSave(e);
            throw;
        }
    }

    /// <summary>Swaps the files and starts the new version. If that fails, the old version is put back.</summary>
    /// <param name="start">Starts the program at this path. Afterwards the running copy has to close.</param>
    public void SwapAndStart(Action<string> start)
    {
        try
        {
            File.Move(exe, Old, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Downloader.Discard(Download);
            throw CannotSave(e);
        }

        try
        {
            File.Move(Download, exe);
            start(exe);
        }
        catch (Exception e)
        {
            File.Move(Old, exe, overwrite: true);
            Downloader.Discard(Download);
            throw new HubException($"The new version couldn't be started, so you still have {running}: {e.Message}", e);
        }
    }

    /// <summary>
    /// Removes what the previous version left behind: its file, and the folder Windows unpacked it to, which
    /// would otherwise stay on the disk after every update.
    /// </summary>
    /// <param name="unpacked">The folder this version was unpacked to.</param>
    public async Task CleanUpAsync(string unpacked, CancellationToken cancel = default)
    {
        Downloader.Discard(Download);
        if (!File.Exists(Old)) return;
        // The previous version may need a moment to close.
        for (var i = 0; !Downloader.Discard(Old); i++)
        {
            if (i == 50) return;
            await Task.Delay(200, cancel);
        }

        // .NET unpacks to ...\.net\SotaHub\<code of the version>. Anywhere else, nothing is touched.
        var own = new DirectoryInfo(Path.TrimEndingDirectorySeparator(unpacked));
        if (own.Parent is not { Exists: true, Parent.Name: ".net" } versions || versions.Name != Path.GetFileNameWithoutExtension(exe)) return;
        foreach (var other in versions.EnumerateDirectories().Where(d => d.Name != own.Name))
        {
            try
            {
                other.Delete(recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Still in use. The next update tries again.
            }
        }
    }

    private static HubException CannotSave(Exception e) =>
        new($"The new version couldn't be saved next to the current one: {e.Message}", e);
}
