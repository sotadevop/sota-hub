namespace SotaHub.Core.Tests;

public class GitHubLoginTests
{
    private const string TokenUrl = "https://github.com/login/oauth/access_token";
    private const string Token = """{"access_token":"first","expires_in":28800,"refresh_token":"again","refresh_token_expires_in":15897600}""";
    private readonly FakeWeb _web = new();
    private readonly FakeStore _store = new();
    private readonly GitHubLogin _login;
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public GitHubLoginTests() => _login = new GitHubLogin(new HttpClient(_web), _store, "client");

    private void Answer(string json) => _web.Json(TokenUrl, json);

    private static Dictionary<string, string> Fields(string query) =>
        query.TrimStart('?').Split('&').Select(f => f.Split('=', 2)).ToDictionary(f => f[0], f => Uri.UnescapeDataString(f[1]));

    /// <summary>Does what the browser does after the person has clicked on GitHub's page.</summary>
    private static Func<Uri, Task> Browser(Func<string, string> answer, List<string>? pages = null) => page =>
    {
        _ = Task.Run(async () =>
        {
            var asked = Fields(page.Query);
            using var http = new HttpClient();
            using var response = await http.GetAsync($"{asked["redirect_uri"]}?{answer(asked["state"])}", Cancel);
            pages?.Add($"{(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Cancel)}");
        }, Cancel);
        return Task.CompletedTask;
    };

    private void SavedLogin(int validForMinutes, string? refresh = "again") => _store.Secret =
        System.Text.Json.JsonSerializer.Serialize(new { Access = "saved", Refresh = refresh, Key = "key", Expires = DateTimeOffset.UtcNow.AddMinutes(validForMinutes) });

    [Fact]
    public async Task Signs_in_through_the_browser_and_remembers_it()
    {
        Answer(Token);
        Assert.False(_login.IsSignedIn);
        Assert.Null(await _login.GetTokenAsync(Cancel));

        Uri? page = null;
        var browser = Browser(state => $"code=abc&state={state}");
        await _login.SignInAsync(uri => { page = uri; return browser(uri); }, "key", Cancel);

        Assert.True(_login.IsSignedIn);
        Assert.Equal("first", await _login.GetTokenAsync(Cancel));

        // GitHub compares the two: the challenge has to be the hash of the verifier.
        var asked = Fields(page!.Query);
        var sent = Fields(Assert.Single(_web.Asked).Sent);
        Assert.Equal("github.com", page.Host);
        Assert.StartsWith("http://127.0.0.1:", asked["redirect_uri"]);
        Assert.Equal("S256", asked["code_challenge_method"]);
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(sent["code_verifier"]));
        Assert.Equal(System.Buffers.Text.Base64Url.EncodeToString(hash), asked["code_challenge"]);
        Assert.Equal("abc", sent["code"]);
        Assert.Equal("key", sent["client_secret"]);
        Assert.Equal(asked["redirect_uri"], sent["redirect_uri"]);

        _login.SignOut();
        Assert.False(_login.IsSignedIn);
        Assert.Null(_store.Secret);
    }

    [Fact]
    public async Task Ignores_an_answer_that_is_not_for_this_sign_in()
    {
        Answer(Token);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        var pages = new List<string>();
        var signIn = _login.SignInAsync(Browser(_ => "code=evil&state=other", pages), "key", stop.Token);
        while (pages.Count == 0) await Task.Delay(20, Cancel);
        Assert.StartsWith("404", pages[0]);
        Assert.False(signIn.IsCompleted);

        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => signIn);
        Assert.Empty(_web.Asked);
    }

    [Fact]
    public async Task A_silent_connection_does_not_block_the_sign_in()
    {
        Answer(Token);
        using var silent = new System.Net.Sockets.TcpClient();
        var browser = Browser(state => $"code=abc&state={state}");
        await _login.SignInAsync(async page =>
        {
            await silent.ConnectAsync("127.0.0.1", new Uri(Fields(page.Query)["redirect_uri"]).Port, Cancel);
            await browser(page);
        }, "key", Cancel);
        Assert.True(_login.IsSignedIn);
    }

    [Fact]
    public async Task Says_when_the_person_declined()
    {
        var error = await Assert.ThrowsAsync<HubException>(() => _login.SignInAsync(Browser(state => $"error=access_denied&state={state}"), "key", Cancel));
        Assert.Contains("cancelled", error.Message);
        Assert.False(_login.IsSignedIn);
    }

    [Fact]
    public async Task Explains_a_refused_code()
    {
        Answer("""{"error":"redirect_uri_mismatch"}""");
        var error = await Assert.ThrowsAsync<HubException>(() => _login.SignInAsync(Browser(state => $"code=abc&state={state}"), "key", Cancel));
        Assert.Contains("redirect_uri_mismatch", error.Message);
        Assert.False(_login.IsSignedIn);
    }

    [Fact]
    public async Task Renews_an_old_token_once_even_when_asked_twice()
    {
        SavedLogin(validForMinutes: 1);
        Answer(Token);
        Assert.Equal(["first", "first"], await Task.WhenAll(_login.GetTokenAsync(Cancel), _login.GetTokenAsync(Cancel)));
        Assert.Contains("refresh_token=again", Assert.Single(_web.Asked).Sent);
    }

    [Fact]
    public async Task Uses_a_fresh_token_without_asking_GitHub()
    {
        SavedLogin(validForMinutes: 60);
        Assert.Equal("saved", await _login.GetTokenAsync(Cancel));
        Assert.Empty(_web.Asked);
    }

    [Fact]
    public async Task Signs_out_when_the_token_cannot_be_renewed()
    {
        SavedLogin(validForMinutes: 1);
        Answer("""{"error":"bad_refresh_token"}""");
        Assert.Null(await _login.GetTokenAsync(Cancel));
        Assert.False(_login.IsSignedIn);

        // The next sign-in doesn't ask for the key again.
        Assert.True(_login.HasKey);
        Answer(Token);
        await _login.SignInAsync(Browser(state => $"code=abc&state={state}"), cancel: Cancel);
        Assert.Contains("client_secret=key", _web.Asked[^1].Sent);
        Assert.True(_login.IsSignedIn);
    }

    [Fact]
    public async Task Forgets_a_key_that_GitHub_does_not_accept()
    {
        Answer("""{"error":"incorrect_client_credentials"}""");
        var error = await Assert.ThrowsAsync<HubException>(() => _login.SignInAsync(Browser(state => $"code=abc&state={state}"), "wrong", Cancel));
        Assert.Contains("key", error.Message);
        Assert.Null(_store.Secret);

        // The key was replaced on GitHub. The public apps have to keep working, so this is no error.
        SavedLogin(validForMinutes: 1);
        Assert.Null(await _login.GetTokenAsync(Cancel));
        Assert.Null(_store.Secret);
    }

    [Fact]
    public async Task Asks_for_the_key_when_the_sign_in_is_from_a_version_that_had_it_built_in()
    {
        _store.Secret = """{"Access":"saved","Refresh":"again","Expires":"2020-01-01T00:00:00Z"}""";
        Assert.True(_login.IsSignedIn);
        Assert.False(_login.HasKey);
        Assert.Null(await _login.GetTokenAsync(Cancel));
        Assert.False(_login.IsSignedIn);
        Assert.Empty(_web.Asked);
        await Assert.ThrowsAsync<HubException>(() => _login.SignInAsync(_ => Task.CompletedTask, cancel: Cancel));
    }

    [Theory]
    [InlineData(System.Net.HttpStatusCode.BadGateway, "")]
    [InlineData(System.Net.HttpStatusCode.OK, """{"error":"something_else"}""")]
    public async Task Stays_signed_in_when_the_problem_is_not_the_sign_in(System.Net.HttpStatusCode status, string answer)
    {
        SavedLogin(validForMinutes: 1);
        _web.Pages[TokenUrl] = () => new HttpResponseMessage(status) { Content = new StringContent(answer) };
        await Assert.ThrowsAsync<HubException>(() => _login.GetTokenAsync(Cancel));
        Assert.True(_login.IsSignedIn);
    }

    [Fact]
    public void Ignores_a_saved_sign_in_it_cannot_read()
    {
        _store.Secret = "not json";
        Assert.False(_login.IsSignedIn);
    }
}
