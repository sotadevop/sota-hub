using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace SotaHub.Core;

/// <summary>Downloads a release and checks it. The file only counts when its size and checksum match what GitHub says.</summary>
internal static class Downloader
{
    private const string Stopped = "The download stopped. Check your internet connection and try again.";

    /// <param name="token">Only needed for a private repository.</param>
    /// <param name="progress">Receives the number of bytes downloaded so far.</param>
    public static async Task DownloadAsync(
        HttpClient http, AppRelease release, string path, string? token, IProgress<long>? progress, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, release.Download);
        // Without this, GitHub's API answers with a description of the file instead of the file.
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));
        // GitHub forwards to its file storage. HttpClient leaves the token out of a forwarded request.
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel);
            response.EnsureSuccessStatusCode();
        }
        catch (HttpRequestException e)
        {
            throw new HubException(Stopped, e);
        }

        using var _ = response;
        await using var source = await response.Content.ReadAsStreamAsync(cancel);
        await using var target = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        var buffer = new byte[81920];
        long total = 0;
        while (true)
        {
            // A connection that goes silent would otherwise wait forever.
            using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            stall.CancelAfter(TimeSpan.FromSeconds(30));
            int read;
            try
            {
                read = await source.ReadAsync(buffer, stall.Token);
            }
            catch (Exception e) when (e is HttpRequestException or HttpIOException ||
                                      (e is OperationCanceledException && !cancel.IsCancellationRequested))
            {
                throw new HubException(Stopped, e);
            }

            if (read == 0) break;
            total += read;
            if (total > release.Size) break;
            hash.AppendData(buffer, 0, read);
            await target.WriteAsync(buffer.AsMemory(0, read), cancel);
            progress?.Report(total);
        }

        if (total != release.Size || Convert.ToHexStringLower(hash.GetHashAndReset()) != release.Sha256)
        {
            throw new HubException("The downloaded file is damaged or was changed, so it wasn't installed. Try again.");
        }
    }

    /// <summary>Deletes a file that is not needed any more. Returns false if it is still in use.</summary>
    public static bool Discard(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A leftover file is harmless and is overwritten next time.
            return false;
        }
    }
}
