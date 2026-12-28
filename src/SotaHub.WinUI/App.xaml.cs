using System.Diagnostics;
using Microsoft.UI.Xaml;
using SotaHub.Core;

namespace SotaHub.WinUI;

public partial class App : Application
{
    private const string OnlyOne = "SotaHub.OnlyOne";
    private static Mutex? _onlyOne;
    private Window? _window;

    /// <summary>Everything SotaHub saves, except the GitHub sign-in. The uninstaller deletes this folder.</summary>
    internal static string DataFolder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SotaHub");

    internal static WindowsShell Shell { get; } = new();

    internal static InstalledPrograms Programs { get; } = new(
        Shell,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
        Path.Combine(DataFolder, "installed apps.txt"));

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => WriteCrash(e.Exception);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // Only the uninstaller starts SotaHub like this. No window opens.
        if (Environment.GetCommandLineArgs().Contains("--remove-apps"))
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await Programs.RemoveAllAsync();
                }
                finally
                {
                    Environment.Exit(0);
                }
            });
            return;
        }

        // Two copies could install the same app at the same time, so a second start shows the first window.
        _onlyOne = new Mutex(true, OnlyOne, out var isFirst);
        if (!isFirst)
        {
            ShowRunningCopy();
            Environment.Exit(0);
        }

        try
        {
            _window = new MainWindow();
            _window.Activate();
        }
        catch (Exception e)
        {
            WriteCrash(e);
            throw;
        }
    }

    /// <summary>Swaps in the downloaded version, starts it and closes this one. Only comes back when that failed.</summary>
    internal static void RestartInto(SelfUpdate update)
    {
        // Otherwise the new version would find this copy still running and close itself.
        _onlyOne?.Dispose();
        try
        {
            update.SwapAndStart(exe =>
            {
                var start = new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe) };
                // The Windows App SDK notes here where this version was unpacked. The new one has its own place.
                start.Environment.Remove("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY");
                using var process = Process.Start(start);
            });
        }
        catch (HubException)
        {
            _onlyOne = new Mutex(true, OnlyOne, out _);
            throw;
        }

        Environment.Exit(0);
    }

    /// <summary>Windows only reports a number when an app like this crashes, so the reason goes in a file.</summary>
    private static void WriteCrash(Exception error)
    {
        try
        {
            Directory.CreateDirectory(DataFolder);
            File.WriteAllText(Path.Combine(DataFolder, "crash.txt"), $"{DateTimeOffset.Now:u}{Environment.NewLine}{error}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Nothing left to do: the app is closing anyway.
        }
    }

    private static void ShowRunningCopy()
    {
        using var self = Process.GetCurrentProcess();
        foreach (var other in Process.GetProcessesByName(self.ProcessName))
        {
            using (other)
            {
                if (other.Id != self.Id && other.MainWindowHandle != 0) NativeMethods.BringToFront(other.MainWindowHandle);
            }
        }
    }
}
