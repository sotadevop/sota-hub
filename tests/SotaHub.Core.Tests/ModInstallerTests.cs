using System.IO.Compression;

namespace SotaHub.Core.Tests;

public sealed class ModInstallerTests : IDisposable
{
    private const string Needs26 = """
        "minecraft":"~26.3","fabricloader":">=0.19.5","java":">=25"
        """;

    private readonly string _folder = Directory.CreateTempSubdirectory("sotahub").FullName;
    private readonly FakeWeb _web = new();
    private readonly PrismInstance _instance;
    private readonly ModInstaller _installer;
    private readonly HubApp _app;
    private AppRelease Old => _app.Releases[1];
    private AppRelease New => _app.Releases[0];
    private string Mods => _instance.ModsFolder;
    private string Kept => Path.Combine(_folder, "kept");
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public ModInstallerTests()
    {
        _instance = new PrismInstance("main", "Survival", Path.Combine(_folder, "minecraft"), "26.3", "0.20.1");
        var http = new HttpClient(_web);
        _installer = new ModInstaller(http, new GitHubLogin(http, new FakeStore(), "client"), Kept) { Instance = _instance };
        _app = Mod(Release("1.1.0", Jar("demo", "1.1.0", Needs26)), Release("1.0.0", Jar("demo", "1.0.0", Needs26)));
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static byte[] Jar(string id, string version, string needs = "", string more = "", byte[]? packed = null)
    {
        using var file = new MemoryStream();
        using (var jar = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var writer = new StreamWriter(jar.CreateEntry("fabric.mod.json").Open()))
            {
                writer.Write($$"""{"schemaVersion":1,"id":"{{id}}","version":"{{version}}","description":"Two""" + "\n" + $$"""lines","depends":{ {{needs}} }{{more}} }""");
            }

            if (packed is not null)
            {
                using var inner = jar.CreateEntry("META-INF/jars/packed.jar").Open();
                inner.Write(packed);
            }
        }

        return file.ToArray();
    }

    private AppRelease Release(string version, byte[] jar, string? minecraft = "26.3")
    {
        var release = new AppRelease(AppVersion.TryParse(version)!, false, $"demo-{version}+mc{minecraft}.jar",
            new Uri($"https://example.test/{version}"), jar.Length, Make.Hash(jar), minecraft);
        _web.File(release.Download.ToString(), jar);
        return release;
    }

    private static HubApp Mod(params AppRelease[] releases) => Make.App(releases) with { ModId = "demo" };

    private void Add(string name, byte[] jar)
    {
        Directory.CreateDirectory(Mods);
        File.WriteAllBytes(Path.Combine(Mods, name), jar);
    }

    private string[] Files => [.. Directory.GetFiles(Mods).Select(f => Path.GetFileName(f)!).Order()];

    private Task<InstalledApp?> Find(HubApp? app = null) => _installer.FindInstalledAsync(app ?? _app, Cancel);

    [Fact]
    public async Task Installs_updates_goes_back_and_removes()
    {
        Assert.Null(await Find());
        await _installer.InstallAsync(_app, Old, null, Cancel);
        Add("other.jar", Jar("other", "1"));
        Assert.Equal("1.0.0", (await Find())!.Release!.Version.Text);
        Assert.Null((await Find())!.Warning);

        await _installer.InstallAsync(_app, New, null, Cancel);
        Assert.Equal(["demo-1.1.0+mc26.3.jar", "other.jar"], Files);
        await _installer.InstallAsync(_app, Old, null, Cancel);
        Assert.Equal(["demo-1.0.0+mc26.3.jar", "other.jar"], Files);

        await _installer.UninstallAsync(_app, Cancel);
        Assert.Equal(["other.jar"], Files);
        Assert.False(Directory.Exists(Kept));
    }

    [Fact]
    public async Task Replaces_a_copy_with_another_name_and_keeps_it_when_GitHub_does_not_have_it()
    {
        var own = Jar("demo", "1.0.5-test");
        Add("my own build.jar", own);
        Assert.Null((await Find())!.Release);
        await _installer.InstallAsync(_app, New, null, Cancel);
        Assert.Equal(["demo-1.1.0+mc26.3.jar"], Files);
        Assert.Equal(own, File.ReadAllBytes(Assert.Single(Directory.GetFiles(Kept))));
    }

    [Fact]
    public async Task A_mod_that_is_switched_off_stays_off()
    {
        await _installer.InstallAsync(_app, Old, null, Cancel);
        File.Move(Path.Combine(Mods, Old.FileName), Path.Combine(Mods, Old.FileName + ".disabled"));
        Assert.True((await Find())!.IsOff);
        await _installer.InstallAsync(_app, New, null, Cancel);
        Assert.Equal(["demo-1.1.0+mc26.3.jar.disabled"], Files);
        Assert.Equal("1.1.0", (await Find())!.Release!.Version.Text);
    }

    [Fact]
    public async Task Changes_nothing_while_Minecraft_is_open()
    {
        await _installer.InstallAsync(_app, Old, null, Cancel);
        var log = Path.Combine(_instance.GameFolder, "logs", "latest.log");
        Directory.CreateDirectory(Path.GetDirectoryName(log)!);
        using var open = new FileStream(log, FileMode.Create, FileAccess.Write, FileShare.None);
        await Assert.ThrowsAsync<GameOpenException>(() => _installer.InstallAsync(_app, New, null, Cancel));
        await Assert.ThrowsAsync<GameOpenException>(() => _installer.UninstallAsync(_app, Cancel));
        Assert.Equal(["demo-1.0.0+mc26.3.jar"], Files);
    }

    [Fact]
    public async Task Refuses_a_mod_that_does_not_fit_and_keeps_the_old_one()
    {
        await _installer.InstallAsync(_app, Old, null, Cancel);
        foreach (var (needs, reason) in new[]
        {
            ("\"minecraft\":\"~26.4\"", "needs Minecraft 26.4, but Survival has 26.3"),
            ("\"fabricloader\":\">=0.21\"", "needs Fabric Loader 0.21 or newer, but Survival has 0.20.1"),
        })
        {
            var app = Mod(Release("2.0.0", Jar("demo", "2.0.0", needs), minecraft: null), Old);
            var error = await Assert.ThrowsAsync<HubException>(() => _installer.InstallAsync(app, app.Releases[0], null, Cancel));
            Assert.Contains(reason, error.Message);
        }

        var program = Mod(Release("2.0.0", [1, 2, 3]));
        await Assert.ThrowsAsync<HubException>(() => _installer.InstallAsync(program, program.Releases[0], null, Cancel));
        Assert.Equal(["demo-1.0.0+mc26.3.jar"], Files);
    }

    [Fact]
    public void Offers_only_versions_for_the_Minecraft_of_the_instance()
    {
        var app = Mod(Release("3.0.0", [1], "26.4"), Release("2.0.0", [2], "26.3"), Release("1.0.0", [3], null));
        Assert.Equal(["2.0.0", "1.0.0"], _installer.Offer(app).Releases.Select(r => r.Version.Text));
        _installer.Instance = null;
        Assert.Equal(3, _installer.Offer(app).Releases.Count);
    }

    [Fact]
    public async Task Says_which_other_mods_are_missing_or_in_the_way()
    {
        var jar = Jar("demo", "1.0.0", """
            "fabric-api":"*","architectury":">=22.0.0","minecraft":"~26.3"
            """, """
            ,"breaks":{"betamenu":"*"}
            """);
        var app = Mod(Release("1.0.0", jar));
        await _installer.InstallAsync(app, app.Releases[0], null, Cancel);
        var warning = (await Find(app))!.Warning;
        Assert.Contains("needs Fabric API, which is missing", warning);
        Assert.Contains("needs Architectury API 22.0.0 or newer, which is missing", warning);

        Add("fabric-api.jar.disabled", Jar("fabric-api", "0.163.0+26.3"));
        Assert.Contains("Fabric API", (await Find(app))!.Warning);
        Add("fabric-api.jar", Jar("fabric-api", "0.163.0+26.3"));
        Add("architectury.jar", Jar("architectury", "21.0.0"));
        Assert.Equal("Demo needs Architectury API 22.0.0 or newer, but version 21.0.0 is installed. Update it in Prism.", (await Find(app))!.Warning);

        File.Delete(Path.Combine(Mods, "architectury.jar"));
        Add("pack.jar", Jar("pack", "1.0", packed: Jar("architectury", "22.0.5")));
        Assert.Null((await Find(app))!.Warning);

        Add("betamenu.jar", Jar("betamenu", "1.0"));
        Assert.Contains("doesn't work together with betamenu", (await Find(app))!.Warning);

        File.Delete(Path.Combine(Mods, "betamenu.jar"));
        Add("second copy.jar", jar);
        Assert.Contains("more than once", (await Find(app))!.Warning);
    }

    [Fact]
    public async Task Warns_when_the_instance_moved_to_another_Minecraft()
    {
        await _installer.InstallAsync(_app, New, null, Cancel);
        _installer.Instance = _instance with { Minecraft = "26.4" };
        Assert.Contains("needs Minecraft 26.3, but Survival has 26.4", (await Find())!.Warning);
    }

    [Fact]
    public async Task Refuses_a_changed_file()
    {
        await _installer.InstallAsync(_app, Old, null, Cancel);
        var changed = Jar("demo", "1.1.0", Needs26);
        changed[^1]++;
        _web.File(New.Download.ToString(), changed);
        await Assert.ThrowsAsync<HubException>(() => _installer.InstallAsync(_app, New, null, Cancel));
        Assert.Equal(["demo-1.0.0+mc26.3.jar"], Files);
    }

    [Fact]
    public async Task Asks_for_an_instance_first()
    {
        _installer.Instance = null;
        Assert.Null(await Find());
        var error = await Assert.ThrowsAsync<HubException>(() => _installer.InstallAsync(_app, New, null, Cancel));
        Assert.Contains("Choose", error.Message);
    }
}
