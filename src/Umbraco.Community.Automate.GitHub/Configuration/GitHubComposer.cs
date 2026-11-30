using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Umbraco.Cms.Core.Composing;
using Umbraco.Cms.Core.DependencyInjection;
using Umbraco.Cms.Core.Notifications;
using Umbraco.Community.Automate.GitHub.Credentials;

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

        // The check only logs, and a missing handler fails silently (contract 1.1), so a test pins this line.
        builder.AddNotificationHandler<UmbracoApplicationStartedNotification, GitHubCredentialStoreStartupCheck>();
    }
}
