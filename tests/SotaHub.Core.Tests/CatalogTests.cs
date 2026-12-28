using System.Net;

namespace SotaHub.Core.Tests;

public class CatalogTests
{
    private const string Repos = "https://api.github.com/users/sotadevop/repos?per_page=100&page=1";
    private const string Hash = "85066008b34b5432c59008d1ab59b13b8ee8574142366f20f12fa8d398ab36c0";
    private readonly FakeWeb _web = new();

    private Catalog Catalog => new(new HttpClient(_web), "sotadevop", "sota-hub");
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static string Repo(string name, bool isPrivate = false) =>
        $$"""{"name":"{{name}}","description":"Does a thing.","default_branch":"main","private":{{(isPrivate ? "true" : "false")}}}""";

    private static string Release(string tag, string file, bool prerelease = false, bool draft = false, string? digest = "sha256:" + Hash,
        string title = "") =>
        $$"""
        {"tag_name":"{{tag}}","name":"{{title}}","prerelease":{{(prerelease ? "true" : "false")}},"draft":{{(draft ? "true" : "false")}},"assets":[
          {"name":"SHA256SUMS.txt","size":84,"digest":"sha256:{{Hash}}","url":"https://example.test/api/sums","browser_download_url":"https://example.test/sums"},
          {"name":"{{file}}","size":10,"digest":{{(digest is null ? "null" : $"\"{digest}\"")}},"url":"https://example.test/api/{{tag}}","browser_download_url":"https://example.test/{{tag}}"}]}
        """;

    private void Releases(string repo, params string[] releases) =>
        _web.Json($"https://api.github.com/repos/sotadevop/{repo}/releases?per_page=100&page=1", $"[{string.Join(",", releases)}]");

    [Fact]
    public async Task Shows_every_repository_with_a_version_for_this_system()
    {
        _web.Json(Repos, $"[{Repo("group-launcher")},{Repo("ssh-edit")},{Repo("not-released")},{Repo("sota-hub")}]");
        Releases("group-launcher", Release("v1.0.2", "GroupLauncher.exe"), Release("v1.0.1", "GroupLauncher.exe"));
        Releases("ssh-edit", Release("v1.0.0", "SSHEdit.dmg"));
        Releases("not-released");
        Releases("sota-hub", Release("v0.2.0", "SotaHub.exe"));

        var app = Assert.Single(await Catalog.LoadAsync(null, Cancel));
        Assert.Equal("GroupLauncher", app.Name);
        Assert.Equal(["1.0.2", "1.0.1"], app.Releases.Select(r => r.Version.Text));
        Assert.Equal(Hash, app.Releases[0].Sha256);
        Assert.False(app.HasBeta);
        Assert.False(app.IsMod);
        Assert.All(_web.Asked, a => Assert.Null(a.Token));
    }

    [Fact]
    public async Task Finds_private_apps_with_a_sign_in()
    {
        _web.Json(Repos, $"[{Repo("group-launcher")}]");
        _web.Json("https://api.github.com/user/installations?per_page=100",
            """{"total_count":2,"installations":[{"id":7,"account":{"login":"sotadevop"}},{"id":8,"account":{"login":"someone-else"}}]}""");
        _web.Json("https://api.github.com/user/installations/7/repositories?per_page=100&page=1",
            $$"""{"total_count":3,"repositories":[{{Repo("group-launcher")}},{{Repo("secret-app", isPrivate: true)}},{{Repo("sota-hub-old", isPrivate: true)}}]}""");
        Releases("group-launcher", Release("v1.0.2", "GroupLauncher.exe"));
        Releases("secret-app", Release("v0.3.0", "SecretApp.exe"));
        // An older repository of SotaHub itself, which updates itself and so isn't in the list.
        Releases("sota-hub-old", Release("v0.5.0", "SotaHub.exe"));
        _web.File("https://api.github.com/repos/sotadevop/secret-app/contents/.github/cover.svg", [1, 2]);
        _web.File("https://raw.githubusercontent.com/sotadevop/group-launcher/main/.github/cover.svg", [3, 4]);

        var apps = await Catalog.LoadAsync("token", Cancel);
        Assert.Equal(["GroupLauncher", "SecretApp"], apps.Select(a => a.Name));
        Assert.All(_web.Asked, a => Assert.Equal("token", a.Token));

        // Private files only come through the API, public ones don't need the token.
        Assert.Equal([false, true], apps.Select(a => a.IsPrivate));
        Assert.Equal("https://example.test/v1.0.2", apps[0].Releases[0].Download.ToString());
        Assert.Equal("https://example.test/api/v0.3.0", apps[1].Releases[0].Download.ToString());

        Assert.Equal([1, 2], await Catalog.LoadIconAsync(apps[1], "token", Cancel));
        Assert.Equal("token", _web.Asked[^1].Token);
        Assert.Equal([3, 4], await Catalog.LoadIconAsync(apps[0], "token", Cancel));
        Assert.Null(_web.Asked[^1].Token);
        _web.Pages.Clear();
        Assert.Null(await Catalog.LoadIconAsync(apps[1], "token", Cancel));
    }

    [Fact]
    public async Task Shows_public_apps_when_the_token_cannot_list_private_ones()
    {
        _web.Json(Repos, $"[{Repo("group-launcher")}]");
        Releases("group-launcher", Release("v1.0.2", "GroupLauncher.exe"));
        _web.Pages["https://api.github.com/user/installations?per_page=100"] = () => new HttpResponseMessage(HttpStatusCode.Forbidden);
        Assert.Equal("GroupLauncher", Assert.Single(await Catalog.LoadAsync("token", Cancel)).Name);
    }

    [Fact]
    public async Task Finds_versions_on_every_page()
    {
        _web.Json(Repos, $"[{Repo("demo")}]");
        Releases("demo", [.. Enumerable.Range(1, 100).Select(i => Release($"v1.{i}.0", "Demo.exe"))]);
        _web.Json("https://api.github.com/repos/sotadevop/demo/releases?per_page=100&page=2", $"[{Release("v1.0.0", "Demo.exe")}]");
        var app = Assert.Single(await Catalog.LoadAsync(null, Cancel));
        Assert.Equal(101, app.Releases.Count);
        Assert.Equal("1.0.0", app.Releases[^1].Version.Text);
    }

    [Fact]
    public async Task Takes_the_file_named_after_the_repository()
    {
        _web.Json(Repos, $"[{Repo("group-launcher")}]");
        Releases("group-launcher", $$"""
            {"tag_name":"v1.0.0","prerelease":false,"draft":false,"assets":[
              {"name":"Helper.exe","size":1,"digest":"sha256:{{Hash}}","url":"https://example.test/1","browser_download_url":"https://example.test/1"},
              {"name":"GroupLauncher.exe","size":1,"digest":"sha256:{{Hash}}","url":"https://example.test/2","browser_download_url":"https://example.test/2"}]}
            """);
        Assert.Equal("GroupLauncher", Assert.Single(await Catalog.LoadAsync(null, Cancel)).Name);
    }

    // The names and titles are those of the real releases.
    [Theory]
    [InlineData("story-quest", "v1.4.0", "StoryQuest 1.4.0", "storyquest-1.4.0+mc26.3.jar", "StoryQuest", "storyquest", "26.3")]
    [InlineData("castle-quest", "v0.1.0-dev", "CastleQuest 0.1.0-dev", "castlequest-0.1.0-dev+mc26.3.jar", "CastleQuest", "castlequest", "26.3")]
    [InlineData("wallrun-unofficial", "v3.4.3.3+port.1", "WallRun Unofficial 3.4.3.3+port.1", "wallrun-26.3-3.4.3.3+port.1-fabric.jar", "WallRun Unofficial", "wallrun", "26.3")]
    [InlineData("small-tweaks", "v2.0.0", "Christmas edition", "small-tweaks-2.0.0.jar", "SmallTweaks", "small-tweaks", null)]
    public async Task A_jar_is_a_Minecraft_mod(string repo, string tag, string title, string file, string name, string id, string? minecraft)
    {
        _web.Json(Repos, $"[{Repo(repo)}]");
        Releases(repo, Release(tag, file, title: title));
        var mod = Assert.Single(await Catalog.LoadAsync(null, Cancel));
        Assert.True(mod.IsMod);
        Assert.Equal((name, id, minecraft), (mod.Name, mod.ModId, mod.Releases[0].Minecraft));

        var icon = $"https://raw.githubusercontent.com/sotadevop/{repo}/main/src/main/resources/assets/{id}/icon.png";
        _web.File(icon, [5]);
        Assert.Equal([5], await Catalog.LoadIconAsync(mod, null, Cancel));
    }

    [Theory]
    [InlineData("storyquest-1.4.0-sources.jar")]
    [InlineData("storyquest-1.4.0-neoforge.jar")]
    [InlineData("tool.jar")]
    public async Task Other_jars_are_no_mods(string file)
    {
        _web.Json(Repos, $"[{Repo("story-quest")}]");
        Releases("story-quest", Release("v1.4.0", file));
        Assert.Empty(await Catalog.LoadAsync(null, Cancel));
    }

    [Fact]
    public async Task Says_when_the_sign_in_no_longer_works()
    {
        _web.Pages[Repos] = () => new HttpResponseMessage(HttpStatusCode.Unauthorized);
        await Assert.ThrowsAsync<SignInException>(() => Catalog.LoadAsync("token", Cancel));
    }

    [Fact]
    public async Task Beta_gets_the_newest_version_and_stable_only_finished_ones()
    {
        _web.Json(Repos, $"[{Repo("demo")}]");
        Releases("demo", Release("v1.0.0", "Demo.exe"), Release("v1.1.0-beta.1", "Demo.exe", prerelease: true));
        var app = Assert.Single(await Catalog.LoadAsync(null, Cancel));
        Assert.True(app.HasBeta);
        Assert.Equal("1.0.0", app.Newest(Channel.Stable)!.Version.Text);
        Assert.Equal("1.1.0-beta.1", app.Newest(Channel.Beta)!.Version.Text);

        Releases("demo", Release("v1.1.0-beta.1", "Demo.exe", prerelease: true), Release("v1.1.0", "Demo.exe"));
        app = Assert.Single(await Catalog.LoadAsync(null, Cancel));
        Assert.False(app.HasBeta);
        Assert.Equal("1.1.0", app.Newest(Channel.Beta)!.Version.Text);
    }

    [Theory]
    [InlineData("..\\\\evil.exe", "sha256:" + Hash)]
    [InlineData("Demo.zip", "sha256:" + Hash)]
    [InlineData("Demo.exe", null)]
    [InlineData("Demo.exe", "md5:123")]
    public async Task Skips_files_that_cannot_be_trusted(string file, string? digest)
    {
        _web.Json(Repos, $"[{Repo("demo")}]");
        Releases("demo", Release("v1.0.0", file, digest: digest));
        Assert.Empty(await Catalog.LoadAsync(null, Cancel));
    }

    [Fact]
    public async Task Skips_drafts_and_odd_tags()
    {
        _web.Json(Repos, $"[{Repo("demo")}]");
        Releases("demo", Release("v2.0.0", "Demo.exe", draft: true), Release("nightly", "Demo.exe"));
        Assert.Empty(await Catalog.LoadAsync(null, Cancel));
    }

    [Fact]
    public async Task Says_when_the_hourly_limit_is_reached()
    {
        _web.Pages[Repos] = () => new HttpResponseMessage(HttpStatusCode.Forbidden);
        var error = await Assert.ThrowsAsync<HubException>(() => Catalog.LoadAsync(null, Cancel));
        Assert.Contains("limited number", error.Message);
    }
}
