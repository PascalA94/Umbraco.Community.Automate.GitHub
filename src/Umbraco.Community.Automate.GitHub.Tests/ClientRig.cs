using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Umbraco.Automate.Core.Configuration;
using Umbraco.Community.Automate.GitHub.Client;
using Umbraco.Community.Automate.GitHub.Configuration;
using Umbraco.Community.Automate.GitHub.Credentials;

namespace Umbraco.Community.Automate.GitHub.Tests;

/// <summary>Records every request the client makes and answers from a script. Never touches the network.</summary>
internal sealed class RecordingHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>? respond = null) : HttpMessageHandler
{
    public List<RecordedRequest> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add(new RecordedRequest(
            request.Method,
            request.RequestUri!,
            request.Headers.Authorization?.ToString(),
            request.Headers.TryGetValues("X-GitHub-Api-Version", out var version) ? string.Join(',', version) : null,
            request.Headers.Accept.ToString(),
            body));
        return respond is null ? new HttpResponseMessage(HttpStatusCode.OK) : await respond(request, cancellationToken);
    }

    public static HttpResponseMessage Json(HttpStatusCode code, string json) =>
        new(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}

internal sealed record RecordedRequest(HttpMethod Method, Uri Uri, string? Authorization, string? ApiVersion, string Accept, string? Body);

/// <summary>A real credential store over in-memory config, a recording HTTP client and a fake clock and log.</summary>
internal sealed class ClientRig
{
    // Fake values: the sentinel proves the token leaks into no message, log line or output.
    public const string Token = "github_pat_SENTINELTOKEN0123456789"; // gitleaks:allow
    public const string Credential = "sandbox";
    public const string Allowed = "PascalA94/sandbox,other/repo";

    public ClientRig(RecordingHandler handler, Dictionary<string, string?>? config = null, GitHubOptions? options = null)
    {
        Handler = handler;
        Options = options ?? new GitHubOptions();
        var values = config ?? new Dictionary<string, string?>
        {
            [$"{GitHubCredentialStore.Prefix}:{Credential}:Token"] = Token,
            [$"{GitHubCredentialStore.Prefix}:{Credential}:AllowedRepositories"] = Allowed,
        };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var automate = Substitute.For<IOptionsMonitor<AutomateOptions>>();
        automate.CurrentValue.Returns(new AutomateOptions());
        Store = new GitHubCredentialStore(configuration, automate, Microsoft.Extensions.Options.Options.Create(new AutomateOptions()));
        Factory = Substitute.For<IHttpClientFactory>();
        Factory.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(handler, disposeHandler: false));
        Time = new FakeTimeProvider();
        Logger = new FakeLogger<GitHubClient>();
    }

    public RecordingHandler Handler { get; }
    public GitHubOptions Options { get; }
    public GitHubCredentialStore Store { get; }
    public IHttpClientFactory Factory { get; }
    public FakeTimeProvider Time { get; }
    public FakeLogger<GitHubClient> Logger { get; }

    public GitHubClient Client() => new(Store, Factory, Microsoft.Extensions.Options.Options.Create(Options), Time, Logger);

    public static RepositoryRef Repo => RepositoryRef.TryParse("PascalA94/sandbox", out var r) ? r : throw new InvalidOperationException();

    public IEnumerable<string> AllLogText() => Logger.Collector.GetSnapshot()
        .Select(r => r.Message + " " + string.Join(' ', r.StructuredState?.Select(p => p.Value) ?? []));
}
