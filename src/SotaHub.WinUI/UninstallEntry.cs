using Microsoft.Win32;
using SotaHub.Core;

namespace SotaHub.WinUI;

/// <summary>SotaHub's line under Settings > Apps > Installed apps. The installer writes it, see installer/SotaHub.iss.</summary>
internal static class UninstallEntry
{
    // Inno Setup's name for it: the AppId and "_is1".
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\SotaHub_is1";

    /// <summary>When SotaHub updates itself, the installer doesn't run, so Windows would keep showing the old version.</summary>
    public static void SetVersion(AppVersion version)
    {
        try
        {
            using var entry = Registry.CurrentUser.OpenSubKey(Key, writable: true);
            // A copy that runs from somewhere else, for example from Downloads, isn't the installed one.
            if (entry?.GetValue("InstallLocation") is not string folder ||
                !string.Equals(Path.TrimEndingDirectorySeparator(folder), Path.GetDirectoryName(Environment.ProcessPath), StringComparison.OrdinalIgnoreCase)) return;
            if (entry.GetValue("DisplayVersion") as string != version.Text) entry.SetValue("DisplayVersion", version.Text);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // Only a number in a list. SotaHub itself shows the right one.
        }
    }
}
