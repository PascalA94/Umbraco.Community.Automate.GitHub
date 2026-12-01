using System.ComponentModel;

namespace Umbraco.Community.Automate.GitHub.Actions;

/// <summary>What <c>community.github.repositoryDispatch</c> returns. Property names are permanent once released.</summary>
public sealed class RepositoryDispatchOutput
{
    [Description("Sent, Queued or Joined. Queued and Joined mean the event is sent once when the connection's window closes.")]
    public string Status { get; set; } = string.Empty;

    [Description("The same value for every request that is merged into one event. Not set when Status is Sent.")]
    public Guid? BatchId { get; set; }
}
