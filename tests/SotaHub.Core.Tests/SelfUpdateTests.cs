using System.Security.Cryptography;
using System.Text;

namespace SotaHub.Core.Tests;

public sealed class SelfUpdateTests : IDisposable
{
    private const string Releases = "https://api.github.com/repos/sotadevop/sota-hub/releases?per_page=100&page=1";
    private const string File2 = "https://example.test/v0.2.0/SotaHub.exe";
    private static readonly byte[] OldFile = [1, 2, 3];
    private static readonly byte[] NewFile = [.. Enumerable.Range(0, 200_000).Select(i => (byte)i)];
    private readonly string _folder = Directory.CreateTempSubdirectory("sotahub").FullName;
    private readonly string _exe;
    private readonly FakeWeb _web = new();
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public SelfUpdateTests()
    {
        _exe = Path.Combine(_folder, "SotaHub.exe");
        File.WriteAllBytes(_exe, OldFile);
        _web.Json(Releases, $"[{Release("v0.3.0-beta.1", 3, true)},{Release("v0.2.0", 2)},{Release("v0.1.0", 1)}]");
        _web.File(File2, NewFile);
        Sign($"# SotaHub 0.2.0\n{Make.Hash(NewFile)}  SotaHub.exe\n");
    }

    public void Dispose()
    {
        _key.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private void Sign(string list)
    {
        var bytes = Encoding.UTF8.GetBytes(list);
        _web.File("https://example.test/v0.2.0/SHA256SUMS.txt", bytes);
        _web.File("https://example.test/v0.2.0/SHA256SUMS.txt.sig",
            _key.SignData(bytes, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));
    }

    private static string Release(string tag, int id, bool prerelease = false) =>
        $$"""
        {"tag_name":"{{tag}}","prerelease":{{(prerelease ? "true" : "false")}},"draft":false,"assets":[
          {"name":"SotaHub.exe","size":{{NewFile.Length}},"digest":"sha256:{{Make.Hash(NewFile)}}",
           "url":"https://api.github.com/repos/sotadevop/sota-hub/releases/assets/{{id}}","browser_download_url":"https://example.test/{{tag}}/SotaHub.exe"}]}
        """;

    private SelfUpdate Update(string running = "0.1.0")
    {
        var http = new HttpClient(_web);
        var signature = new ReleaseSignature(Convert.ToBase64String(_key.ExportSubjectPublicKeyInfo()));
        return new SelfUpdate(http, new Catalog(http, "sotadevop", "sota-hub"), signature, _exe, AppVersion.TryParse(running)!);
    }

    [Fact]
    public async Task Replaces_itself_with_the_newest_finished_version()
    {
        var update = Update();
        var release = await update.FindAsync(Cancel);
        Assert.Equal("0.2.0", release!.Version.Text);

        await update.DownloadAsync(release, null, Cancel);
        Assert.Equal(OldFile, File.ReadAllBytes(_exe));

        var started = "";
        update.SwapAndStart(exe => started = exe);
        Assert.Equal(_exe, started);
        Assert.Equal(NewFile, File.ReadAllBytes(_exe));
        // New versions are for everybody, so no sign-in is used.
        Assert.All(_web.Asked, a => Assert.Null(a.Token));

        await Update("0.2.0").CleanUpAsync(_folder, Cancel);
        Assert.Equal([_exe], Directory.GetFileSystemEntries(_folder));
    }

    [Theory]
    [InlineData("0.2.0")]
    [InlineData("0.4.0")]
    public async Task Never_offers_the_same_or_an_older_version(string running) => Assert.Null(await Update(running).FindAsync(Cancel));

    [Fact]
    public async Task Refuses_a_version_that_sota_did_not_sign()
    {
        // GitHub's own checksum fits, but the signed one is for another file.
        Sign($"# SotaHub 0.2.0\n{Make.Hash(OldFile)}  SotaHub.exe\n");
        var update = Update();
        var release = await update.FindAsync(Cancel);
        await Assert.ThrowsAsync<HubException>(() => update.DownloadAsync(release!, null, Cancel));

        Sign($"# SotaHub 0.1.0\n{Make.Hash(NewFile)}  SotaHub.exe\n");
        await Assert.ThrowsAsync<HubException>(() => update.FindAsync(Cancel));

        _web.Pages.Remove("https://example.test/v0.2.0/SHA256SUMS.txt.sig");
        var error = await Assert.ThrowsAsync<HubException>(() => update.FindAsync(Cancel));
        Assert.Contains("isn't signed by sota", error.Message);
        Assert.Equal([_exe], Directory.GetFileSystemEntries(_folder));
    }

    [Fact]
    public async Task Refuses_a_changed_file()
    {
        var changed = NewFile.ToArray();
        changed[^1]++;
        _web.File(File2, changed);
        var update = Update();
        var release = await update.FindAsync(Cancel);
        await Assert.ThrowsAsync<HubException>(() => update.DownloadAsync(release!, null, Cancel));
        Assert.Equal([_exe], Directory.GetFileSystemEntries(_folder));
    }

    [Fact]
    public async Task Puts_the_old_version_back_when_the_new_one_does_not_start()
    {
        var update = Update();
        await update.DownloadAsync((await update.FindAsync(Cancel))!, null, Cancel);
        var error = Assert.Throws<HubException>(() => update.SwapAndStart(_ => throw new InvalidOperationException("Blocked.")));
        Assert.Contains("you still have 0.1.0", error.Message);
        Assert.Equal(OldFile, File.ReadAllBytes(_exe));
        Assert.Equal([_exe], Directory.GetFileSystemEntries(_folder));
    }

    [Fact]
    public async Task Removes_only_what_older_versions_unpacked()
    {
        var versions = Path.Combine(_folder, ".net", "SotaHub");
        var own = Directory.CreateDirectory(Path.Combine(versions, "new")).FullName;
        var old = Directory.CreateDirectory(Path.Combine(versions, "old")).FullName;
        var stranger = Directory.CreateDirectory(Path.Combine(_folder, ".net", "Other", "x")).FullName;

        // Without a replaced file there was no update, so nothing is touched.
        await Update().CleanUpAsync(own, Cancel);
        Assert.True(Directory.Exists(old));

        File.WriteAllBytes(_exe + ".old", OldFile);
        await Update().CleanUpAsync(own + Path.DirectorySeparatorChar, Cancel);
        Assert.False(Directory.Exists(old));
        Assert.True(Directory.Exists(own));
        Assert.True(Directory.Exists(stranger));
    }
}
