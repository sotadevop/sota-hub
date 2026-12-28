using System.Net;
using System.Security.Cryptography;
using SotaHub.Core;

namespace SotaHub.Core.Tests;

/// <summary>Answers web requests from memory, so the tests need no internet.</summary>
internal sealed class FakeWeb : HttpMessageHandler
{
    public Dictionary<string, Func<HttpResponseMessage>> Pages { get; } = [];

    public void Json(string url, string json) =>
        Pages[url] = () => new HttpResponseMessage { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") };

    public void File(string url, byte[] bytes) =>
        Pages[url] = () => new HttpResponseMessage { Content = new ByteArrayContent(bytes) };

    /// <summary>Everything that was asked: the address, the token and what was sent along.</summary>
    public List<(string Url, string? Token, string Sent)> Asked { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
    {
        var url = request.RequestUri!.ToString();
        Asked.Add((url, request.Headers.Authorization?.Parameter, request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancel)));
        return Pages.TryGetValue(url, out var page) ? page() : new HttpResponseMessage(HttpStatusCode.NotFound);
    }
}

internal sealed class FakeStore : ISecretStore
{
    public string? Secret { get; set; }
    public string? Read() => Secret;
    public void Save(string secret) => Secret = secret;
    public void Delete() => Secret = null;
}

internal sealed class FakeShell : ISystemShell
{
    public bool CanClose { get; set; } = true;
    public bool Runs { get; set; }
    public List<string> Started { get; } = [];
    public HashSet<string> StartMenu { get; } = [];
    public List<string> RecycleBin { get; } = [];

    public bool IsRunning(string exePath) => Runs;
    public void Start(string exePath) => Started.Add(exePath);

    public Task<bool> CloseAsync(string exePath, CancellationToken cancel) => Task.FromResult(CanClose);

    public void MoveToRecycleBin(string folder)
    {
        RecycleBin.Add(Path.GetFileName(folder));
        Directory.Delete(folder, recursive: true);
    }

    public void AddStartMenuEntry(string name, string exePath, string description) => StartMenu.Add(name);
    public void RemoveStartMenuEntry(string name) => StartMenu.Remove(name);
}

internal static class Make
{
    public static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    public static AppRelease Release(string version, byte[] file, bool prerelease = false) =>
        new(AppVersion.TryParse(version)!, prerelease, "Demo.exe", new Uri($"https://example.test/{version}/Demo.exe"), file.Length, Hash(file));

    public static HubApp App(params AppRelease[] releases) =>
        new("demo", "Demo", "A demo.", [new Uri("https://example.test/cover.svg")], new Uri("https://example.test"), IsPrivate: false, releases);
}
