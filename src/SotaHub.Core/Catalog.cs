using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace SotaHub.Core;

/// <summary>A problem that can be shown to the person as it is.</summary>
public class HubException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>GitHub no longer accepts the sign-in.</summary>
public sealed class SignInException(Exception inner) : HubException("Sign in to GitHub again.", inner);

/// <summary>
/// Finds the apps on GitHub. Every repository counts. It shows up when a release has an .exe, which is named
/// after the app, for example GroupLauncher.exe, or a .jar, which is a Minecraft mod, for example
/// storyquest-1.4.0+mc26.3.jar. SotaHub for Mac looks for a .dmg in the same way.
/// </summary>
/// <param name="ownRepo">The repository of SotaHub itself. SotaHub updates itself, so it is not in the list.</param>
public sealed partial class Catalog(HttpClient http, string owner, string ownRepo)
{
    private const int PageSize = 100; // the most GitHub allows

    public static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SotaHub");
        return http;
    }

    /// <param name="token">Without it, only the public apps are found.</param>
    public Task<IReadOnlyList<HubApp>> LoadAsync(string? token, CancellationToken cancel = default) => AskAsync<IReadOnlyList<HubApp>>(async limited =>
    {
        var repos = await GetPagesAsync<Repo>($"users/{owner}/repos", token, limited);
        if (token is not null) repos.AddRange(await LoadPermittedReposAsync(token, limited));
        var different = repos.DistinctBy(r => r.Name).Where(r => r.Name != ownRepo);
        var apps = await Task.WhenAll(different.Select(r => LoadAppAsync(r, token, limited)));
        // An older repository can hold SotaHub too.
        var own = ownRepo.Replace("-", "");
        return [.. apps.OfType<HubApp>().Where(a => !a.Name.Equals(own, StringComparison.OrdinalIgnoreCase)).OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)];
    }, cancel);

    /// <summary>The app's picture, an SVG or PNG. Null when it has none or can't be reached, because an app works without it too.</summary>
    public async Task<byte[]?> LoadIconAsync(HubApp app, string? token, CancellationToken cancel = default)
    {
        foreach (var address in app.Icons)
        {
            if (await LoadIconAsync(address, app.IsPrivate ? token : null, cancel) is { } picture) return picture;
        }

        return null;
    }

    /// <param name="token">Only given for a private repository, whose files come through GitHub's API.</param>
    private async Task<byte[]?> LoadIconAsync(Uri address, string? token, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        if (token is not null)
        {
            // Without this, GitHub's API answers with a description of the file instead of the file.
            request.Headers.Accept.ParseAdd("application/vnd.github.raw+json");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        try
        {
            using var response = await http.SendAsync(request, timeout.Token);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync(timeout.Token) : null;
        }
        catch (Exception e) when (e is HttpRequestException || (e is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            return null;
        }
    }

    /// <summary>The versions of SotaHub itself, newest first. They are public, so nobody has to sign in for updates.</summary>
    public Task<IReadOnlyList<AppRelease>> LoadOwnReleasesAsync(CancellationToken cancel = default) => AskAsync(async limited =>
        ToAppReleases(await LoadReleasesAsync(ownRepo, token: null, limited), ownRepo, isPrivate: false, ProgramFile()), cancel);

    /// <summary>A small file that belongs to the same release, or null when it isn't there.</summary>
    public Task<byte[]?> LoadNextToAsync(AppRelease release, string fileName, CancellationToken cancel = default) => AskAsync(async limited =>
    {
        // Not GetByteArrayAsync, because a missing file is an answer and not a problem with the connection.
        using var response = await http.GetAsync(new Uri(release.Download, fileName), limited);
        if (response.StatusCode is HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(limited);
    }, cancel);

    /// <summary>Asks GitHub with a time limit, and turns failures into something a person can read.</summary>
    private static async Task<T> AskAsync<T>(Func<CancellationToken, Task<T>> ask, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            return await ask(timeout.Token);
        }
        catch (HttpRequestException e) when (e.StatusCode is HttpStatusCode.Unauthorized)
        {
            throw new SignInException(e);
        }
        catch (HttpRequestException e) when (e.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
        {
            throw new HubException("GitHub allows only a limited number of checks per hour. Try again later.", e);
        }
        catch (HttpRequestException e)
        {
            throw new HubException("GitHub can't be reached. Check your internet connection.", e);
        }
        catch (OperationCanceledException e) when (!cancel.IsCancellationRequested)
        {
            throw new HubException("GitHub took too long to answer. Try again.", e);
        }
    }

    /// <summary>The repositories that the person allowed the SotaHub app on GitHub to read, private ones included.</summary>
    private async Task<List<Repo>> LoadPermittedReposAsync(string token, CancellationToken cancel)
    {
        var repos = new List<Repo>();
        foreach (var installation in (await GetAsync<Installations>($"user/installations?per_page={PageSize}", token, cancel)).Items)
        {
            if (!installation.Account.Login.Equals(owner, StringComparison.OrdinalIgnoreCase)) continue;
            List<Repo> found;
            var page = 1;
            do
            {
                found = (await GetAsync<PermittedRepos>(
                    $"user/installations/{installation.Id}/repositories?per_page={PageSize}&page={page++}", token, cancel)).Items;
                repos.AddRange(found);
            }
            while (found.Count == PageSize);
        }

        return repos;
    }

    private async Task<HubApp?> LoadAppAsync(Repo repo, string? token, CancellationToken cancel)
    {
        var releases = await LoadReleasesAsync(repo.Name, token, cancel);
        var programs = ToAppReleases(releases, repo.Name, repo.Private, ProgramFile());
        var mods = programs.Count == 0 ? ToAppReleases(releases, repo.Name, repo.Private, ModFile()) : [];
        if (programs.Count + mods.Count == 0) return null;

        var modId = mods.Count == 0 ? null : ModFile().Match(mods[0].FileName).Groups["id"].Value;
        List<string> pictures = [".github/cover.svg"];
        // Where Fabric's own template for new mods puts it.
        if (modId is not null) pictures.Add($"src/main/resources/assets/{modId}/icon.png");
        return new HubApp(
            repo.Name,
            modId is null ? Path.GetFileNameWithoutExtension(programs[0].FileName) : ModName(repo.Name, mods[0], releases),
            repo.Description ?? "",
            [.. pictures.Select(p => new Uri(repo.Private
                ? $"https://api.github.com/repos/{owner}/{repo.Name}/contents/{p}"
                : $"https://raw.githubusercontent.com/{owner}/{repo.Name}/{repo.DefaultBranch}/{p}"))],
            new Uri($"https://github.com/{owner}/{repo.Name}"),
            repo.Private,
            modId is null ? programs : mods,
            modId);
    }

    /// <summary>
    /// The title of a release up to the version: "WallRun Unofficial" from "WallRun Unofficial 3.4.3.3+port.1". The file name of a mod
    /// is all in lowercase. Without such a title it is the name of the repository, StoryQuest for story-quest.
    /// </summary>
    private static string ModName(string repo, AppRelease newest, List<Release> releases)
    {
        var title = releases.Find(r => AppVersion.TryParse(r.TagName)?.Text == newest.Version.Text)?.Name ?? "";
        var end = title.IndexOf(newest.Version.Text, StringComparison.Ordinal);
        var name = end < 0 ? "" : title[..end].TrimEnd('v').Trim();
        return name.Length > 0
            ? name
            : string.Concat(repo.Split('-', StringSplitOptions.RemoveEmptyEntries).Select(part => char.ToUpperInvariant(part[0]) + part[1..]));
    }

    private Task<List<Release>> LoadReleasesAsync(string repo, string? token, CancellationToken cancel) =>
        GetPagesAsync<Release>($"repos/{owner}/{repo}/releases", token, cancel);

    private static IReadOnlyList<AppRelease> ToAppReleases(List<Release> releases, string repo, bool isPrivate, Regex fileName) =>
        [.. releases.Where(r => !r.Draft).Select(r => ToAppRelease(r, repo, isPrivate, fileName)).OfType<AppRelease>()
            .OrderByDescending(r => r.Version)];

    private static AppRelease? ToAppRelease(Release release, string repo, bool isPrivate, Regex fileName)
    {
        // Without a checksum from GitHub the download can't be checked, so such a file is not offered.
        var usable = release.Assets.Where(a =>
            fileName.IsMatch(a.Name) && a.Digest is not null && Sha256Digest().IsMatch(a.Digest)).ToList();
        // If there are several, the one named after the repository is the app: GroupLauncher.exe for group-launcher.
        // A mod can have one file per mod loader, and SotaHub is for Fabric.
        var asset = usable.Find(a => Path.GetFileNameWithoutExtension(a.Name).Equals(repo.Replace("-", ""), StringComparison.OrdinalIgnoreCase))
            ?? usable.Find(a => a.Name.Contains("fabric", StringComparison.OrdinalIgnoreCase))
            ?? usable.FirstOrDefault();
        var version = AppVersion.TryParse(release.TagName);
        return asset is null || version is null
            ? null
            : new AppRelease(
                version, release.Prerelease, asset.Name,
                // The normal link only works in a browser when the repository is private.
                isPrivate ? asset.ApiUrl : asset.Url,
                asset.Size, asset.Digest!["sha256:".Length..].ToLowerInvariant(),
                asset.Name.EndsWith(".jar", StringComparison.Ordinal) ? MinecraftOf(asset.Name, version) : null);
    }

    /// <summary>"26.3" for storyquest-1.4.0+mc26.3.jar and for wallrun-26.3-3.4.3.3+port.1-fabric.jar.</summary>
    private static string? MinecraftOf(string fileName, AppVersion version) =>
        MinecraftVersion().Match(fileName.Replace(version.Text, "")) is { Success: true } match ? match.Value : null;

    private async Task<List<T>> GetPagesAsync<T>(string path, string? token, CancellationToken cancel)
    {
        var all = new List<T>();
        List<T> found;
        var page = 1;
        do
        {
            found = await GetAsync<List<T>>($"{path}?per_page={PageSize}&page={page++}", token, cancel);
            all.AddRange(found);
        }
        while (found.Count == PageSize);
        return all;
    }

    private async Task<T> GetAsync<T>(string path, string? token, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/{path}");
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(request, cancel);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(cancel) ?? throw new HubException("GitHub sent an empty answer. Try again.");
    }

    // The name becomes a folder on the computer, so only plain names are accepted.
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_-]*\.exe$")]
    private static partial Regex ProgramFile();

    // Also plain names only. Files with the source code are for programmers and don't run.
    [GeneratedRegex(@"^(?<id>[a-z][a-z0-9_-]*?)-(?!.*(sources|javadoc|neoforge)\.jar$)\d[A-Za-z0-9.+_-]*\.jar$")]
    private static partial Regex ModFile();

    [GeneratedRegex(@"\d+(\.\d+)+")]
    private static partial Regex MinecraftVersion();

    [GeneratedRegex("^sha256:[0-9a-fA-F]{64}$")]
    private static partial Regex Sha256Digest();

    private sealed record Repo(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("description")] string? Description,
        [property: JsonPropertyName("default_branch")] string DefaultBranch,
        [property: JsonPropertyName("private")] bool Private);

    private sealed record Installations([property: JsonPropertyName("installations")] List<Installation> Items);

    private sealed record Installation(
        [property: JsonPropertyName("id")] long Id,
        [property: JsonPropertyName("account")] Account Account);

    private sealed record Account([property: JsonPropertyName("login")] string Login);

    private sealed record PermittedRepos([property: JsonPropertyName("repositories")] List<Repo> Items);

    private sealed record Release(
        [property: JsonPropertyName("tag_name")] string TagName,
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("prerelease")] bool Prerelease,
        [property: JsonPropertyName("draft")] bool Draft,
        [property: JsonPropertyName("assets")] Asset[] Assets);

    private sealed record Asset(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("size")] long Size,
        [property: JsonPropertyName("digest")] string? Digest,
        [property: JsonPropertyName("browser_download_url")] Uri Url,
        [property: JsonPropertyName("url")] Uri ApiUrl);
}
