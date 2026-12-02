using System.Security.Cryptography;
using System.Text;
using CredentialHelperContract;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;
using Microsoft.Extensions.Time.Testing;
using Umbraco.Automate.Core.Configuration;
using Umbraco.Automate.Core.Triggers.Webhooks;
using Umbraco.Community.Automate.GitHub.Configuration;
using Umbraco.Community.Automate.GitHub.Webhooks;

namespace Umbraco.Community.Automate.GitHub.Tests.Webhooks;

/// <summary>
/// Composes the real authenticator through <see cref="GitHubComposer"/> with an in-memory credential and a fake clock,
/// and builds webhook requests the way Automate's endpoint hands them over (raw body read as text, <c>Body</c> set).
/// </summary>
internal sealed class WebhookRig
{
    public const string CredentialName = "sbxwh";

    // Fixture-only test secret, 36 characters.
    public const string Secret = "test-only-webhook-secret-0123456789a"; // gitleaks:allow

    public static readonly Guid AutomationId = Guid.Parse("7b65ac38-92bb-441e-8cbb-3d58326f6bd8");

    public static readonly Guid DeliveryId = Guid.Parse("72d3162e-cc78-11e3-81ab-4c9367dc0958");

    public WebhookRig(string? secret = Secret, Action<IServiceCollection>? services = null)
    {
        Time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 9, 30, 0, TimeSpan.Zero));
        Config = new MemoryConfigurationSource { InitialData = new Dictionary<string, string?> { [SecretKey] = secret } };
        IConfiguration configuration = new ConfigurationBuilder().Add(Config).Build();

        var collection = new ServiceCollection();
        collection.AddSingleton(configuration);
        collection.AddLogging(l => l.SetMinimumLevel(LogLevel.Trace).AddFakeLogging());
        collection.AddOptions<AutomateOptions>();
        collection.AddSingleton<TimeProvider>(Time);
        services?.Invoke(collection);

        Services = collection;
        var builder = AutomateRegistration.CreateBuilder(collection, configuration);
        new GitHubComposer().Compose(builder);

        // Collection builders (the authenticator collection) only register their services when the builder is built.
        builder.Build();
        Provider = collection.BuildServiceProvider();
        Authenticator = ActivatorUtilities.CreateInstance<GitHubSignatureWebhookAuthenticator>(Provider);
    }

    public static string SecretKey => $"{GitHubCredentialStore.Prefix}:{CredentialName}:WebhookSecret";

    public IServiceCollection Services { get; }

    public FakeTimeProvider Time { get; }

    public MemoryConfigurationSource Config { get; }

    public IServiceProvider Provider { get; }

    public IWebhookAuthenticator Authenticator { get; }

    /// <summary>Every captured log line, with its level and category, and any exception in full.</summary>
    public IReadOnlyList<string> LogLines => Provider.GetRequiredService<FakeLogCollector>().GetSnapshot()
        .Select(r => $"{r.Level} {r.Category}: {r.Message}" + (r.Exception is null ? string.Empty : Environment.NewLine + r.Exception))
        .ToList();

    public static GitHubSignatureSettings Settings(string? name = CredentialName) => new() { CredentialName = name! };

    public static string Sign(byte[] body, string secret = Secret) =>
        "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body));

    /// <summary>
    /// The context Automate's endpoint builds with RequiresBody true: it has read the body with a StreamReader
    /// (which drops a BOM and replaces invalid UTF-8) and passes the text as Body.
    /// </summary>
    public static WebhookAuthenticationContext Request(
        byte[] body,
        string?[]? signatures,
        string?[]? deliveries = null,
        object? automationId = null,
        string? path = null,
        bool sendContentLength = true)
    {
        var http = new DefaultHttpContext();
        http.Request.Method = "POST";
        http.Request.Path = path ?? $"/automate/webhook/{AutomationId}";
        if (automationId is not null)
        {
            http.Request.RouteValues["automationId"] = automationId;
        }

        http.Request.ContentType = "application/json";
        if (sendContentLength)
        {
            http.Request.ContentLength = body.Length;
        }

        if (signatures is not null)
        {
            http.Request.Headers[GitHubSignatureWebhookAuthenticator.SignatureHeader] = new StringValues(signatures);
        }

        if (deliveries is not null)
        {
            http.Request.Headers[GitHubSignatureWebhookAuthenticator.DeliveryHeader] = new StringValues(deliveries);
        }

        using var reader = new StreamReader(new MemoryStream(body));
        return new WebhookAuthenticationContext { Request = http.Request, Body = reader.ReadToEnd() };
    }

    public static WebhookAuthenticationContext Signed(string body, string secret = Secret, Guid? delivery = null, object? automationId = null)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        return Request(bytes, [Sign(bytes, secret)], [(delivery ?? DeliveryId).ToString("D")], automationId ?? AutomationId.ToString());
    }

    public bool Validate(WebhookAuthenticationContext context, GitHubSignatureSettings? settings = null) =>
        Authenticator.Validate(context, settings ?? Settings());

    public void RotateSecret(string secret)
    {
        // The memory provider keeps its data across Reload(), so Set then Reload is a rotation.
        var root = (IConfigurationRoot)Provider.GetRequiredService<IConfiguration>();
        foreach (var p in root.Providers.OfType<MemoryConfigurationProvider>())
        {
            p.Set(SecretKey, secret);
        }

        root.Reload();
    }

    public static string Payload(string extra = "") => $"{{\"action\":\"published\",\"release\":{{\"tag_name\":\"v1.0.0\"}},\"repository\":{{\"full_name\":\"PascalA94/sandbox\"}}{extra}}}";
}
