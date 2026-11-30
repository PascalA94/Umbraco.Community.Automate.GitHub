using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using NSubstitute;
using Umbraco.Automate.Core.Actions;
using Umbraco.Automate.Core.Connections;
using Umbraco.Automate.Core.Settings;
using Umbraco.Community.Automate.GitHub.Client;
using Umbraco.Community.Automate.GitHub.Coalescing;
using Umbraco.Community.Automate.GitHub.Connection;

namespace Umbraco.Community.Automate.GitHub.Tests;

/// <summary>
/// Runs an action the way Automate does: settings on an <see cref="ActionContext"/>, a configured connection with a
/// stable ID, and the package's real client and dispatcher over a recording handler and a fake clock.
/// </summary>
internal sealed class ActionRig
{
    public ActionRig(RecordingHandler? handler = null, Dictionary<string, string?>? config = null)
    {
        Client = new ClientRig(handler ?? new RecordingHandler((_, _) => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NoContent))), config);
        DispatcherLogger = new FakeLogger<CoalescingDispatcher>();
        Dispatcher = new CoalescingDispatcher(Client.Time, DispatcherLogger);
        var services = new ServiceCollection();
        services.AddSingleton<IGitHubClient>(Client.Client());
        services.AddSingleton(Dispatcher);
        services.AddSingleton(Microsoft.Extensions.Options.Options.Create(Client.Options));
        Provider = services.BuildServiceProvider();
    }

    /// <summary>Replaces the service provider with one built from <paramref name="services"/> plus the dispatcher and options.</summary>
    public void UseServices(IServiceCollection services)
    {
        services.AddSingleton(Dispatcher);
        services.AddSingleton(Microsoft.Extensions.Options.Options.Create(Client.Options));
        Provider = services.BuildServiceProvider();
    }

    public ClientRig Client { get; }
    public FakeLogger<CoalescingDispatcher> DispatcherLogger { get; }
    public CoalescingDispatcher Dispatcher { get; }
    public IServiceProvider Provider { get; private set; }
    public Guid ConnectionId { get; set; } = Guid.Parse("22222222-2222-2222-2222-222222222222");
    public GitHubConnectionSettings Connection { get; set; } = new() { CredentialName = ClientRig.Credential, CoalesceSeconds = 0 };
    public ActionContext? LastContext { get; private set; }
    public ActionInfrastructure Infrastructure { get; } = new(Substitute.For<IEditableModelResolver>());
    public IServiceScopeFactory Scopes => Provider.GetRequiredService<IServiceScopeFactory>();
    public RecordingHandler Handler => Client.Handler;

    public Task<ActionResult> RunAsync(IAction action, object settings, bool noConnection = false)
    {
        var connection = new Umbraco.Automate.Core.Connections.Connection { Id = ConnectionId, Alias = "c", Name = "c", Type = "t" };
        var configured = (ConfiguredConnection)Activator.CreateInstance(
            typeof(ConfiguredConnection),
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
            binder: null,
            args: [connection, Substitute.For<IConnectionType>(), Connection],
            culture: null)!;
        LastContext = new ActionContext
        {
            AutomationId = Guid.NewGuid(),
            RunId = Guid.NewGuid(),
            StepId = Guid.NewGuid(),
            ActionAlias = action.Alias,
            Settings = settings,
            Action = action,
            Connection = noConnection ? null : configured,
            BindingData = new Dictionary<string, object?>(),
        };
        return action.ExecuteAsync(LastContext, CancellationToken.None);
    }

    public IEnumerable<string> LogMessages => LastContext?.LogEntries.Select(e => e.Message) ?? [];
}
