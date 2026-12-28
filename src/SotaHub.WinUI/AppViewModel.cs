using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SotaHub.Core;

namespace SotaHub.WinUI;

/// <summary>One app in the list: what it shows and what its buttons do.</summary>
public sealed partial class AppViewModel : INotifyPropertyChanged
{
    private readonly IAppInstaller _installer;
    private readonly Settings _settings;
    private HubApp _all;
    private HubApp _app; // the same with only the versions that can be used here
    private InstalledApp? _installed;
    private AppChoice _choice;
    private CancellationTokenSource? _work;
    private AppRelease? _loading;
    private long _bytes;
    private string _error = "";
    private int _searches;

    public AppViewModel(HubApp app, IAppInstaller installer, Settings settings)
    {
        _all = app;
        _app = app = installer.Offer(app);
        _installer = installer;
        _settings = settings;
        _choice = settings[app.Id];
        Versions = VersionsOf(app);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Id => _app.Id;
    public string Name => _app.Name;
    public string Description => _app.Description;
    public Uri Page => _app.Page;
    public bool IsMod => _app.IsMod;
    public bool HasDescription => Description.Length > 0;
    public ImageSource? Icon { get; private set; }

    /// <summary>Stands in for the picture of an app that has none.</summary>
    public string Letter => HasIcon ? "" : Name[..1].ToUpperInvariant();
    public bool HasIcon => Icon is not null;

    public bool IsBusy => _work is not null;
    public bool IsLoading => _loading is not null;
    public bool IsInstalled => _installed is not null;
    public bool IsIdle => !IsBusy;
    public double Percent => _loading is null ? 0 : 100.0 * _bytes / Math.Max(1, _loading.Size);
    public string Error => _error;
    public bool HasError => _error.Length > 0;

    /// <summary>Why Minecraft wouldn't start with this mod, for example because it needs another one.</summary>
    public string Warning => _installed?.Warning ?? "";
    public bool HasWarning => Warning.Length > 0 && !IsBusy;

    private NextStep Next => NextStep.For(_app, _installed, _choice);

    public string ActionText => IsLoading ? "Cancel" : Next switch
    {
        { Kind: StepKind.Install } => "Install",
        { Kind: StepKind.Update } => "Update",
        { Kind: StepKind.GoBack, Release: { } release } => $"Go back to {release.Version}",
        { Kind: StepKind.Open } => IsMod ? "Installed" : "Open",
        _ => "Not available",
    };

    public string ActionLabel => $"{ActionText} {Name}";
    public bool CanAct => IsLoading || (!IsBusy && Next.Kind != StepKind.Nothing && !(IsMod && Next.Kind == StepKind.Open));

    /// <summary>The version the button goes back to, when that can harm a Minecraft world. Otherwise null.</summary>
    public string? RiskyVersion => IsMod && !IsBusy && Next is { Kind: StepKind.GoBack, Release: { } older } ? older.Version.Text : null;

    /// <summary>The file that the button would replace, when SotaHub doesn't know it. A mod isn't asked about, because its old file is kept.</summary>
    public string? UnknownFile => !IsMod && !IsBusy && Next.ReplacesUnknown(_installed) ? _installed!.File : null;

    public Style ActionStyle => (Style)Application.Current.Resources[
        !IsBusy && (Next.Kind is StepKind.Install or StepKind.Update || Next is { Kind: StepKind.GoBack, IsKept: true })
            ? "AccentButtonStyle" : "DefaultButtonStyle"];

    /// <summary>While an update waits, the installed version can still be opened.</summary>
    public bool ShowOpen => !IsMod && IsInstalled && !IsBusy && Next.Kind != StepKind.Open;

    public string Status
    {
        get
        {
            if (_loading is not null) return $"{(IsInstalled ? "Changing to" : "Installing")} {_loading.Version}";
            if (_installed is null)
            {
                return _app.Releases.Count == 0 ? "No version for this Minecraft yet"
                    : Next.Kind == StepKind.Nothing ? "Only a beta exists so far, choose it under Version"
                    : "Not installed";
            }

            var version = _installed.Release is { } release ? $"Version {release.Version}" : "Unknown version";
            if (_installed.IsOff) version += ", switched off in Prism";
            return Next switch
            {
                { Kind: StepKind.Update, Release: { } wanted } => $"{version}, {wanted.Version} is ready",
                { Kind: StepKind.Open, IsKept: true, Release: { } kept } when _app.Newest(_choice.Channel) is { } newest &&
                    newest.Version.CompareTo(kept.Version) > 0 => $"{version}, the newest is {newest.Version}",
                _ => version,
            };
        }
    }

    public string ProgressText => Percent < 100 ? $"Downloading, {Math.Floor(Percent):0}%" : "Installing";
    public string SizeText => _loading is null ? "" : SizeOf(_bytes, _loading.Size);

    /// <summary>Stays the same list until the catalog changes, because a new list makes the box forget its choice.</summary>
    public List<string> Versions { get; private set; }

    /// <summary>First the two channels, in the order of <see cref="Channel"/>, then every single version.</summary>
    private static List<string> VersionsOf(HubApp app) =>
    [
        app.Newest(Channel.Stable) is { } stable ? $"Newest stable, {stable.Version}" : "Newest stable, none yet",
        app.HasBeta ? $"Newest beta, {app.Newest(Channel.Beta)!.Version}" : "Newest beta, none right now",
        .. app.Releases.Select(r => $"Stay on {r.Version}{(r.IsPrerelease ? " (beta)" : "")}"),
    ];

    private static ReadOnlySpan<byte> PngStart => [0x89, (byte)'P', (byte)'N', (byte)'G'];

    private static readonly int ChannelCount = Enum.GetValues<Channel>().Length;

    public int VersionIndex
    {
        get => _app.Kept(_choice) is { } kept ? ChannelCount + _app.Releases.ToList().IndexOf(kept) : (int)_choice.Channel;
        set
        {
            // The list reports -1 for a moment while its texts are replaced.
            if (value < 0 || value == VersionIndex) return;
            Choose(value < ChannelCount
                ? _choice with { Channel = (Channel)value, StayOn = null }
                : _choice with { StayOn = _app.Releases[value - ChannelCount].Version.Text });
        }
    }

    /// <summary>A version to stay on is never updated, so the switch has nothing to do then.</summary>
    public bool CanAutoUpdate => _app.Kept(_choice) is null;

    public bool AutoUpdate
    {
        get => _choice.AutoUpdate;
        set
        {
            if (value == _choice.AutoUpdate) return;
            Choose(_choice with { AutoUpdate = value });
            _ = UpdateByItselfAsync();
        }
    }

    public async Task RefreshAsync(HubApp app)
    {
        if (IsBusy) return;
        _all = app;
        await FindInstalledAsync();
    }

    /// <summary>The mods go into another Minecraft instance now.</summary>
    public async Task MoveAsync()
    {
        // Whatever is running finishes in the instance it was started for, and looks again after that.
        if (IsBusy) return;
        _error = "";
        await FindInstalledAsync();
    }

    public async Task LoadIconAsync(Catalog catalog, string? token)
    {
        if (HasIcon || await catalog.LoadIconAsync(_app, token) is not { } file) return;
        using var stream = new MemoryStream(file);
        if (file.AsSpan().StartsWith(PngStart))
        {
            var picture = new BitmapImage { DecodePixelWidth = 128 };
            try
            {
                await picture.SetSourceAsync(stream.AsRandomAccessStream());
            }
            catch (COMException)
            {
                return; // Damaged. The letter stays.
            }

            Icon = picture;
        }
        else
        {
            var picture = new SvgImageSource { RasterizePixelWidth = 128, RasterizePixelHeight = 128 };
            if (await picture.SetSourceAsync(stream.AsRandomAccessStream()) != SvgImageSourceLoadStatus.Success) return;
            Icon = picture;
        }

        Changed();
    }

    public async Task UpdateByItselfAsync()
    {
        if (!IsBusy && _choice.AutoUpdate && Next is { Release: { } release } next && next.MayRunByItself(_installed)) await InstallAsync(release, byItself: true);
    }

    public async Task ActAsync()
    {
        if (IsLoading) _work!.Cancel();
        else if (IsBusy) return;
        else if (Next.Kind == StepKind.Open) await OpenAsync();
        else if (Next.Release is { } release) await InstallAsync(release);
    }

    public Task OpenAsync() => RunAsync(_ =>
    {
        var exe = _installed!.File;
        using var process = Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe) });
        return Task.CompletedTask;
    });

    public Task UninstallAsync() => RunAsync(cancel => _installer.UninstallAsync(_all, cancel));

    private Task InstallAsync(AppRelease release, bool byItself = false)
    {
        _loading = release;
        _bytes = 0;
        var shown = -1;
        var progress = new Progress<long>(bytes =>
        {
            if (_loading != release) return;
            _bytes = bytes;
            var percent = (int)Percent;
            if (percent == shown) return;
            shown = percent;
            Changed();
        });
        return RunAsync(cancel => _installer.InstallAsync(_all, release, progress, cancel), byItself);
    }

    /// <summary>Runs one thing at a time per app, and shows what went wrong instead of crashing.</summary>
    /// <param name="byItself">The person didn't ask for it now, so an open Minecraft is no problem to show. The next check tries again.</param>
    private async Task RunAsync(Func<CancellationToken, Task> work, bool byItself = false)
    {
        if (IsBusy) return;
        _work = new CancellationTokenSource();
        _error = "";
        Changed();
        try
        {
            // Off the interface thread, so the window stays smooth.
            await Task.Run(() => work(_work.Token));
        }
        catch (OperationCanceledException)
        {
            // Cancelled by the person: back to how it was.
        }
        catch (GameOpenException) when (byItself)
        {
        }
        catch (Exception e) when (e is HubException or Win32Exception or IOException or UnauthorizedAccessException)
        {
            _error = e.Message;
        }
        finally
        {
            _work.Dispose();
            _work = null;
            _loading = null;
        }

        await FindInstalledAsync();
    }

    private async Task FindInstalledAsync()
    {
        _app = _installer.Offer(_all);
        var versions = VersionsOf(_app);
        if (!versions.SequenceEqual(Versions)) Versions = versions;
        var search = ++_searches;
        try
        {
            var found = await Task.Run(() => _installer.FindInstalledAsync(_all));
            // Another search started meanwhile, maybe in another Minecraft instance. Only the last one counts.
            if (search != _searches) return;
            _installed = found;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _error = e.Message;
        }

        Changed();
    }

    private void Choose(AppChoice choice)
    {
        _choice = choice;
        _error = "";
        try
        {
            _settings.Save(Id, choice);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _error = $"Your choice couldn't be saved: {e.Message}";
        }

        Changed();
    }

    // An empty name tells the interface to read every property again.
    private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

    /// <summary>For example "12.3 of 70.6 MB".</summary>
    internal static string SizeOf(long bytes, long total) => $"{Size(bytes, total)} of {Size(total, total)} {Unit(total)}";

    private static string Unit(long total) => total < 1_000_000 ? "KB" : "MB";

    private static string Size(long bytes, long total) => total < 1_000_000
        ? (bytes / 1000.0).ToString("0", CultureInfo.CurrentCulture)
        : (bytes / 1_000_000.0).ToString("0.0", CultureInfo.CurrentCulture);
}
