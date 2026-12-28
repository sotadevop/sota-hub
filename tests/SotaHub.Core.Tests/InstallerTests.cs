namespace SotaHub.Core.Tests;

public sealed class InstallerTests : IDisposable
{
    private static readonly byte[] OldFile = [1, 2, 3];
    private static readonly byte[] NewFile = [.. Enumerable.Range(0, 200_000).Select(i => (byte)i)];
    private readonly string _folder = Directory.CreateTempSubdirectory("sotahub").FullName;
    private readonly string _programs;
    private readonly string _list;
    private readonly FakeWeb _web = new();
    private readonly FakeShell _shell = new();
    private readonly FakeStore _store = new();
    private readonly AppRelease _old = Make.Release("1.0.0", OldFile);
    private readonly AppRelease _new = Make.Release("1.1.0", NewFile);
    private readonly HubApp _app;
    private readonly InstalledPrograms _installed;
    private readonly Installer _installer;
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public InstallerTests()
    {
        _programs = Directory.CreateDirectory(Path.Combine(_folder, "Programs")).FullName;
        _list = Path.Combine(_folder, "SotaHub", "installed apps.txt");
        _installed = new InstalledPrograms(_shell, _programs, _list);
        _app = Make.App(_new, _old);
        var http = new HttpClient(_web);
        _installer = new Installer(http, _shell, new GitHubLogin(http, _store, "client"), _installed);
        _web.File(_old.Download.ToString(), OldFile);
        _web.File(_new.Download.ToString(), NewFile);
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private sealed class Log : IProgress<long>
    {
        public List<long> Values { get; } = [];
        public void Report(long value) => Values.Add(value);
    }

    [Fact]
    public async Task Installs_updates_and_uninstalls()
    {
        Assert.Null(await _installer.FindInstalledAsync(_app, Cancel));

        await _installer.InstallAsync(_app, _old, null, Cancel);
        Assert.Equal("1.0.0", (await _installer.FindInstalledAsync(_app, Cancel))!.Release!.Version.Text);
        Assert.Contains("Demo", _shell.StartMenu);

        var log = new Log();
        await _installer.InstallAsync(_app, _new, log, Cancel);
        Assert.Equal("1.1.0", (await _installer.FindInstalledAsync(_app, Cancel))!.Release!.Version.Text);
        Assert.Equal(NewFile.Length, log.Values[^1]);
        Assert.Equal(log.Values.Order(), log.Values);
        Assert.Single(Directory.GetFiles(Path.Combine(_programs, "Demo")));

        await _installer.UninstallAsync(_app, Cancel);
        Assert.Null(await _installer.FindInstalledAsync(_app, Cancel));
        Assert.Empty(_shell.StartMenu);
        Assert.Equal(["Demo"], _shell.RecycleBin);
        Assert.Empty(Directory.GetFileSystemEntries(_programs));
    }

    [Fact]
    public async Task Goes_back_to_an_older_version()
    {
        await _installer.InstallAsync(_app, _new, null, Cancel);
        await _installer.InstallAsync(_app, _old, null, Cancel);
        Assert.Equal("1.0.0", (await _installer.FindInstalledAsync(_app, Cancel))!.Release!.Version.Text);
    }

    [Fact]
    public async Task Uses_the_sign_in_for_private_apps_only()
    {
        _store.Secret = """{"Access":"token"}""";
        await _installer.InstallAsync(_app, _old, null, Cancel);
        Assert.Null(_web.Asked[^1].Token);

        var secret = _app with { IsPrivate = true };
        await _installer.InstallAsync(secret, _new, null, Cancel);
        Assert.Equal("token", _web.Asked[^1].Token);

        _store.Secret = null;
        var error = await Assert.ThrowsAsync<HubException>(() => _installer.InstallAsync(secret, _old, null, Cancel));
        Assert.Contains("Sign in", error.Message);
        Assert.Equal(NewFile, File.ReadAllBytes(_installer.ExePath(secret)));
    }

    [Fact]
    public async Task Refuses_a_changed_file_and_keeps_the_old_version()
    {
        await _installer.InstallAsync(_app, _old, null, Cancel);
        var changed = NewFile.ToArray();
        changed[^1]++;
        _web.File(_new.Download.ToString(), changed);

        await Assert.ThrowsAsync<HubException>(() => _installer.InstallAsync(_app, _new, null, Cancel));
        Assert.Equal(OldFile, File.ReadAllBytes(_installer.ExePath(_app)));
        Assert.Single(Directory.GetFiles(Path.Combine(_programs, "Demo")));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public async Task Refuses_a_file_of_the_wrong_size(int difference)
    {
        _web.File(_new.Download.ToString(), new byte[NewFile.Length + difference]);
        await Assert.ThrowsAsync<HubException>(() => _installer.InstallAsync(_app, _new, null, Cancel));
        Assert.Empty(Directory.GetFileSystemEntries(_programs));
    }

    [Fact]
    public async Task Keeps_the_old_version_when_the_app_stays_open()
    {
        await _installer.InstallAsync(_app, _old, null, Cancel);
        _shell.CanClose = false;

        var error = await Assert.ThrowsAsync<HubException>(() => _installer.InstallAsync(_app, _new, null, Cancel));
        Assert.Contains("still open", error.Message);
        Assert.Equal(OldFile, File.ReadAllBytes(_installer.ExePath(_app)));

        await Assert.ThrowsAsync<HubException>(() => _installer.UninstallAsync(_app, Cancel));
        Assert.True(File.Exists(_installer.ExePath(_app)));
    }

    [Fact]
    public async Task Opens_a_running_app_again_after_the_update()
    {
        await _installer.InstallAsync(_app, _old, null, Cancel);
        Assert.Empty(_shell.Started);

        _shell.Runs = true;
        await _installer.InstallAsync(_app, _new, null, Cancel);
        Assert.Equal([_installer.ExePath(_app)], _shell.Started);
    }

    [Fact]
    public async Task Does_not_open_an_app_that_was_closed_or_stayed_open()
    {
        await _installer.InstallAsync(_app, _old, null, Cancel);
        await _installer.InstallAsync(_app, _new, null, Cancel);
        Assert.Empty(_shell.Started);

        _shell.Runs = true;
        _shell.CanClose = false;
        await Assert.ThrowsAsync<HubException>(() => _installer.InstallAsync(_app, _old, null, Cancel));
        Assert.Empty(_shell.Started);
    }

    [Fact]
    public async Task Cancel_leaves_nothing_behind()
    {
        using var cancel = new CancellationTokenSource();
        var stop = new StopAfterFirst(cancel);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _installer.InstallAsync(_app, _new, stop, cancel.Token));
        Assert.Empty(Directory.GetFileSystemEntries(_programs));
    }

    private sealed class StopAfterFirst(CancellationTokenSource cancel) : IProgress<long>
    {
        public void Report(long value) => cancel.Cancel();
    }

    [Fact]
    public async Task Finds_a_copy_it_does_not_know()
    {
        Directory.CreateDirectory(Path.Combine(_programs, "Demo"));
        await File.WriteAllBytesAsync(_installer.ExePath(_app), [9, 9], Cancel);
        var found = await _installer.FindInstalledAsync(_app, Cancel);
        Assert.NotNull(found);
        Assert.Null(found.Release);
    }

    [Fact]
    public async Task Never_moves_into_the_folder_of_another_program()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_programs, "Demo")).FullName;
        var other = Path.Combine(folder, "something else.exe");
        await File.WriteAllBytesAsync(other, [9, 9], Cancel);

        var error = await Assert.ThrowsAsync<HubException>(() => _installer.InstallAsync(_app, _new, null, Cancel));
        Assert.Contains(folder, error.Message);
        Assert.Equal([other], Directory.GetFileSystemEntries(folder));
        Assert.Empty(_web.Asked);
    }

    [Fact]
    public async Task Installs_where_a_broken_off_download_was_left()
    {
        Directory.CreateDirectory(Path.Combine(_programs, "Demo"));
        await File.WriteAllBytesAsync(_installer.ExePath(_app) + ".download", [9, 9], Cancel);
        await _installer.InstallAsync(_app, _new, null, Cancel);
        Assert.Equal([_installer.ExePath(_app)], Directory.GetFileSystemEntries(Path.Combine(_programs, "Demo")));
    }

    [Fact]
    public async Task Explains_a_failed_download()
    {
        _web.Pages.Clear();
        var error = await Assert.ThrowsAsync<HubException>(() => _installer.InstallAsync(_app, _new, null, Cancel));
        Assert.Contains("internet", error.Message);
        Assert.Empty(Directory.GetFileSystemEntries(_programs));
    }

    [Fact]
    public async Task Lists_the_apps_that_can_be_removed_together_with_SotaHub()
    {
        await _installer.FindInstalledAsync(_app, Cancel);
        Assert.False(File.Exists(_list));

        await _installer.InstallAsync(_app, _old, null, Cancel);
        await _installer.FindInstalledAsync(_app, Cancel);
        Assert.Equal(["Demo"], File.ReadAllLines(_list));

        // Built by hand and put in the same place, so it isn't SotaHub's to remove.
        await File.WriteAllBytesAsync(_installer.ExePath(_app), [9, 9], Cancel);
        await _installer.FindInstalledAsync(_app, Cancel);
        Assert.Empty(_installed.Load());

        await _installer.InstallAsync(_app, _new, null, Cancel);
        await _installer.FindInstalledAsync(_app, Cancel);
        await _installer.UninstallAsync(_app, Cancel);
        Assert.Empty(_installed.Load());
    }

    [Fact]
    public async Task Removes_all_its_apps_and_nothing_else()
    {
        foreach (var name in new[] { "Demo", "Other", "Stranger" })
        {
            Directory.CreateDirectory(Path.Combine(_programs, name));
            await File.WriteAllBytesAsync(_installed.ExePath(name), OldFile, Cancel);
        }

        _installed.Note("Demo", isOurs: true);
        _installed.Note("Other", isOurs: true);
        // Someone may have changed the file. None of these may lead out of the programs folder, or delete it.
        await File.AppendAllLinesAsync(_list, ["..", ".", "", "..\\SotaHub", "../SotaHub", "Str*"], Cancel);

        _shell.CanClose = false;
        await _installed.RemoveAllAsync(Cancel);
        Assert.Equal(["Demo", "Other"], _installed.Load());
        Assert.True(File.Exists(_installed.ExePath("Demo")));

        _shell.CanClose = true;
        await _installed.RemoveAllAsync(Cancel);
        Assert.Empty(_installed.Load());
        Assert.Equal([Path.Combine(_programs, "Stranger")], Directory.GetFileSystemEntries(_programs));
        Assert.True(File.Exists(_list));
    }
}
