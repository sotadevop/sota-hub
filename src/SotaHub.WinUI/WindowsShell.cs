using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices.ComTypes;
using SotaHub.Core;

namespace SotaHub.WinUI;

internal sealed class WindowsShell : ISystemShell
{
    public bool IsRunning(string exePath) => Running(exePath).Count > 0;

    public void Start(string exePath)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(exePath) { WorkingDirectory = Path.GetDirectoryName(exePath)! });
        }
        catch (Win32Exception)
        {
            // The update itself worked; the program can still be opened from the Start menu.
        }
    }

    public async Task<bool> CloseAsync(string exePath, CancellationToken cancel)
    {
        foreach (var process in Running(exePath)) NativeMethods.AskToClose(process);
        for (var i = 0; i < 25; i++)
        {
            if (Running(exePath).Count == 0) return true;
            await Task.Delay(200, cancel);
        }

        return false;
    }

    public void MoveToRecycleBin(string folder)
    {
        var work = new NativeMethods.FileOperation
        {
            Action = NativeMethods.FO_DELETE,
            // The list of paths ends with an empty one, so there are two zeros at the end. The second comes by itself.
            From = folder + '\0',
            // Without any window, because the uninstaller waits for this and nobody may be there to answer.
            Flags = NativeMethods.FOF_ALLOWUNDO | NativeMethods.FOF_SILENT | NativeMethods.FOF_NOCONFIRMATION | NativeMethods.FOF_NOERRORUI,
        };
        var result = NativeMethods.SHFileOperationW(ref work);
        if (result != 0 || work.WasAborted) throw new IOException($"Windows couldn't move it to the Recycle Bin (error {result}). Maybe one of its files is open.");
    }

    public void AddStartMenuEntry(string name, string exePath, string description)
    {
        var link = (NativeMethods.IShellLinkW)new NativeMethods.ShellLink();
        link.SetPath(exePath);
        link.SetWorkingDirectory(Path.GetDirectoryName(exePath)!);
        link.SetDescription(description);
        ((IPersistFile)link).Save(StartMenuPath(name), true);
    }

    public void RemoveStartMenuEntry(string name) => File.Delete(StartMenuPath(name));

    private static string StartMenuPath(string name) =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), name + ".lnk");

    private static List<int> Running(string exePath)
    {
        var ids = new List<int>();
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exePath)))
        {
            using (process)
            {
                try
                {
                    // A program with the same name from another folder is none of our business.
                    if (string.Equals(process.MainModule?.FileName, exePath, StringComparison.OrdinalIgnoreCase)) ids.Add(process.Id);
                }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException)
                {
                    // It just closed, or belongs to another user.
                }
            }
        }

        return ids;
    }
}
