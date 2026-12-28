using System.Buffers.Text;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SotaHub.Core;

/// <summary>Keeps one secret text safe. The Windows app uses the Credential Manager, the tests use memory.</summary>
public interface ISecretStore
{
    string? Read();

    void Save(string secret);

    void Delete();
}

/// <summary>
/// Signs in to GitHub in the person's own browser, so SotaHub never sees the password. GitHub sends the browser
/// back to this computer with a code, and SotaHub exchanges that code for a token. The verifier (PKCE) proves
/// that the same SotaHub that started the sign-in also finishes it, so a stolen code is worthless.
/// <para>
/// Only sota needs this, for private apps. GitHub also asks for the client secret of the GitHub App, called the key here.
/// It isn't in SotaHub, because everybody could read it there. sota gives it once, and it is kept with the sign-in.
/// </para>
/// </summary>
public sealed class GitHubLogin(HttpClient http, ISecretStore store, string clientId)
{
    private const string TokenUrl = "https://github.com/login/oauth/access_token";
    private const string WrongKey = "incorrect_client_credentials";
    private readonly SemaphoreSlim _oneAtATime = new(1);

    public bool IsSignedIn => Load()?.Access is not null;

    /// <summary>Whether signing in works without giving the key again.</summary>
    public bool HasKey => Load()?.Key is not null;

    /// <summary>Waits until the person has approved in the browser, and then remembers the sign-in.</summary>
    /// <param name="openBrowser">Opens GitHub's page in the browser.</param>
    /// <param name="newKey">Not needed when there is one already.</param>
    public async Task SignInAsync(Func<Uri, Task> openBrowser, string? newKey = null, CancellationToken cancel = default)
    {
        var key = newKey ?? Load()?.Key ?? throw new HubException("Signing in needs the key of the GitHub App.");
        using var limited = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limited.CancelAfter(TimeSpan.FromMinutes(10));
        using var callback = new LoginCallback();
        var state = RandomText();
        var verifier = RandomText();
        var challenge = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

        string? code;
        try
        {
            await openBrowser(new Uri(
                $"https://github.com/login/oauth/authorize?client_id={Uri.EscapeDataString(clientId)}" +
                $"&redirect_uri={Uri.EscapeDataString(callback.Address)}&state={state}&code_challenge={challenge}&code_challenge_method=S256"));
            code = await callback.WaitAsync(state, limited.Token);
        }
        catch (OperationCanceledException e) when (!cancel.IsCancellationRequested)
        {
            throw new HubException("The sign-in took too long. Try again.", e);
        }

        if (code is null) throw new HubException("The sign-in was cancelled on GitHub.");

        var answer = await PostAsync(new()
        {
            ["client_id"] = clientId,
            ["client_secret"] = key,
            ["code"] = code,
            ["code_verifier"] = verifier,
            ["redirect_uri"] = callback.Address,
        }, cancel);
        if (answer.Error == WrongKey)
        {
            store.Delete();
            throw new HubException("GitHub doesn't accept this key. Check that it is the newest client secret of the GitHub App.");
        }

        if (answer.AccessToken is null) throw new HubException($"GitHub refused the sign-in ({answer.Error ?? "no reason given"}).");
        Save(answer, key);
    }

    /// <summary>A token that works right now, or null when the person has to sign in (again).</summary>
    public async Task<string?> GetTokenAsync(CancellationToken cancel = default)
    {
        // A refresh token works only once, so two refreshes at the same time would end the sign-in.
        await _oneAtATime.WaitAsync(cancel);
        try
        {
            var saved = Load();
            // Five minutes to spare, so it doesn't run out in the middle of a request.
            if (saved?.Access is null || saved.Expires is null || saved.Expires > DateTimeOffset.UtcNow.AddMinutes(5)) return saved?.Access;
            // SotaHub 0.5 and older had the key built in and didn't save it.
            if (saved.Refresh is null || saved.Key is null)
            {
                EndSignIn();
                return null;
            }

            var answer = await PostAsync(new()
            {
                ["client_id"] = clientId,
                ["client_secret"] = saved.Key,
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = saved.Refresh,
            }, cancel);
            if (answer.AccessToken is not null) return Save(answer, saved.Key).Access;

            // The key was replaced on GitHub, so it is worthless here.
            if (answer.Error == WrongKey)
            {
                store.Delete();
                return null;
            }

            // Only this means that the sign-in itself is over: not used for half a year, or withdrawn on GitHub.
            if (answer.Error != "bad_refresh_token") throw new HubException($"GitHub didn't renew the sign-in ({answer.Error ?? "no reason given"}).");
            EndSignIn();
            return null;
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    /// <summary>Forgets everything, also the key.</summary>
    public void SignOut() => store.Delete();

    /// <summary>GitHub no longer accepts the sign-in. The key stays, so signing in again is one click.</summary>
    public void EndSignIn()
    {
        if (Load()?.Key is { } key) store.Save(JsonSerializer.Serialize(new SavedLogin(null, null, null, key)));
        else store.Delete();
    }

    // 32 random bytes give the 43 characters that GitHub asks for.
    private static string RandomText() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    private SavedLogin Save(TokenAnswer answer, string key)
    {
        DateTimeOffset? expires = answer.ExpiresIn is { } seconds ? DateTimeOffset.UtcNow.AddSeconds(seconds) : null;
        var login = new SavedLogin(answer.AccessToken!, answer.RefreshToken, expires, key);
        store.Save(JsonSerializer.Serialize(login));
        return login;
    }

    private SavedLogin? Load()
    {
        try
        {
            return store.Read() is { } text && JsonSerializer.Deserialize<SavedLogin>(text) is { } login && (login.Access ?? login.Key) is not null ? login : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<TokenAnswer> PostAsync(Dictionary<string, string> fields, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var request = new HttpRequestMessage(HttpMethod.Post, TokenUrl) { Content = new FormUrlEncodedContent(fields) };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        try
        {
            using var response = await http.SendAsync(request, timeout.Token);
            // Refusals carry their reason in the text, some of them with an error status.
            if ((int)response.StatusCode >= 500) response.EnsureSuccessStatusCode();
            return await response.Content.ReadFromJsonAsync<TokenAnswer>(timeout.Token) ?? throw new HubException("GitHub sent an empty answer. Try again.");
        }
        catch (Exception e) when (e is HttpRequestException or JsonException)
        {
            throw new HubException("GitHub can't be reached. Check your internet connection.", e);
        }
        catch (OperationCanceledException e) when (!cancel.IsCancellationRequested)
        {
            throw new HubException("GitHub took too long to answer. Try again.", e);
        }
    }

    private sealed record SavedLogin(string? Access, string? Refresh, DateTimeOffset? Expires, string? Key = null);

    private sealed record TokenAnswer(
        [property: JsonPropertyName("access_token")] string? AccessToken,
        [property: JsonPropertyName("refresh_token")] string? RefreshToken,
        [property: JsonPropertyName("expires_in")] int? ExpiresIn,
        [property: JsonPropertyName("error")] string? Error);
}
