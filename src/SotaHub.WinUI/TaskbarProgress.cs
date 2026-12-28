using System.Runtime.InteropServices;

namespace SotaHub.WinUI;

/// <summary>
/// Shows progress on the window's taskbar button, like Explorer does when it copies files. Windows refuses this while
/// there is no taskbar, for example when Explorer hangs or another program replaces it. SotaHub works without it, so nothing here may fail:
/// the progress is left out, and the next change tries again.
/// </summary>
internal sealed class TaskbarProgress(nint window)
{
    private NativeMethods.ITaskbarList3? _taskbar;

    /// <param name="percent">Null when nothing is loading.</param>
    public void Show(double? percent)
    {
        // Without a connection nothing was shown, so there is nothing to take away.
        if (percent is null && _taskbar is null) return;
        _taskbar ??= Connect();
        if (_taskbar is null) return;

        var result = percent is { } value
            ? _taskbar.SetProgressValue(window, (ulong)value, 100)
            : _taskbar.SetProgressState(window, NativeMethods.TaskbarState.None);
        if (result < 0) _taskbar = null;
    }

    private static NativeMethods.ITaskbarList3? Connect()
    {
        try
        {
            var taskbar = (NativeMethods.ITaskbarList3)new NativeMethods.TaskbarList();
            return taskbar.HrInit() < 0 ? null : taskbar;
        }
        catch (Exception e) when (e is COMException or InvalidCastException)
        {
            return null;
        }
    }
}
