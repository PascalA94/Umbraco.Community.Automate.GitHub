namespace Umbraco.Community.Automate.GitHub.Configuration;

/// <summary>
/// Optional settings bound from <c>Umbraco:Automate:GitHub</c>. Everything else is on the connection.
/// </summary>
/// <remarks>
/// Deliberately has no member for the <c>Credentials</c> section and no catch-all member: a credential bound into an
/// options object could be dumped by diagnostics. Only the credential store reads that section (contract C31).
/// </remarks>
public sealed class GitHubOptions
{
    private int _timeoutSeconds = 15;
    private int _maxFileBytes = 1_048_576;
    private int _maxDispatchInputs = 25;
    private int _maxPayloadBytes = 65_536;
    private int _dedupeWindowMinutes = 10;

    /// <summary>The outbound request timeout in seconds. Values below 1 are raised to 1.</summary>
    public int TimeoutSeconds { get => _timeoutSeconds; set => _timeoutSeconds = Math.Max(1, value); }

    /// <summary>The largest file content, in bytes, the create-or-update-file action sends. Values below 1 are raised to 1.</summary>
    public int MaxFileBytes { get => _maxFileBytes; set => _maxFileBytes = Math.Max(1, value); }

    /// <summary>The most workflow inputs one dispatch carries (GitHub allows 25). Values below 1 are raised to 1.</summary>
    public int MaxDispatchInputs { get => _maxDispatchInputs; set => _maxDispatchInputs = Math.Max(1, value); }

    /// <summary>The largest repository-dispatch client payload, in bytes. Values below 1 are raised to 1.</summary>
    public int MaxPayloadBytes { get => _maxPayloadBytes; set => _maxPayloadBytes = Math.Max(1, value); }

    /// <summary>How long a dedupe key suppresses a repeat issue or comment, in minutes. Values below 1 are raised to 1.</summary>
    public int DedupeWindowMinutes { get => _dedupeWindowMinutes; set => _dedupeWindowMinutes = Math.Max(1, value); }
}
