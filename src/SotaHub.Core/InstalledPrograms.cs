using System.Text.RegularExpressions;

namespace SotaHub.Core;

/// <summary>
/// The programs in folder\Name\Name.exe, and a list of the ones that came from sota's repositories, one name per line.
/// With the list, uninstalling SotaHub can remove its apps too, even without internet or a GitHub sign-in.
/// installer/SotaHub.iss reads the same file.
/// </summary>
public sealed partial class InstalledPrograms(ISystemShell shell, string folder, string list)
{
    private readonly Lock _lock = new();

    public string ExePath(string name) => Path.Combine(folder, name, name + ".exe");

    /// <summary>Anything that isn't a plain name is left out, because each name becomes a folder that is deleted.</summary>
    public IReadOnlyList<string> Load()
    {
        try
        {
            return [.. File.ReadAllLines(list).Where(name => PlainName().IsMatch(name))];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Puts a program on the list or takes it off.</summary>
    public void Note(string name, bool isOurs)
    {
        lock (_lock)
        {
            var names = Load();
            if (names.Contains(name) == isOurs) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(list)!);
                File.WriteAllLines(list + ".new", isOurs ? [.. names, name] : names.Where(n => n != name));
                File.Move(list + ".new", list, overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The app itself is fine. SotaHub looks at every app again each hour and at every start.
            }
        }
    }

    /// <summary>
    /// Throws when the folder for a new program already belongs to something else. Many programs live next to SotaHub's, and
    /// uninstalling takes the whole folder, so SotaHub must never share one.
    /// </summary>
    public void CheckFree(string name)
    {
        var exe = ExePath(name);
        var own = Path.GetDirectoryName(exe)!;
        // What a download that was broken off left behind is SotaHub's own.
        if (File.Exists(exe) || !Directory.Exists(own) || Directory.EnumerateFileSystemEntries(own).All(f => f == exe + ".download")) return;
        throw new HubException($"The folder {own} already has other files in it, maybe from another program. Rename or remove it first.");
    }

    /// <summary>
    /// Moves the program to the Recycle Bin, with everything in its folder, so a mistake can be undone.
    /// Files the person made with it live elsewhere and stay.
    /// </summary>
    public async Task RemoveAsync(string name, CancellationToken cancel = default)
    {
        var exe = ExePath(name);
        if (File.Exists(exe) && !await shell.CloseAsync(exe, cancel))
        {
            throw new HubException($"{name} is still open. Close it and try again.");
        }

        try
        {
            var own = Path.GetDirectoryName(exe)!;
            if (Directory.Exists(own)) shell.MoveToRecycleBin(own);
            shell.RemoveStartMenuEntry(name);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new HubException($"{name} couldn't be removed completely: {e.Message}", e);
        }

        Note(name, isOurs: false);
    }

    /// <summary>Removes every program on the list. The ones that can't be removed, for example because they are open, stay on it.</summary>
    public async Task RemoveAllAsync(CancellationToken cancel = default)
    {
        foreach (var name in Load())
        {
            try
            {
                await RemoveAsync(name, cancel);
            }
            catch (HubException)
            {
                // The uninstaller sees it on the list and offers to try again.
            }
        }
    }

    // The same names that Catalog accepts.
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_-]*\z")]
    private static partial Regex PlainName();
}
