using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SotaHub.Core;

namespace SotaHub.WinUI;

/// <summary>The bar above the apps that keeps SotaHub itself up to date, and the line with its version below them.</summary>
public sealed partial class SelfUpdateViewModel(SelfUpdate update, GitHubLogin login) : INotifyPropertyChanged
{
    private AppRelease? _ready;
    private CancellationTokenSource? _work;
    private long _bytes;
    private bool _isSigningIn;
    private bool _isWaiting;
    private string _error = "";

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IsSignedIn { get; private set; } = login.IsSignedIn;
    public bool HasUpdate => _ready is not null;
    public bool IsBusy => _work is not null;
    public bool IsLoading => IsBusy && !_isSigningIn;
    public bool IsOpen => IsBusy || _error.Length > 0 || _ready is not null;

    /// <summary>The last problem was with signing in, not with an update.</summary>
    public bool SignInFailed { get; private set; }

    /// <summary>Nobody has to sign in, so that problem can be put away.</summary>
    public bool CanClose => !IsBusy && SignInFailed;

    public InfoBarSeverity Severity => _error.Length > 0 ? InfoBarSeverity.Error : InfoBarSeverity.Informational;
    public double Percent => _ready is null ? 0 : 100.0 * _bytes / Math.Max(1, _ready.Size);
    public bool CanAct => !_isWaiting;

    public string Title => this switch
    {
        { _isSigningIn: true } => "Waiting for GitHub",
        { SignInFailed: true } => "Signing in didn't work",
        { _error.Length: > 0 } => "SotaHub couldn't update itself",
        { _ready: { } release, IsLoading: true } => $"Downloading SotaHub {release.Version}",
        { _ready: { } release } => $"SotaHub {release.Version} is ready",
        _ => "",
    };

    public string Message => this switch
    {
        { _isSigningIn: true } => "Approve SotaHub in your browser. It continues here by itself.",
        { _error.Length: > 0 } => _error,
        { _isWaiting: true } => "SotaHub restarts as soon as your other apps are done.",
        { _ready: { } release, IsLoading: true } => AppViewModel.SizeOf(_bytes, release.Size),
        { _ready: not null } => $"You have {update.Running}. SotaHub restarts to update.",
        _ => "",
    };

    public string ActionText => this switch
    {
        { IsBusy: true } => "Cancel",
        { _error.Length: > 0 } => "Try again",
        _ => "Update SotaHub",
    };

    public Style ActionStyle => (Style)Application.Current.Resources[
        !IsBusy && _ready is not null ? "AccentButtonStyle" : "DefaultButtonStyle"];

    public string VersionText => $"SotaHub {update.Running}";
    public bool CanSign => !IsBusy && !_isWaiting;
    public string SignText => IsSignedIn ? "Sign out of GitHub" : "Sign in to GitHub";

    /// <param name="quiet">Leaves out problems, for when the window already says that GitHub can't be reached.</param>
    public async Task CheckAsync(bool quiet = false)
    {
        // A problem with signing in stays until the person has seen it.
        if (IsBusy || _isWaiting || SignInFailed) return;
        try
        {
            _ready = await Task.Run(() => update.FindAsync());
            _error = "";
        }
        catch (HubException e)
        {
            _error = quiet ? "" : e.Message;
        }

        IsSignedIn = login.IsSignedIn;
        Changed();
    }

    /// <summary>Signs in through the browser. Returns false if it was cancelled or failed.</summary>
    /// <param name="key">Null when it was given before.</param>
    public async Task<bool> SignInAsync(string? key)
    {
        _isSigningIn = true;
        var done = await RunAsync(cancel => login.SignInAsync(OpenAsync, key, cancel));
        _isSigningIn = false;
        SignInFailed = _error.Length > 0;
        Changed();
        return done;

        static async Task OpenAsync(Uri page)
        {
            if (!await Windows.System.Launcher.LaunchUriAsync(page)) throw new HubException("Windows couldn't open your browser.");
        }
    }

    /// <summary>Downloads the new version. Returns false if it was cancelled or failed.</summary>
    public async Task<bool> DownloadAsync()
    {
        if (_ready is not { } release) return false;
        _bytes = 0;
        var shown = -1;
        var progress = new Progress<long>(bytes =>
        {
            _bytes = bytes;
            if ((int)Percent == shown) return;
            shown = (int)Percent;
            Changed();
        });
        if (!await RunAsync(cancel => Task.Run(() => update.DownloadAsync(release, progress, cancel)))) return false;
        _isWaiting = true;
        Changed();
        return true;
    }

    private async Task<bool> RunAsync(Func<CancellationToken, Task> work)
    {
        if (IsBusy || _isWaiting) return false;
        _work = new CancellationTokenSource();
        _error = "";
        SignInFailed = false;
        Changed();
        try
        {
            await work(_work.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (HubException e)
        {
            _error = e.Message;
            return false;
        }
        finally
        {
            _work.Dispose();
            _work = null;
            IsSignedIn = login.IsSignedIn;
            Changed();
        }
    }

    public void Cancel() => _work?.Cancel();

    /// <summary>Continues in the new version. Only comes back when that failed.</summary>
    public void Restart()
    {
        try
        {
            App.RestartInto(update);
        }
        catch (HubException e)
        {
            Fail(e.Message);
        }
    }

    public void Fail(string error)
    {
        _isWaiting = false;
        _error = error;
        Changed();
    }

    public void SignOut()
    {
        Cancel();
        login.SignOut();
        IsSignedIn = false;
        HideProblem();
    }

    public void HideProblem()
    {
        SignInFailed = false;
        _error = "";
        Changed();
    }

    // An empty name tells the interface to read every property again.
    private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}
