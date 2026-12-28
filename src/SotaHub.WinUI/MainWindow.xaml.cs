using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Reflection;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using SotaHub.Core;
using Windows.Graphics;
using Windows.Storage.Pickers;

namespace SotaHub.WinUI;

public sealed partial class MainWindow : Window
{
    private const string Owner = "sotadevop";
    private const string Repo = "sota-hub";

    // Names the GitHub App "SotaHub by sota" in the sign-in. It is public, not a secret.
    private const string GitHubClientId = "Iv23liDkQHncsbwcU7yE";

    private readonly Catalog _catalog;
    private readonly Installer _installer;
    private readonly ModInstaller _modInstaller;
    private readonly Settings _settings;
    private readonly GitHubLogin _login;
    private readonly DispatcherTimer _hourly = new() { Interval = TimeSpan.FromHours(1) };
    private readonly TaskbarProgress _taskbar;
    private readonly nint _handle;
    private List<AppViewModel> _apps = [];
    private bool _refreshing;
    private bool _refreshAgain;

    public MainWindow()
    {
        var http = Catalog.CreateClient();
        _catalog = new Catalog(http, Owner, Repo);
        _settings = Settings.Load(Path.Combine(App.DataFolder, "settings.json"));
        _login = new GitHubLogin(http, new CredentialStore("SotaHub GitHub sign-in"), GitHubClientId);
        _installer = new Installer(http, App.Shell, _login, App.Programs);
        _modInstaller = new ModInstaller(http, _login, Path.Combine(App.DataFolder, "Replaced mods"));
        Minecraft = new MinecraftViewModel(_modInstaller, Path.Combine(App.DataFolder, "minecraft.json"));
        Minecraft.InstanceChanged += OnInstanceChanged;
        var update = new SelfUpdate(http, _catalog, ReleaseSignature.Sota, Environment.ProcessPath!, RunningVersion());
        Own = new SelfUpdateViewModel(update, _login);

        InitializeComponent();
        _handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        _taskbar = new TaskbarProgress(_handle);

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "SotaHub.ico"));
        var scale = NativeMethods.GetDpiForWindow(_handle) / 96.0;
        var screen = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        var width = Math.Min((int)(960 * scale), screen.Width);
        var height = Math.Min((int)(640 * scale), screen.Height);
        AppWindow.MoveAndResize(new RectInt32(screen.X + (screen.Width - width) / 2, screen.Y + (screen.Height - height) / 2, width, height));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)(640 * scale);
            presenter.PreferredMinimumHeight = (int)(400 * scale);
        }

        _hourly.Tick += async (_, _) => await RefreshAsync();
        _hourly.Start();
        _ = RefreshAsync();
        _ = Task.Run(() => update.CleanUpAsync(AppContext.BaseDirectory));
        UninstallEntry.SetVersion(update.Running);
    }

    public ObservableCollection<AppViewModel> Shown { get; } = [];

    public ObservableCollection<AppViewModel> ShownMods { get; } = [];

    public SelfUpdateViewModel Own { get; }

    public MinecraftViewModel Minecraft { get; }

    private static AppVersion RunningVersion()
    {
        // The build adds "+" and the commit behind the version.
        var text = typeof(App).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        return AppVersion.TryParse(text.Split('+')[0])!;
    }

    /// <param name="signInChanged">Other apps can be seen now, so a check that is already running is not enough.</param>
    private async Task RefreshAsync(bool signInChanged = false)
    {
        if (_refreshing)
        {
            _refreshAgain |= signInChanged;
            return;
        }

        _refreshing = true;
        try
        {
            do
            {
                _refreshAgain = false;
                await CheckEverythingAsync();
            }
            while (_refreshAgain);
        }
        finally
        {
            _refreshing = false;
        }
    }

    private async Task CheckEverythingAsync()
    {
        RefreshButton.IsEnabled = false;
        Problem.IsOpen = false;
        Empty.Visibility = Visibility.Collapsed;
        Loading.Visibility = _apps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        try
        {
            var (found, token) = await LoadAppsAsync();
            if (found.Any(a => a.IsMod)) await Minecraft.LoadAsync();
            var apps = new List<AppViewModel>();
            foreach (var app in found)
            {
                var item = _apps.Find(a => a.Id == app.Id);
                if (item is null)
                {
                    item = new AppViewModel(app, app.IsMod ? _modInstaller : _installer, _settings);
                    item.PropertyChanged += OnAppChanged;
                }

                await item.RefreshAsync(app);
                _ = item.LoadIconAsync(_catalog, token);
                apps.Add(item);
            }

            // An app that is just being changed stays until that is done, even if it can't be seen any more.
            _apps = [.. apps, .. _apps.Where(a => a.IsBusy && !apps.Contains(a))];
            foreach (var item in _apps) _ = item.UpdateByItselfAsync();
        }
        catch (HubException e)
        {
            Problem.Message = e.Message;
            Problem.IsOpen = true;
        }
        finally
        {
            Loading.Visibility = Visibility.Collapsed;
            RefreshButton.IsEnabled = true;
        }

        Filter();

        // Also when the list didn't load: a new SotaHub may be what fixes that.
        await Own.CheckAsync(quiet: Problem.IsOpen);
    }

    private async Task<(IReadOnlyList<HubApp> Apps, string? Token)> LoadAppsAsync()
    {
        var token = await _login.GetTokenAsync();
        try
        {
            return (await _catalog.LoadAsync(token), token);
        }
        catch (SignInException)
        {
            // Access was withdrawn on GitHub, so the saved sign-in is worthless. The public apps still work.
            _login.EndSignIn();
            return (await _catalog.LoadAsync(token: null), null);
        }
    }

    private void Filter()
    {
        var wanted = _apps.Where(a =>
            a.Name.Contains(Search.Text, StringComparison.CurrentCultureIgnoreCase) ||
            a.Description.Contains(Search.Text, StringComparison.CurrentCultureIgnoreCase)).ToList();
        Show(Shown, [.. wanted.Where(a => !a.IsMod)]);
        Show(ShownMods, [.. wanted.Where(a => a.IsMod)]);
        Mods.Visibility = ShownMods.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        Empty.Text = _apps.Count == 0 ? "No apps for Windows yet" : "No app matches your search";
        Empty.Visibility = wanted.Count == 0 && !Problem.IsOpen ? Visibility.Visible : Visibility.Collapsed;
    }

    private static void Show(ObservableCollection<AppViewModel> list, List<AppViewModel> wanted)
    {
        if (wanted.SequenceEqual(list)) return;
        list.Clear();
        foreach (var app in wanted) list.Add(app);
    }

    private async void OnInstanceChanged(object? sender, EventArgs e) =>
        await Task.WhenAll(_apps.Where(a => a.IsMod).Select(a => a.MoveAsync()));

    private async void OnPrismFolder(object sender, RoutedEventArgs e)
    {
        var picker = new FolderPicker();
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, _handle);
        if (await picker.PickSingleFolderAsync() is { } folder) await Minecraft.ShowFolderAsync(folder.Path);
    }

    /// <summary>Shows the download on the taskbar button too.</summary>
    private void OnAppChanged(object? sender, PropertyChangedEventArgs e)
    {
        var loading = _apps.Where(a => a.IsLoading).ToList();
        _taskbar.Show(loading.Count == 0 ? null : loading.Average(a => a.Percent));
    }

    private static AppViewModel Of(object sender) => (AppViewModel)((FrameworkElement)sender).Tag;

    private async void OnAct(object sender, RoutedEventArgs e)
    {
        var app = Of(sender);
        if (app.RiskyVersion is { } version && !await AskAsync(
            $"Go back to {app.Name} {version}?",
            "A world that you saved with a newer version may lose things or not open any more. To be safe, copy the world first: in Prism, edit the instance, choose Worlds and then Copy.",
            "Go back")) return;
        if (app.UnknownFile is { } file && !await AskAsync(
            $"Replace {app.Name}?",
            $"SotaHub doesn't know the version that is installed now. It could be one you built yourself, or another program with the same name: {file}",
            "Replace")) return;
        await app.ActAsync();
    }

    private async void OnOpen(object sender, RoutedEventArgs e) => await Of(sender).OpenAsync();

    private async void OnPage(object sender, RoutedEventArgs e) => await Windows.System.Launcher.LaunchUriAsync(Of(sender).Page);

    private async void OnUninstall(object sender, RoutedEventArgs e)
    {
        var app = Of(sender);
        var text = app.IsMod
            ? "The mod is removed from the Prism instance. Your worlds stay, but the things the mod added to them, such as blocks and items, are lost when you open them without it."
            : "The program goes to the Recycle Bin, with everything in its folder. Things you made with it stay.";
        if (await AskAsync($"Uninstall {app.Name}?", text, "Uninstall")) await app.UninstallAsync();
    }

    private async Task<bool> AskAsync(string title, string text, string action)
    {
        var question = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = title,
            Content = text,
            PrimaryButtonText = action,
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close,
        };
        return await question.ShowAsync() == ContentDialogResult.Primary;
    }

    private async void OnOwnAct(object sender, RoutedEventArgs e)
    {
        if (Own.IsBusy) Own.Cancel();
        else if (Own.SignInFailed) await SignInAsync();
        else if (!Own.HasUpdate) await Own.CheckAsync();
        else if (await Own.DownloadAsync())
        {
            // Restarting now would break off what another app is doing.
            while (_apps.Any(a => a.IsBusy)) await Task.Delay(250);
            Own.Restart();
        }
    }

    private void OnOwnClosed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        if (args.Reason == InfoBarCloseReason.CloseButton) Own.HideProblem();
    }

    private async void OnSign(object sender, RoutedEventArgs e)
    {
        if (Own.IsSignedIn)
        {
            Own.SignOut();
            await RefreshAsync(signInChanged: true);
        }
        else
        {
            await SignInAsync();
        }
    }

    private async Task SignInAsync()
    {
        string? key = null;
        if (!_login.HasKey && (key = await AskForKeyAsync()) is null) return;
        if (!await Own.SignInAsync(key)) return;
        // The browser is in front now, so bring the person back.
        Activate();
        await RefreshAsync(signInChanged: true);
    }

    /// <summary>Returns null when the person changed their mind.</summary>
    private async Task<string?> AskForKeyAsync()
    {
        var key = new PasswordBox { Header = "Key" };
        var question = new ContentDialog
        {
            XamlRoot = Content.XamlRoot,
            Title = "Sign in to see private apps",
            Content = new StackPanel
            {
                Spacing = 16,
                Children =
                {
                    new TextBlock
                    {
                        Text = "Only sota needs this. All public apps and new versions of SotaHub come without signing in.\n\n" +
                            "Paste the client secret of the GitHub App \u201cSotaHub by sota\u201d. SotaHub keeps it in the Windows Credential Manager on this computer.",
                        TextWrapping = TextWrapping.Wrap,
                    },
                    key,
                },
            },
            PrimaryButtonText = "Continue",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = false,
        };
        key.PasswordChanged += (_, _) => question.IsPrimaryButtonEnabled = key.Password.Trim().Length > 0;
        return await question.ShowAsync() == ContentDialogResult.Primary ? key.Password.Trim() : null;
    }

    private async void OnRefresh(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async void OnRefreshKey(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        await RefreshAsync();
    }

    private void OnFind(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        Search.Focus(FocusState.Keyboard);
    }

    private void OnSearch(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args) => Filter();
}
