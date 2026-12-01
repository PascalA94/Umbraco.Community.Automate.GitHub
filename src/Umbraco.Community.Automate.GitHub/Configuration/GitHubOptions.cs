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
    private int _maxPayloadBytes = 65_535;
    private int _dedupeWindowMinutes = 10;

    /// <summary>The outbound request timeout in seconds. Values are kept between 1 and 300.</summary>
    public int TimeoutSeconds { get => _timeoutSeconds; set => _timeoutSeconds = Math.Clamp(value, 1, 300); }

    /// <summary>The largest file content, in bytes, the create-or-update-file action sends. Values are kept between 1 and 10 MB.</summary>
    public int MaxFileBytes { get => _maxFileBytes; set => _maxFileBytes = Math.Clamp(value, 1, 10_485_760); }

    /// <summary>The most workflow inputs one dispatch carries (GitHub allows 25). Values are kept between 1 and 25.</summary>
    public int MaxDispatchInputs { get => _maxDispatchInputs; set => _maxDispatchInputs = Math.Clamp(value, 1, 25); }

    /// <summary>The largest repository-dispatch client payload, in bytes. Values are kept between 1 and 65,535 (GitHub's limit).</summary>
    public int MaxPayloadBytes { get => _maxPayloadBytes; set => _maxPayloadBytes = Math.Clamp(value, 1, 65_535); }

    /// <summary>How long a dedupe key suppresses a repeat issue or comment, in minutes. Values are kept between 1 and 1,440.</summary>
    public int DedupeWindowMinutes { get => _dedupeWindowMinutes; set => _dedupeWindowMinutes = Math.Clamp(value, 1, 1_440); }
}
