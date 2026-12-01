using System.Net;
using System.Text;
using Umbraco.Automate.Core.Actions;

namespace Umbraco.Community.Automate.GitHub.Client;

/// <summary>One answer from GitHub: the status, a bounded body and the two headers the error mapping needs.</summary>
internal sealed record GitHubResponse(HttpStatusCode Status, string Body, int? RetryAfterSeconds, bool RateLimitExhausted)
{
    public bool IsSuccess => (int)Status is >= 200 and < 300;
}

/// <summary>The one place a request leaves the package: no redirects, headers first, a bounded body and a clock-driven timeout.</summary>
internal static class GitHubHttp
{
    /// <summary>
    /// The most response bytes ever read. The host is fixed (api.github.com), but a stream is still bounded. It must cover
    /// the largest answer a success carries: GitHub echoes a whole issue or comment body (up to 64 K characters, several
    /// bytes each) and the contents API returns a file of up to 1 MB as base64.
    /// </summary>
    public const int MaxBodyBytes = 4 * 1024 * 1024;

    // Automate's own non-redirecting client: private, loopback and link-local addresses are refused at connect time
    // and a 3xx is returned to us, never followed.
    public const string ClientName = Umbraco.Automate.Core.Constants.HttpClients.NoRedirect;

    /// <summary>Sends the request and returns the answer. Only caller cancellation escapes as an exception; every other failure is a <see cref="GitHubException"/> with a fixed message.</summary>
    public static async Task<GitHubResponse> SendAsync(
        IHttpClientFactory factory,
        TimeProvider time,
        int timeoutSeconds,
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds), time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            var client = factory.CreateClient(ClientName);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, linked.Token);
            var body = await ReadBoundedAsync(response.Content, linked.Token);
            return new GitHubResponse(response.StatusCode, body, RetryAfter(response), RateLimitExhausted(response));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            var (category, message) = GitHubErrors.TimedOut(timeoutSeconds);
            throw new GitHubException(category, message);
        }
        catch (GitHubException)
        {
            throw;
        }
        catch (Exception)
        {
            // Deliberately not logged and not kept as an inner exception: HttpRequestException.Message and
            // RequestUri can hold the request path.
            var (category, message) = GitHubErrors.Unreachable;
            throw new GitHubException(category, message);
        }
    }

    private static int? RetryAfter(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        if (header?.Delta is { } delta)
        {
            return (int)Math.Clamp(delta.TotalSeconds, 0, 86_400);
        }

        return null;
    }

    private static bool RateLimitExhausted(HttpResponseMessage response) =>
        response.Headers.TryGetValues("X-RateLimit-Remaining", out var values) && values.FirstOrDefault() == "0";

    private static async Task<string> ReadBoundedAsync(HttpContent content, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var collected = new MemoryStream();
        var chunk = new byte[16 * 1024];
        while (collected.Length < MaxBodyBytes)
        {
            var read = await stream.ReadAsync(chunk.AsMemory(0, (int)Math.Min(chunk.Length, MaxBodyBytes - collected.Length)), cancellationToken);
            if (read == 0)
            {
                break;
            }

            collected.Write(chunk, 0, read);
        }

        return Encoding.UTF8.GetString(collected.GetBuffer(), 0, (int)collected.Length);
    }
}
