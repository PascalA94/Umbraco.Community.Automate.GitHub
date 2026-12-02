// credential-helper-contract: 1.0.3
global using Umbraco.Community.Automate.GitHub.Credentials;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Umbraco.Automate.Core.Configuration;
using Umbraco.Cms.Core.Notifications;
using Xunit.Abstractions;

namespace CredentialHelperContract;

// The only test file a consumer package writes (contract section 5.3). The global using supplies the
// namespace of the package's store to the verbatim suites.
public sealed class GitHubCredentialStoreContractTests : CredentialStoreContractTests<GitHubCredentialPart>
{
    protected override string Prefix => GitHubCredentialStore.Prefix;

    protected override string Namespace => "Umbraco.Community.Automate.GitHub.Credentials";

    protected override string StoreClassName => "GitHubCredentialStore";

    protected override string PartEnumName => "GitHubCredentialPart";

    // Contract section 4 item 11 (C31): every package type outside the store file that is handed configuration,
    // fetches it, or names a parent of the credential section, with the reason it cannot read that section.
    protected override IReadOnlyDictionary<string, string> PinnedConfigurationReaders { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Umbraco.Community.Automate.GitHub.Configuration.GitHubComposer"] =
            "Compose binds GitHubOptions from Umbraco:Automate:GitHub (a parent of the credential section); GitHubOptions has no catch-all member, so the Credentials child binds to nothing.",
        ["Umbraco.Community.Automate.GitHub.Credentials.GitHubCredentialSourceCheck"] =
            "Test connection's committed-file warning. It applies the store's allow-list guard and name rule before it builds the key, asks providers only which one holds the store-built key, and returns a file name, never a value.",
    };

    // GitHubOptions is bound from Umbraco:Automate:GitHub, a parent of the credential section, so it must have no catch-all member.
    protected override IReadOnlyList<Type> ParentSectionBoundTypes { get; } = [typeof(Umbraco.Community.Automate.GitHub.Configuration.GitHubOptions)];

    protected override IReadOnlyDictionary<string, string> PinnedKeyForCallers { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Umbraco.Community.Automate.GitHub.Credentials.GitHubCredentialSourceCheck"] =
            "Builds the key to find which provider holds it, only after the guard and name rule passed through the store; the value is discarded and only a file name is returned.",
        ["Umbraco.Community.Automate.GitHub.Webhooks.GitHubSignatureWebhookAuthenticator"] =
            "Names the key in the 'secret shorter than 32 characters' warning, only after TryGet succeeded for the same name; the key goes into a log message and is never used to read configuration.",
    };

    internal override ICredentialStore<GitHubCredentialPart> CreateStore(IConfiguration configuration, IOptionsMonitor<AutomateOptions> options, IOptions<AutomateOptions> startupOptions) =>
        new GitHubCredentialStore(configuration, options, startupOptions);

    internal override object CreateStartupCheck(ICredentialStore<GitHubCredentialPart> store, ILoggerFactory loggerFactory) =>
        new GitHubCredentialStoreStartupCheck((GitHubCredentialStore)store, loggerFactory.CreateLogger<GitHubCredentialStoreStartupCheck>());

    internal override Task RunStartupCheck(object check)
    {
        ((GitHubCredentialStoreStartupCheck)check).Handle(new UmbracoApplicationStartedNotification(false));
        return Task.CompletedTask;
    }
}

public sealed class GitHubCredentialStoreIsolationTests(ITestOutputHelper output) : CredentialIsolationContractTests<GitHubCredentialPart>(output)
{
    protected override string Prefix => GitHubCredentialStore.Prefix;

    protected override GitHubCredentialPart SamplePart => GitHubCredentialPart.Token;

    internal override ICredentialStore<GitHubCredentialPart> CreateStore(IConfiguration configuration, IOptionsMonitor<AutomateOptions> options, IOptions<AutomateOptions> startupOptions) =>
        new GitHubCredentialStore(configuration, options, startupOptions);
}
