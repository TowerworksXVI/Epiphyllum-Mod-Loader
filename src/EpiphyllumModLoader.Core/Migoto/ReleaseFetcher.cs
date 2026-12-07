using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace EpiphyllumModLoader.Core.Migoto;

/// <summary>A request the release source answered with an error status, or didn't answer.</summary>
public sealed class ReleaseFetchException : Exception
{
    /// <summary>The HTTP status, or null when no answer arrived.</summary>
    public HttpStatusCode? Status { get; }

    /// <summary>No answer arrived in the time allowed.</summary>
    public bool TimedOut { get; }

    public ReleaseFetchException(HttpStatusCode? status, string message, bool timedOut = false) : base(message)
    {
        Status = status;
        TimedOut = timedOut;
    }
}

/// <summary>The network half of a host update, behind an interface so the update's own rules can be driven
/// against a release that lives on disk.</summary>
public interface IReleaseFetcher
{
    /// <summary>The text at <paramref name="url"/>. Throws <see cref="ReleaseFetchException"/> on an error
    /// status or no answer.</summary>
    Task<string> GetTextAsync(string url, CancellationToken cancel);

    /// <summary>Save what <paramref name="url"/> serves to <paramref name="file"/>, stopping with an
    /// <see cref="InvalidDataException"/> once it passes <paramref name="maxBytes"/>.</summary>
    Task DownloadAsync(string url, string file, long maxBytes, CancellationToken cancel);
}

/// <summary>The fetcher the app uses: plain HTTPS requests, signed in as nobody.</summary>
public sealed class HttpReleaseFetcher : IReleaseFetcher, IDisposable
{
    private readonly HttpClient _http;

    public HttpReleaseFetcher()
    {
        _http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Epiphyllum-Mod-Loader", AppVersion.Current));
    }

    public async Task<string> GetTextAsync(string url, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await Send(request, HttpCompletionOption.ResponseContentRead, cancel).ConfigureAwait(false);
        try { return await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false); }
        catch (Exception e) when (e is HttpRequestException or IOException) { throw new ReleaseFetchException(null, e.Message); }
    }

    public async Task DownloadAsync(string url, string file, long maxBytes, CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        using var response = await Send(request, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
        try
        {
            await using var body = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
            await using var output = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None);
            byte[] buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = await body.ReadAsync(buffer, cancel).ConfigureAwait(false)) > 0)
            {
                total += read;
                if (total > maxBytes) throw new InvalidDataException("download larger than allowed");
                await output.WriteAsync(buffer.AsMemory(0, read), cancel).ConfigureAwait(false);
            }
        }
        catch (HttpRequestException e) { throw new ReleaseFetchException(null, e.Message); }
    }

    private async Task<HttpResponseMessage> Send(HttpRequestMessage request, HttpCompletionOption completion,
        CancellationToken cancel)
    {
        HttpResponseMessage response;
        try { response = await _http.SendAsync(request, completion, cancel).ConfigureAwait(false); }
        catch (HttpRequestException e) { throw new ReleaseFetchException(null, e.Message); }
        // HttpClient reports its own timeout as a cancellation the caller never asked for
        catch (TaskCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new ReleaseFetchException(null, "timed out", timedOut: true);
        }
        if (response.IsSuccessStatusCode) return response;
        var status = response.StatusCode;
        response.Dispose();
        throw new ReleaseFetchException(status, $"HTTP {(int)status}");
    }

    public void Dispose() => _http.Dispose();
}
