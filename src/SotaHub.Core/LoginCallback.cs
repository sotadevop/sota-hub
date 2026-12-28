using System.Net;
using System.Net.Sockets;
using System.Text;

namespace SotaHub.Core;

/// <summary>
/// Receives the browser when GitHub sends it back after a sign-in. It listens only on 127.0.0.1, so nobody
/// outside this computer can reach it, and only while a sign-in is going on.
/// </summary>
internal sealed class LoginCallback : IDisposable
{
    private const string Path = "/callback";
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);

    public LoginCallback()
    {
        _listener.Start();
        // Windows picks a free port. GitHub accepts any port for an address on this computer.
        Address = $"http://127.0.0.1:{((IPEndPoint)_listener.LocalEndpoint).Port}{Path}";
    }

    public string Address { get; }

    /// <summary>Returns the code from GitHub, or null when the person declined.</summary>
    /// <param name="state">Only an answer that repeats this belongs to our sign-in.</param>
    public async Task<string?> WaitAsync(string state, CancellationToken cancel)
    {
        using var done = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var answer = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var accepting = AcceptAsync();
        try
        {
            return await await Task.WhenAny(answer.Task, accepting);
        }
        finally
        {
            done.Cancel();
        }

        async Task<string?> AcceptAsync()
        {
            while (true)
            {
                // Browsers open spare connections that stay silent, so one connection may not block the next.
                var client = await _listener.AcceptTcpClientAsync(done.Token);
                _ = AnswerAsync(client, state, answer, cancel);
            }
        }
    }

    public void Dispose() => _listener.Dispose();

    private static async Task AnswerAsync(TcpClient client, string state, TaskCompletionSource<string?> answer, CancellationToken cancel)
    {
        using var _ = client;
        using var limited = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limited.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            var stream = client.GetStream();
            var fields = Fields(await ReadFirstLineAsync(stream, limited.Token));
            var isOurs = fields is not null && fields.GetValueOrDefault("state") == state && (fields.ContainsKey("code") || fields.ContainsKey("error"));
            var code = isOurs ? fields!.GetValueOrDefault("code") : null;
            await stream.WriteAsync(Page(
                isOurs ? "200 OK" : "404 Not Found",
                !isOurs ? "This page doesn't exist." : code is null ? "The sign-in was cancelled." : "You can close this page and go back to SotaHub."), limited.Token);
            if (isOurs) answer.TrySetResult(code);
        }
        catch (Exception e) when (e is IOException or OperationCanceledException)
        {
            // This connection is gone. The browser opens another one if it still wants something.
        }
    }

    /// <summary>Reads the whole request, because a browser shows an error when it is cut off, and returns its first line.</summary>
    private static async Task<string> ReadFirstLineAsync(Stream stream, CancellationToken cancel)
    {
        var buffer = new byte[16384];
        var length = 0;
        while (length < buffer.Length && buffer.AsSpan(0, length).IndexOf("\r\n\r\n"u8) < 0)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(length), cancel);
            if (read == 0) break;
            length += read;
        }

        return Encoding.ASCII.GetString(buffer, 0, length).Split("\r\n")[0];
    }

    /// <summary>The values from a line like "GET /callback?code=1&amp;state=2 HTTP/1.1", or null for anything else.</summary>
    private static Dictionary<string, string>? Fields(string line)
    {
        if (line.Split(' ') is not ["GET", var target, _] || !target.StartsWith(Path + "?", StringComparison.Ordinal)) return null;
        var fields = new Dictionary<string, string>();
        foreach (var field in target[(Path.Length + 1)..].Split('&'))
        {
            var parts = field.Split('=', 2);
            fields[parts[0]] = parts.Length == 2 ? Uri.UnescapeDataString(parts[1]) : "";
        }

        return fields;
    }

    // Only fixed texts, so nothing from the address can end up in the page.
    private static byte[] Page(string status, string text)
    {
        var html = Encoding.UTF8.GetBytes(
            "<!doctype html><html lang=\"en\"><meta charset=\"utf-8\"><title>SotaHub</title>" +
            "<style>:root{color-scheme:light dark}body{font:18px system-ui;display:grid;place-items:center;height:90vh}</style>" +
            $"<p>{text}</p></html>");
        return
        [
            .. Encoding.ASCII.GetBytes($"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {html.Length}\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n"),
            .. html,
        ];
    }
}
