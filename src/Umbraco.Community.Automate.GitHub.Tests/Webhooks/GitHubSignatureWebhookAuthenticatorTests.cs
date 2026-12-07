using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Umbraco.Automate.Core.Configuration;
using Umbraco.Automate.Core.Triggers.Webhooks;
using Umbraco.Community.Automate.GitHub.Webhooks;

namespace Umbraco.Community.Automate.GitHub.Tests.Webhooks;

public class GitHubSignatureWebhookAuthenticatorTests
{
    private const string OtherSecret = "test-only-other-secret-0123456789abc"; // gitleaks:allow

    private static readonly int Cap = GitHubSignatureWebhookAuthenticator.MaxBodyBytes;

    [Fact]
    public void Alias_IsFrozenValue() => Assert.Equal("community.github.signature", new WebhookRig().Authenticator.Alias);

    [Fact]
    public void Name_IsGitHubWebhookSecret() => Assert.Equal("GitHub webhook secret", new WebhookRig().Authenticator.Name);

    // The endpoint then reads the body asynchronously, bounded by its own limit, before the synchronous Validate runs.
    [Fact]
    public void RequiresBody_IsTrue() => Assert.True(new WebhookRig().Authenticator.RequiresBody);

    [Fact]
    public void CredentialHeaderNames_ContainsXHubSignature256() =>
        Assert.Contains("X-Hub-Signature-256", new WebhookRig().Authenticator.CredentialHeaderNames);

    // Found in the live check (S5): GitHub also sends the legacy SHA-1 signature as X-Hub-Signature, and it was kept in
    // the stored run beside the body. Both signature headers must be dropped, whichever one we verify.
    [Fact]
    public void CredentialHeaderNames_ContainsLegacyXHubSignature() =>
        Assert.Contains("X-Hub-Signature", new WebhookRig().Authenticator.CredentialHeaderNames);

    // The verified header stays first: the plain-secret fallback test reads it with First().
    [Fact]
    public void CredentialHeaderNames_AreBothSignatureHeaders() =>
        Assert.Equal(["X-Hub-Signature-256", "X-Hub-Signature"], new WebhookRig().Authenticator.CredentialHeaderNames);

    // If the package is removed, Automate's plain-secret authenticator reads a field named Secret. Ours holds a name only.
    [Fact]
    public void Settings_FieldNamedCredentialName_NoFieldNamedSecret()
    {
        var names = typeof(GitHubSignatureSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).ToArray();

        Assert.Equal(["CredentialName"], names);
        Assert.DoesNotContain(names, n => n.Contains("Secret", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData(" ", null)]
    [InlineData(null, "")]
    public void Fallback_PlainSecretReadingOurSettings_Refuses(string? header, string? query)
    {
        IWebhookAuthenticator plain = new Umbraco.Automate.Core.Triggers.Webhooks.BuiltIn.PlainSecretWebhookAuthenticator();
        var stored = JsonSerializer.Serialize(WebhookRig.Settings(), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var asPlain = JsonSerializer.Deserialize(stored, plain.SettingsType!, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var context = WebhookRig.Signed("{}");
        if (header is not null)
        {
            context.Request.Headers[plain.CredentialHeaderNames.First()] = header;
        }

        if (query is not null)
        {
            context.Request.QueryString = new QueryString($"?{plain.CredentialQueryParameterNames.First()}={query}");
        }

        Assert.False(plain.Validate(context, asPlain));
    }

    // ---- Signature -------------------------------------------------------------------------------------------------

    [Fact]
    public void Signature_Valid_Accepted()
    {
        var rig = new WebhookRig();

        Assert.True(rig.Validate(WebhookRig.Signed(WebhookRig.Payload())));
    }

    [Fact]
    public void Signature_WrongSecret_Rejected()
    {
        var rig = new WebhookRig(OtherSecret);

        Assert.False(rig.Validate(WebhookRig.Signed(WebhookRig.Payload())));
    }

    [Fact]
    public void Signature_ForgedWithAnotherSecret_Rejected()
    {
        var rig = new WebhookRig();

        Assert.False(rig.Validate(WebhookRig.Signed(WebhookRig.Payload(), OtherSecret)));
    }

    [Fact]
    public void Signature_BodyTampered_Rejected()
    {
        var rig = new WebhookRig();
        var signed = Encoding.UTF8.GetBytes(WebhookRig.Payload());
        var tampered = Encoding.UTF8.GetBytes(WebhookRig.Payload(",\"extra\":1"));

        Assert.False(rig.Validate(WebhookRig.Request(tampered, [WebhookRig.Sign(signed)], [WebhookRig.DeliveryId.ToString()], WebhookRig.AutomationId.ToString())));
    }

    [Fact]
    public void Signature_NonAsciiBody_Accepted()
    {
        var rig = new WebhookRig();

        Assert.True(rig.Validate(WebhookRig.Signed(WebhookRig.Payload(",\"title\":\"Café 🚀 Ünïcödé\""))));
    }

    // Automate's StreamReader drops a BOM, so the decoded text no longer has the signed length. Such a body fails
    // closed rather than being re-encoded and guessed at; GitHub sends no BOM.
    [Fact]
    public void Signature_BomBody_FailsClosed()
    {
        var rig = new WebhookRig();
        byte[] body = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(WebhookRig.Payload())];

        Assert.False(rig.Validate(WebhookRig.Request(body, [WebhookRig.Sign(body)], [WebhookRig.DeliveryId.ToString()], WebhookRig.AutomationId.ToString())));
    }

    // Invalid UTF-8 decodes to U+FFFD (three bytes each), so the decoded body is longer than Content-Length.
    [Fact]
    public void Signature_DecodedLengthDiffersFromContentLength_Rejected()
    {
        var rig = new WebhookRig();
        var text = Encoding.UTF8.GetBytes(WebhookRig.Payload(",\"x\":\"\""));
        byte[] body = [.. text[..^2], 0xFF, 0xFE, .. text[^2..]];
        var decoded = Encoding.UTF8.GetBytes(new StreamReader(new MemoryStream(body)).ReadToEnd());

        // The signature is valid for the decoded text, so only the length check can reject it.
        Assert.False(rig.Validate(WebhookRig.Request(body, [WebhookRig.Sign(decoded)], [WebhookRig.DeliveryId.ToString()], WebhookRig.AutomationId.ToString())));
    }

    // A chunked request has no Content-Length; the HMAC alone decides.
    [Fact]
    public void Signature_NoContentLength_StillVerifies()
    {
        var rig = new WebhookRig();
        var body = Encoding.UTF8.GetBytes(WebhookRig.Payload(",\"title\":\"Café 🚀\""));

        Assert.True(rig.Validate(WebhookRig.Request(body, [WebhookRig.Sign(body)], [WebhookRig.DeliveryId.ToString()], WebhookRig.AutomationId.ToString(), sendContentLength: false)));
    }

    [Fact]
    public void Signature_MissingHeader_Rejected()
    {
        var rig = new WebhookRig();
        var body = Encoding.UTF8.GetBytes(WebhookRig.Payload());

        Assert.False(rig.Validate(WebhookRig.Request(body, null, [WebhookRig.DeliveryId.ToString()], WebhookRig.AutomationId.ToString())));
    }

    // GitHub's older SHA-1 header is not a substitute for the SHA-256 one.
    [Fact]
    public void Signature_OnlyLegacySha1Header_Rejected()
    {
        var rig = new WebhookRig();
        var context = WebhookRig.Request(Encoding.UTF8.GetBytes(WebhookRig.Payload()), null, [WebhookRig.DeliveryId.ToString()], WebhookRig.AutomationId.ToString());
        context.Request.Headers["X-Hub-Signature"] = "sha1=0123456789abcdef0123456789abcdef01234567";

        Assert.False(rig.Validate(context));
    }

    [Fact]
    public void Signature_RepeatedHeader_Rejected()
    {
        var rig = new WebhookRig();
        var body = Encoding.UTF8.GetBytes(WebhookRig.Payload());
        var good = WebhookRig.Sign(body);

        Assert.False(rig.Validate(WebhookRig.Request(body, [good, good], [WebhookRig.DeliveryId.ToString()], WebhookRig.AutomationId.ToString())));
    }

    [Theory]
    [InlineData("")]
    [InlineData("sha1=0123456789abcdef0123456789abcdef01234567")]
    [InlineData("sha256=zz")]
    [InlineData("sha256=abc")]
    public void Signature_MalformedHeader_Rejected(string header)
    {
        var rig = new WebhookRig();
        var body = Encoding.UTF8.GetBytes(WebhookRig.Payload());

        Assert.False(rig.Validate(WebhookRig.Request(body, [header], [WebhookRig.DeliveryId.ToString()], WebhookRig.AutomationId.ToString())));
    }

    [Fact]
    public void Signature_WrongPrefixWithValidHex_Rejected()
    {
        var rig = new WebhookRig();
        var body = Encoding.UTF8.GetBytes(WebhookRig.Payload());
        var hex = WebhookRig.Sign(body)["sha256=".Length..];

        Assert.False(rig.Validate(WebhookRig.Request(body, ["sha1=" + hex], [WebhookRig.DeliveryId.ToString()], WebhookRig.AutomationId.ToString())));
        Assert.False(rig.Validate(WebhookRig.Request(body, [hex], [WebhookRig.DeliveryId.ToString()], WebhookRig.AutomationId.ToString())));
    }

    [Fact]
    public void Signature_NonHexCharacter_Rejected()
    {
        var rig = new WebhookRig();
        var body = Encoding.UTF8.GetBytes(WebhookRig.Payload());
        var good = WebhookRig.Sign(body);

        Assert.False(rig.Validate(WebhookRig.Request(body, [good[..^1] + "g"], [WebhookRig.DeliveryId.ToString()], WebhookRig.AutomationId.ToString())));
    }

    [Theory]
    [InlineData(63)]
    [InlineData(65)]
    public void Signature_Not64Hex_Rejected(int length)
    {
        var rig = new WebhookRig();
        var body = Encoding.UTF8.GetBytes(WebhookRig.Payload());
        var good = WebhookRig.Sign(body);
        var header = length < 64 ? good[..^1] : good + "0";

        Assert.False(rig.Validate(WebhookRig.Request(body, [header], [WebhookRig.DeliveryId.ToString()], WebhookRig.AutomationId.ToString())));
    }

    [Fact]
    public void Validate_NullSettings_Rejected()
    {
        var rig = new WebhookRig();

        Assert.False(rig.Authenticator.Validate(WebhookRig.Signed(WebhookRig.Payload()), null));
    }

    // ---- Body ------------------------------------------------------------------------------------------------------

    [Fact]
    public void Body_Empty_Rejected()
    {
        var rig = new WebhookRig();
        var body = Array.Empty<byte>();

        Assert.False(rig.Validate(WebhookRig.Request(body, [WebhookRig.Sign(body)], [WebhookRig.DeliveryId.ToString()], WebhookRig.AutomationId.ToString())));
    }

    [Fact]
    public void Body_Null_Rejected()
    {
        var rig = new WebhookRig();
        var context = WebhookRig.Signed("{}");
        context = new WebhookAuthenticationContext { Request = context.Request, Body = null };

        Assert.False(rig.Validate(context));
    }

    [Fact]
    public void Body_OverCap_Rejected()
    {
        var rig = new WebhookRig();

        // Validly signed, so only the cap can reject it.
        Assert.False(rig.Validate(WebhookRig.Signed(new string('a', Cap + 1))));
    }

    [Fact]
    public void Body_AtCap_Accepted()
    {
        var rig = new WebhookRig();

        Assert.True(rig.Validate(WebhookRig.Signed(new string('a', Cap))));
    }

    // A multi-byte body whose character count is under the cap but whose UTF-8 length is over it.
    [Fact]
    public void Body_OverCapInBytesNotCharacters_Rejected()
    {
        var rig = new WebhookRig();

        Assert.False(rig.Validate(WebhookRig.Signed(new string('é', (Cap / 2) + 1))));
    }

    // An over-cap declared length is refused before any hashing, so it records nothing in the replay guard.
    [Fact]
    public void Body_OverCap_DoesNotConsumeReplayEntry()
    {
        var rig = new WebhookRig();

        Assert.False(rig.Validate(WebhookRig.Signed(new string('a', Cap + 1))));
        Assert.True(rig.Validate(WebhookRig.Signed(WebhookRig.Payload())));
    }

    // ---- Replay and delivery header --------------------------------------------------------------------------------
    // GitHub signs no timestamp and the X-GitHub-Delivery header is outside the HMAC, so anyone holding one signed
    // delivery can resend it with a fresh GUID. The signed body is the only thing the sender cannot change, so it keys
    // the replay check.

    [Fact]
    public void Replay_SameDelivery_Rejected()
    {
        var rig = new WebhookRig();
        var body = WebhookRig.Payload();

        Assert.True(rig.Validate(WebhookRig.Signed(body)));
        Assert.False(rig.Validate(WebhookRig.Signed(body)));
    }

    // The delivery id keys nothing: a different validly signed body is a different delivery even under the same id.
    [Fact]
    public void Replay_SameDeliveryDifferentSignedBody_Accepted()
    {
        var rig = new WebhookRig();

        Assert.True(rig.Validate(WebhookRig.Signed(WebhookRig.Payload())));
        Assert.True(rig.Validate(WebhookRig.Signed(WebhookRig.Payload(",\"n\":2"))));
    }

    // The attack the delivery-id key allowed: the captured signed request resent with a fresh GUID.
    [Fact]
    public void Replay_SameBodyDifferentDelivery_Rejected()
    {
        var rig = new WebhookRig();
        var body = WebhookRig.Payload();

        Assert.True(rig.Validate(WebhookRig.Signed(body, delivery: Guid.NewGuid())));
        Assert.False(rig.Validate(WebhookRig.Signed(body, delivery: Guid.NewGuid())));
    }

    [Fact]
    public void Replay_SameBodyOtherAutomation_Accepted()
    {
        var rig = new WebhookRig();
        var body = WebhookRig.Payload();

        Assert.True(rig.Validate(WebhookRig.Signed(body, automationId: Guid.NewGuid().ToString())));
        Assert.True(rig.Validate(WebhookRig.Signed(body, automationId: Guid.NewGuid().ToString())));
    }

    // The valid-HMAC rule: a forged request must not use up an entry for a body GitHub is about to send for real.
    [Fact]
    public void Replay_BadSignature_DoesNotConsumeReplayEntry()
    {
        var rig = new WebhookRig();
        var body = WebhookRig.Payload();

        Assert.False(rig.Validate(WebhookRig.Signed(body, OtherSecret)));
        Assert.True(rig.Validate(WebhookRig.Signed(body)));
    }

    [Fact]
    public void Replay_AcceptedAgainAfterRetention()
    {
        var rig = new WebhookRig();
        var body = WebhookRig.Payload();

        Assert.True(rig.Validate(WebhookRig.Signed(body)));
        rig.Time.Advance(WebhookReplayGuard.Retention - TimeSpan.FromSeconds(1));
        Assert.False(rig.Validate(WebhookRig.Signed(body)));
        rig.Time.Advance(TimeSpan.FromSeconds(2));
        Assert.True(rig.Validate(WebhookRig.Signed(body)));
    }

    [Fact]
    public void Replay_FallbackScope_UsesPathHash()
    {
        var rig = new WebhookRig();
        var bytes = Encoding.UTF8.GetBytes(WebhookRig.Payload());
        var sig = WebhookRig.Sign(bytes);
        string?[] delivery = [WebhookRig.DeliveryId.ToString()];

        // No automationId route value: the path decides the scope, case-insensitively.
        Assert.True(rig.Validate(WebhookRig.Request(bytes, [sig], delivery, automationId: null, path: "/automate/webhook/A")));
        Assert.False(rig.Validate(WebhookRig.Request(bytes, [sig], delivery, automationId: null, path: "/automate/webhook/a")));
        Assert.True(rig.Validate(WebhookRig.Request(bytes, [sig], delivery, automationId: null, path: "/automate/webhook/b")));
    }

    [Fact]
    public void Replay_GuidRouteValue_SameScopeAsString()
    {
        var rig = new WebhookRig();
        var body = WebhookRig.Payload();

        Assert.True(rig.Validate(WebhookRig.Signed(body, automationId: WebhookRig.AutomationId)));
        Assert.False(rig.Validate(WebhookRig.Signed(body, automationId: WebhookRig.AutomationId.ToString("D").ToUpperInvariant())));
    }

    // Respelling the unsigned header does not make a captured request new.
    [Fact]
    public void Replay_SameBodyDeliveryIdRespelled_Rejected()
    {
        var rig = new WebhookRig();
        var body = Encoding.UTF8.GetBytes(WebhookRig.Payload());
        var sig = WebhookRig.Sign(body);

        Assert.True(rig.Validate(WebhookRig.Request(body, [sig], [WebhookRig.DeliveryId.ToString("D")], WebhookRig.AutomationId.ToString())));
        Assert.False(rig.Validate(WebhookRig.Request(body, [sig], [WebhookRig.DeliveryId.ToString("D").ToUpperInvariant()], WebhookRig.AutomationId.ToString())));
    }

    [Fact]
    public void Delivery_Missing_Rejected()
    {
        var rig = new WebhookRig();
        var body = Encoding.UTF8.GetBytes(WebhookRig.Payload());

        Assert.False(rig.Validate(WebhookRig.Request(body, [WebhookRig.Sign(body)], deliveries: null, automationId: WebhookRig.AutomationId.ToString())));
    }

    [Fact]
    public void Delivery_Repeated_Rejected()
    {
        var rig = new WebhookRig();
        var body = Encoding.UTF8.GetBytes(WebhookRig.Payload());
        var id = WebhookRig.DeliveryId.ToString();

        Assert.False(rig.Validate(WebhookRig.Request(body, [WebhookRig.Sign(body)], [id, id], WebhookRig.AutomationId.ToString())));
        Assert.False(rig.Validate(WebhookRig.Request(body, [WebhookRig.Sign(body)], [id, Guid.NewGuid().ToString()], WebhookRig.AutomationId.ToString())));
    }

    // Only the canonical hyphenated form GitHub sends is accepted: the braced, bare-hex and parenthesised forms
    // Guid.Parse also takes would let one id be spelled several ways.
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("not-a-guid")]
    [InlineData("72d3162e-cc78-11e3-81ab-4c9367dc095")]
    [InlineData("72d3162e-cc78-11e3-81ab-4c9367dc09580")]
    [InlineData("72d3162ecc7811e381ab4c9367dc0958")]
    [InlineData("{72d3162e-cc78-11e3-81ab-4c9367dc0958}")]
    [InlineData("(72d3162e-cc78-11e3-81ab-4c9367dc0958)")]
    [InlineData(" 72d3162e-cc78-11e3-81ab-4c9367dc0958")]
    [InlineData("72d3162e-cc78-11e3-81ab-4c9367dc0958 ")]
    [InlineData("72d3162e-cc78-11e3-81ab-4c9367dc095g")]
    public void Delivery_Malformed_Rejected(string delivery)
    {
        var rig = new WebhookRig();
        var body = Encoding.UTF8.GetBytes(WebhookRig.Payload());

        Assert.False(rig.Validate(WebhookRig.Request(body, [WebhookRig.Sign(body)], [delivery], WebhookRig.AutomationId.ToString())));
    }

    [Fact]
    public async Task Replay_ConcurrentSameBody_OnlyOneAccepted()
    {
        var rig = new WebhookRig();
        var body = WebhookRig.Payload();
        using var start = new ManualResetEventSlim();

        // A fresh delivery id per request: only the body can be what makes exactly one of them win.
        var tasks = Enumerable.Range(0, 32).Select(_ => Task.Run(() =>
        {
            var context = WebhookRig.Signed(body, delivery: Guid.NewGuid());
            start.Wait();
            return rig.Validate(context);
        })).ToArray();
        start.Set();
        var results = await Task.WhenAll(tasks);

        Assert.Equal(1, results.Count(r => r));
    }

    [Fact]
    public void Composer_RegistersGuardAsSingleton()
    {
        var rig = new WebhookRig();

        Assert.Contains(rig.Services, d => d.ServiceType == typeof(WebhookReplayGuard) && d.Lifetime == ServiceLifetime.Singleton);
        Assert.Same(rig.Provider.GetRequiredService<WebhookReplayGuard>(), rig.Provider.GetRequiredService<WebhookReplayGuard>());
    }

    // Authenticators are not attribute-discovered, so a missing registration fails silently on a site.
    [Fact]
    public void Composer_RegistersTheAuthenticator()
    {
        var rig = new WebhookRig();

        var registered = rig.Provider.GetRequiredService<WebhookAuthenticatorCollection>();

        Assert.Contains(registered, a => a is GitHubSignatureWebhookAuthenticator && a.Alias == "community.github.signature");
    }

    // ---- Secret ----------------------------------------------------------------------------------------------------

    [Fact]
    public void Secret_ShorterThan32_RejectedAndWarnsWithKeyOnly()
    {
        const string shortSecret = "only-31-characters-long-secret!"; // gitleaks:allow
        Assert.Equal(31, shortSecret.Length);
        var rig = new WebhookRig(shortSecret);

        Assert.False(rig.Validate(WebhookRig.Signed(WebhookRig.Payload(), shortSecret)));
        Assert.Contains(rig.LogLines, l => l.StartsWith("Warning", StringComparison.Ordinal) && l.Contains(WebhookRig.SecretKey, StringComparison.Ordinal));
        Assert.DoesNotContain(rig.LogLines, l => l.Contains(shortSecret, StringComparison.Ordinal));
    }

    [Fact]
    public void Secret_Exactly32_Accepted()
    {
        const string secret = "exactly-32-characters-long-sec!"; // gitleaks:allow
        var padded = secret + "x";
        Assert.Equal(32, padded.Length);
        var rig = new WebhookRig(padded);

        Assert.True(rig.Validate(WebhookRig.Signed(WebhookRig.Payload(), padded)));
    }

    [Fact]
    public void Secret_NotConfigured_RejectedAndWarnsWithKey()
    {
        var rig = new WebhookRig(secret: null);

        Assert.False(rig.Validate(WebhookRig.Signed(WebhookRig.Payload())));
        Assert.Contains(rig.LogLines, l => l.StartsWith("Warning", StringComparison.Ordinal) && l.Contains(WebhookRig.SecretKey, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Bad Name")]
    [InlineData("../x")]
    public void Secret_InvalidCredentialName_Rejected(string name)
    {
        var rig = new WebhookRig();

        Assert.False(rig.Validate(WebhookRig.Signed(WebhookRig.Payload()), WebhookRig.Settings(name)));
    }

    // An allow-list entry that exposes the credential prefix refuses the read.
    [Theory]
    [InlineData("Umbraco:Automate")]
    [InlineData("Umbraco:Automate:GitHub:Credentials")]
    public void Secret_PrefixAllowListed_Rejected(string prefix)
    {
        var rig = new WebhookRig(services: s => s.Configure<AutomateOptions>(o =>
            o.AllowedConfigurationKeyPrefixes = [.. o.AllowedConfigurationKeyPrefixes, prefix]));

        Assert.False(rig.Validate(WebhookRig.Signed(WebhookRig.Payload())));
        Assert.Contains(rig.LogLines, l => l.StartsWith("Warning", StringComparison.Ordinal) && l.Contains(prefix, StringComparison.Ordinal));
    }

    // The secret is read per call, so a rotation takes effect without a restart.
    [Fact]
    public void Secret_Rotated_UsesNewSecret()
    {
        var rig = new WebhookRig();

        Assert.True(rig.Validate(WebhookRig.Signed(WebhookRig.Payload(",\"n\":1"), delivery: Guid.NewGuid())));

        rig.RotateSecret(OtherSecret);

        Assert.False(rig.Validate(WebhookRig.Signed(WebhookRig.Payload(",\"n\":2"), delivery: Guid.NewGuid())));
        Assert.True(rig.Validate(WebhookRig.Signed(WebhookRig.Payload(",\"n\":3"), OtherSecret, Guid.NewGuid())));
    }

    // ---- Failure handling and logging -------------------------------------------------------------------------------

    [Fact]
    public void Validate_StoreThrows_FailsClosedAndLogsTypeOnly()
    {
        const string message = "provider exploded with sensitive detail";
        var rig = new WebhookRig(services: s =>
            s.AddSingleton<IConfiguration>(new ConfigurationBuilder().Add(new ThrowingSource(message)).Build()));

        Assert.False(rig.Validate(WebhookRig.Signed(WebhookRig.Payload())));
        Assert.Contains(rig.LogLines, l => l.StartsWith("Warning", StringComparison.Ordinal) && l.Contains(nameof(InvalidOperationException), StringComparison.Ordinal));
        Assert.DoesNotContain(rig.LogLines, l => l.Contains(message, StringComparison.Ordinal));
    }

    [Fact]
    public void Validate_RequestThrows_FailsClosedAndLogsTypeOnly()
    {
        const string message = "request exploded with sensitive detail";
        var rig = new WebhookRig();
        var body = WebhookRig.Signed(WebhookRig.Payload()).Body;
        var request = Substitute.For<HttpRequest>();
        request.Headers.Returns(_ => throw new IOException(message));

        Assert.False(rig.Validate(new WebhookAuthenticationContext { Request = request, Body = body }));
        Assert.Contains(rig.LogLines, l => l.StartsWith("Warning", StringComparison.Ordinal) && l.Contains(nameof(IOException), StringComparison.Ordinal));
        Assert.DoesNotContain(rig.LogLines, l => l.Contains(message, StringComparison.Ordinal));
    }

    [Fact]
    public void Validate_NeverLogsSecretSignatureOrBody()
    {
        var rig = new WebhookRig();
        const string marker = "private-body-marker-text";
        var body = WebhookRig.Payload($",\"note\":\"{marker}\"");
        var context = WebhookRig.Signed(body);
        var signature = context.Request.Headers[GitHubSignatureWebhookAuthenticator.SignatureHeader].ToString();

        rig.Validate(context);
        rig.Validate(WebhookRig.Signed(body));
        rig.Validate(WebhookRig.Signed(body, OtherSecret, Guid.NewGuid()));
        rig.Validate(WebhookRig.Signed(new string('a', Cap + 1)));

        Assert.NotEmpty(rig.LogLines);
        Assert.DoesNotContain(rig.LogLines, l => l.Contains(WebhookRig.Secret, StringComparison.Ordinal));
        Assert.DoesNotContain(rig.LogLines, l => l.Contains(signature[7..], StringComparison.Ordinal));
        Assert.DoesNotContain(rig.LogLines, l => l.Contains(marker, StringComparison.Ordinal));
        Assert.DoesNotContain(rig.LogLines, l => l.Contains(OtherSecret, StringComparison.Ordinal));
    }

    private sealed class ThrowingSource(string message) : IConfigurationSource
    {
        public IConfigurationProvider Build(IConfigurationBuilder builder) => new Provider(message);

        private sealed class Provider(string message) : ConfigurationProvider
        {
            public override bool TryGet(string key, out string? value) => throw new InvalidOperationException(message);
        }
    }
}
