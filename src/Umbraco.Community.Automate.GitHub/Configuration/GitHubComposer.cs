using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Umbraco.Automate.Core.Notifications;
using Umbraco.Automate.Extensions;
using Umbraco.Cms.Core.Composing;
using Umbraco.Cms.Core.DependencyInjection;
using Umbraco.Cms.Core.Notifications;
using Umbraco.Community.Automate.GitHub.Client;
using Umbraco.Community.Automate.GitHub.Coalescing;
using Umbraco.Community.Automate.GitHub.Connection;
using Umbraco.Community.Automate.GitHub.Credentials;
using Umbraco.Community.Automate.GitHub.Dedupe;
using Umbraco.Community.Automate.GitHub.Webhooks;

namespace Umbraco.Community.Automate.GitHub.Configuration;

/// <summary>The package's only composer. Services, handlers and options are registered here as later tasks add them.</summary>
public sealed class GitHubComposer : IComposer
{
    /// <summary>The configuration section the options bind from. Its <c>Credentials</c> child is read only by the store.</summary>
    internal const string ConfigurationSection = "Umbraco:Automate:GitHub";

    /// <inheritdoc />
    public void Compose(IUmbracoBuilder builder)
    {
        // Singleton is safe (pitfall P2): the store holds only singletons and no state of its own.
        builder.Services.AddSingleton<GitHubCredentialStore>();

        // GitHubOptions has no Credentials member, so binding the whole section cannot pull a credential in.
        builder.Services.Configure<GitHubOptions>(builder.Config.GetSection(ConfigurationSection));

        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<GitHubCredentialSourceCheck>();

        // Stateless, so a singleton is safe (pitfall P2). It uses Automate's own non-redirecting client.
        builder.Services.AddSingleton<IGitHubClient, GitHubClient>();

        // In-memory, best-effort dedupe (design C6); one instance, state in an instance field (pitfall P2).
        builder.Services.AddSingleton<DedupeCache>();

        // One instance, held in an instance field (pitfall P2), registered twice so the hosted service flushes the same pending batches.
        builder.Services.AddSingleton<CoalescingDispatcher>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<CoalescingDispatcher>());

        // One instance, state in instance fields (pitfall P2): the lock inside only makes check-and-add atomic if every request shares it.
        builder.Services.AddSingleton<WebhookReplayGuard>();

        // Authenticators are not attribute-discovered, unlike actions and connection types.
        builder.AutomateWebhookAuthenticators().Add<GitHubSignatureWebhookAuthenticator>();

        // Without this handler an admin could save a pasted token as the credential name.
        builder.AddNotificationHandler<ConnectionSavingNotification, CredentialNameSavingHandler>();

        // The check only logs, and a missing handler fails silently (contract 1.1), so a test pins this line.
        builder.AddNotificationHandler<UmbracoApplicationStartedNotification, GitHubCredentialStoreStartupCheck>();
    }
}
