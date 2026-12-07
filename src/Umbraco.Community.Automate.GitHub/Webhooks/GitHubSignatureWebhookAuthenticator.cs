using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Umbraco.Automate.Core.Triggers.Webhooks;
using Umbraco.Community.Automate.GitHub.Credentials;

namespace Umbraco.Community.Automate.GitHub.Webhooks;

/// <summary>
/// Authenticates GitHub webhooks for Automate's built-in Webhook trigger: one <c>X-Hub-Signature-256</c> header,
/// HMAC-SHA256 over the raw body with the package-owned webhook secret, then a replay check on a hash of that
/// verified body. Anything unexpected fails closed, so an unsigned request never starts a run.
/// </summary>
/// <remarks>
/// Automate creates one instance for the authenticator collection, so this class keeps no state of its own; the
/// replay guard is an injected singleton. GitHub signs no timestamp, so unlike a timestamped sender there is no
/// freshness window: the remembered body hash is the only replay defence. The delivery id cannot be that defence, as it
/// is outside the HMAC and a replayer can change it freely.
/// Internal with a public constructor: the dependencies are internal, and DI needs only the constructor public.
/// </remarks>
[WebhookAuthenticator(
    "community.github.signature",
    "GitHub webhook secret",
    Description = "Checks GitHub's X-Hub-Signature-256 with a webhook secret set in configuration, and rejects replayed deliveries.")]
internal sealed class GitHubSignatureWebhookAuthenticator(
    GitHubCredentialStore store,
    WebhookReplayGuard replayGuard,
    ILogger<GitHubSignatureWebhookAuthenticator> logger) : WebhookAuthenticatorBase<GitHubSignatureSettings>
{
    /// <summary>The header GitHub signs deliveries with.</summary>
    public const string SignatureHeader = "X-Hub-Signature-256";

    /// <summary>
    /// The header carrying the delivery GUID. It is outside the HMAC, so it keys nothing: it is only required to be
    /// present and well formed, which a request from something other than GitHub usually is not.
    /// </summary>
    public const string DeliveryHeader = "X-GitHub-Delivery";

    /// <summary>GitHub's own maximum payload is 25 MB; a larger body cannot be a real delivery.</summary>
    public const int MaxBodyBytes = 25 * 1024 * 1024;

    /// <summary>GitHub's guidance is a long random secret; shorter ones are refused.</summary>
    public const int MinimumSecretLength = 32;

    // True, so Automate's endpoint reads the body asynchronously (bounded by its payload limit) before Validate runs.
    // Validate is synchronous; reading the socket here would block a thread for as long as a slow client kept
    // sending. The cost: the endpoint's StreamReader drops a BOM and replaces invalid UTF-8, so the text is
    // re-encoded and any length change from Content-Length fails closed.
    /// <inheritdoc />
    public override bool RequiresBody => true;

    /// <summary>GitHub's legacy SHA-1 signature header, still sent beside <see cref="SignatureHeader"/> (spike S5, 7 Dec 2026).</summary>
    public const string LegacySignatureHeader = "X-Hub-Signature";

    // The stored trigger output drops these, so a run never holds a body-plus-signature pair. The legacy SHA-1
    // header is dropped too even though it is never verified: it is an HMAC of the same body under the same secret.
    // The verified header stays first.
    /// <inheritdoc />
    public override IReadOnlyCollection<string> CredentialHeaderNames => [SignatureHeader, LegacySignatureHeader];

    /// <inheritdoc />
    protected override bool Validate(WebhookAuthenticationContext context, GitHubSignatureSettings settings)
    {
        try
        {
            return ValidateCore(context.Request, context.Body, settings);
        }
        catch (Exception ex)
        {
            // Type only: an exception message from configuration or the request could carry a value.
            logger.LogWarning("GitHub webhook rejected: the check threw {ExceptionType}.", ex.GetType().FullName);
            return false;
        }
    }

    private bool ValidateCore(HttpRequest request, string? text, GitHubSignatureSettings? settings)
    {
        if (settings is null)
        {
            return Reject(request, "no authenticator settings");
        }

        // Exactly one header value; two could be read differently by different readers.
        if (!request.Headers.TryGetValue(SignatureHeader, out var signatureValues) || signatureValues.Count != 1)
        {
            return Reject(request, "missing or repeated signature header");
        }

        if (!GitHubSignature.TryParseHeader(signatureValues[0], out var signature))
        {
            return Reject(request, "malformed signature header");
        }

        if (!HasWellFormedDeliveryId(request))
        {
            return Reject(request, "missing, repeated or malformed delivery header");
        }

        if (!TryGetSecret(settings.CredentialName, out var secret))
        {
            return false;
        }

        if (string.IsNullOrEmpty(text))
        {
            return Reject(request, "empty body");
        }

        // Both limits before any allocation or hashing, so an oversized request costs almost nothing.
        if (request.ContentLength > MaxBodyBytes || Encoding.UTF8.GetByteCount(text) > MaxBodyBytes)
        {
            return Reject(request, "body over the size cap", LogLevel.Information);
        }

        var body = Encoding.UTF8.GetBytes(text);

        // The decoded text no longer matches what was sent (a BOM or invalid UTF-8 was rewritten), so its bytes
        // are not the signed bytes. Refused rather than guessed at; GitHub sends plain UTF-8.
        if (request.ContentLength is { } sent && sent != body.Length)
        {
            return Reject(request, "body was altered by decoding (BOM or invalid UTF-8)", LogLevel.Information);
        }

        if (!GitHubSignature.Verify(body, secret, signature!))
        {
            return Reject(request, "signature mismatch", LogLevel.Information);
        }

        // Only after the HMAC has passed, so unauthenticated traffic can neither fill the guard nor use up the entry for
        // a body that GitHub is about to send for real. The key is the verified body, never the unsigned delivery id.
        if (!replayGuard.TryAccept(ReplayScope(request), body, out var reason))
        {
            return Reject(request, reason!.TrimEnd('.'), LogLevel.Information);
        }

        return true;
    }

    // Only the canonical hyphenated form GitHub sends. Guid.TryParse also takes braces, parentheses and bare hex, and
    // TryParseExact still trims surrounding whitespace, so the length is pinned too: one id has one spelling.
    private static bool HasWellFormedDeliveryId(HttpRequest request) =>
        request.Headers.TryGetValue(DeliveryHeader, out var values)
            && values.Count == 1
            && values[0] is { Length: 36 } text
            && Guid.TryParseExact(text, "D", out _);

    private bool TryGetSecret(string? credentialName, out string secret)
    {
        secret = string.Empty;

        // The store's errors name the configuration key or the allow-list entry, never a value.
        if (!store.TryGet(credentialName, GitHubCredentialPart.WebhookSecret, out var value, out var error))
        {
            logger.LogWarning("GitHub webhook rejected: {Error}", error);
            return false;
        }

        if (value!.Length < MinimumSecretLength)
        {
            store.TryNormaliseName(credentialName, out var normalised, out _);
            logger.LogWarning(
                "GitHub webhook rejected: the secret at {Key} is shorter than {MinimumLength} characters.",
                store.KeyFor(normalised!, GitHubCredentialPart.WebhookSecret),
                MinimumSecretLength);
            return false;
        }

        secret = value;
        return true;
    }

    // The route value is the automation id, one per webhook URL. The path hash is the fallback if Automate ever
    // stops supplying it. Both are per-automation scopes, so one signed body can reach two automations.
    private static string ReplayScope(HttpRequest request)
    {
        var routeValue = request.RouteValues.TryGetValue("automationId", out var value) ? value : null;
        if (routeValue is Guid id || Guid.TryParse(routeValue as string, out id))
        {
            return id.ToString("D");
        }

        var path = (request.Path.Value ?? string.Empty).ToLowerInvariant();
        return "path-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(path)));
    }

    // Malformed requests log at Debug so unauthenticated noise cannot flood the log; a bad signature, an oversized
    // body or a replay logs at Information. The trace identifier ties a line to the request; no header or body value is logged.
    private bool Reject(HttpRequest request, string reason, LogLevel level = LogLevel.Debug)
    {
        logger.Log(level, "GitHub webhook rejected: {Reason} (request {TraceId}).", reason, request.HttpContext?.TraceIdentifier);
        return false;
    }
}
