using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Umbraco.Automate.Core.Actions;
using Umbraco.Community.Automate.GitHub.Configuration;
using Umbraco.Community.Automate.GitHub.Credentials;

namespace Umbraco.Community.Automate.GitHub.Client;

/// <summary>
/// Talks to <c>https://api.github.com</c>. The only class that reads a credential value: the token is fetched, used and
/// dropped, and appears in no message, log line, output or exception.
/// </summary>
internal sealed partial class GitHubClient(
    GitHubCredentialStore store,
    IHttpClientFactory factory,
    IOptions<GitHubOptions> options,
    TimeProvider time,
    ILogger<GitHubClient> logger) : IGitHubClient
{
    /// <summary>
    /// Sent as <c>X-GitHub-Api-Version</c> on every request, never "latest", so frozen output shapes cannot drift (design C9).
    /// 2026-03-10 is the version whose workflow dispatch answers with the run id (spikes.md, S2).
    /// </summary>
    public const string ApiVersion = "2026-03-10";

    private const string Host = "https://api.github.com";
    private const int MaxTitle = 256;
    private const int MaxBodyChars = 65_536;

    [GeneratedRegex(@"^[0-9a-f]{40}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 250)]
    private static partial Regex Sha();

    private static readonly HashSet<string> RunStatuses = ["queued", "in_progress", "completed", "waiting", "requested", "pending"];

    private static readonly HashSet<string> RunConclusions = ["success", "failure", "cancelled", "skipped", "timed_out", "neutral", "action_required", "stale", "startup_failure"];

    public async Task<DispatchResult> DispatchWorkflowAsync(string credentialName, RepositoryRef repo, string workflow, string gitRef, IReadOnlyDictionary<string, string> inputs, CancellationToken cancellationToken)
    {
        var token = Resolve(credentialName, repo);
        InputRules.WorkflowDispatch(workflow, gitRef, inputs, options.Value);

        var body = new Dictionary<string, object> { ["ref"] = gitRef };
        if (inputs.Count > 0)
        {
            body["inputs"] = inputs;
        }

        var json = JsonSerializer.Serialize(body);

        var response = await SendJsonAsync(HttpMethod.Post, $"/repos/{repo}/actions/workflows/{workflow}/dispatches", token, json, "dispatch-workflow", cancellationToken);
        if (response.Status == System.Net.HttpStatusCode.OK && TryParse(response.Body, out var root))
        {
            using (root)
            {
                long? id = root.RootElement.ValueKind == JsonValueKind.Object && root.RootElement.TryGetProperty("workflow_run_id", out var run) && run.TryGetInt64(out var value) && value > 0 ? value : null;
                return new DispatchResult(id, SafeUrl(root, "html_url", repo));
            }
        }

        return new DispatchResult(null, null);
    }

    public async Task RepositoryDispatchAsync(string credentialName, RepositoryRef repo, string eventType, string clientPayloadJson, CancellationToken cancellationToken)
    {
        var token = Resolve(credentialName, repo);
        using var payload = InputRules.RepositoryDispatch(eventType, clientPayloadJson, options.Value);
        var json = JsonSerializer.Serialize(new Dictionary<string, object> { ["event_type"] = eventType, ["client_payload"] = payload.RootElement });
        await SendJsonAsync(HttpMethod.Post, $"/repos/{repo}/dispatches", token, json, "repository-dispatch", cancellationToken);
    }

    public async Task<IssueResult> CreateIssueAsync(string credentialName, RepositoryRef repo, string title, string? body, IReadOnlyList<string> labels, IReadOnlyList<string> assignees, CancellationToken cancellationToken)
    {
        var token = Resolve(credentialName, repo);
        Require(!string.IsNullOrWhiteSpace(title) && title.Length <= MaxTitle, $"The title is required and at most {MaxTitle} characters.");
        Require((body?.Length ?? 0) <= MaxBodyChars, "The body is too long.");
        Require(labels.Count <= 20 && labels.All(l => !string.IsNullOrWhiteSpace(l) && l.Length <= 50), "Use at most 20 labels of up to 50 characters.");
        Require(assignees.Count <= 10 && assignees.All(RepositoryRef.IsValidOwner), "Use at most 10 assignees, each a GitHub user name.");

        var payload = new Dictionary<string, object> { ["title"] = title.Trim() };
        if (!string.IsNullOrEmpty(body))
        {
            payload["body"] = body;
        }

        if (labels.Count > 0)
        {
            payload["labels"] = labels;
        }

        if (assignees.Count > 0)
        {
            payload["assignees"] = assignees;
        }

        var response = await SendJsonAsync(HttpMethod.Post, $"/repos/{repo}/issues", token, JsonSerializer.Serialize(payload), "create-issue", cancellationToken);
        Require(TryParse(response.Body, out var root), "GitHub's answer was not understood.", StepRunErrorCategory.InvalidResponse);
        using (root)
        {
            if (root.RootElement.ValueKind != JsonValueKind.Object || !root.RootElement.TryGetProperty("number", out var number) || !number.TryGetInt32(out var n) || n <= 0)
            {
                throw new GitHubException(StepRunErrorCategory.InvalidResponse, "GitHub's answer was not understood.");
            }

            return new IssueResult(n, SafeUrl(root, "html_url", repo));
        }
    }

    public async Task<CommentResult> AddCommentAsync(string credentialName, RepositoryRef repo, int issueNumber, string body, CancellationToken cancellationToken)
    {
        var token = Resolve(credentialName, repo);
        Require(issueNumber > 0, "The issue number must be a positive number.");
        Require(!string.IsNullOrWhiteSpace(body) && body.Length <= MaxBodyChars, "The comment is required and must not be too long.");

        var response = await SendJsonAsync(HttpMethod.Post, $"/repos/{repo}/issues/{issueNumber}/comments", token, JsonSerializer.Serialize(new { body }), "add-comment", cancellationToken);
        Require(TryParse(response.Body, out var root), "GitHub's answer was not understood.", StepRunErrorCategory.InvalidResponse);
        using (root)
        {
            if (root.RootElement.ValueKind != JsonValueKind.Object || !root.RootElement.TryGetProperty("id", out var id) || !id.TryGetInt64(out var value))
            {
                throw new GitHubException(StepRunErrorCategory.InvalidResponse, "GitHub's answer was not understood.");
            }

            return new CommentResult(value, SafeUrl(root, "html_url", repo));
        }
    }

    public async Task<FileResult> PutFileAsync(string credentialName, RepositoryRef repo, string path, string branch, string content, string commitMessage, bool overwrite, CancellationToken cancellationToken)
    {
        var token = Resolve(credentialName, repo);
        Require(PathRules.TryNormalise(path, out var normalised), "The file path must be plain segments separated by slashes, with no dots-only, .git or empty segments.");
        Require(PathRules.IsSafeRef(branch), "The branch must be a plain branch name.");
        var bytes = Encoding.UTF8.GetBytes(content ?? string.Empty);
        Require(bytes.Length <= options.Value.MaxFileBytes, $"The file is larger than the {options.Value.MaxFileBytes} byte limit.");
        Require(!string.IsNullOrWhiteSpace(commitMessage) && commitMessage.Length <= 1000, "The commit message is required and at most 1000 characters.");

        var branches = ReadOptionalList(credentialName, GitHubCredentialPart.AllowedBranches);
        if (branches.Count > 0 && !branches.Contains(branch, StringComparer.Ordinal))
        {
            throw new GitHubException(StepRunErrorCategory.ConfigurationError, "This credential does not allow writing to that branch.");
        }

        var prefixes = ReadOptionalList(credentialName, GitHubCredentialPart.AllowedPathPrefixes);
        if (prefixes.Count > 0 && !prefixes.Any(prefix => normalised.StartsWith(prefix.Trim('/') + "/", StringComparison.Ordinal)))
        {
            throw new GitHubException(StepRunErrorCategory.ConfigurationError, "This credential does not allow writing to that path.");
        }

        var url = $"/repos/{repo}/contents/{string.Join('/', normalised.Split('/').Select(Uri.EscapeDataString))}";
        string? sha = null;
        if (overwrite)
        {
            var existing = await SendAsync(HttpMethod.Get, $"{url}?ref={Uri.EscapeDataString(branch)}", token, null, "get-file", cancellationToken, allowNotFound: true);
            if (existing.IsSuccess)
            {
                // The file exists, so a PUT without its sha is certain to fail with a misleading message: stop here instead.
                Require(TryReadSha(existing.Body, out sha), "GitHub's answer about the existing file was not understood. The path may be a folder.", StepRunErrorCategory.InvalidResponse);
            }
        }

        var payload = new Dictionary<string, object> { ["message"] = commitMessage, ["content"] = Convert.ToBase64String(bytes), ["branch"] = branch };
        if (sha is not null)
        {
            payload["sha"] = sha;
        }

        var response = await SendJsonAsync(HttpMethod.Put, url, token, JsonSerializer.Serialize(payload), "put-file", cancellationToken);
        if (!TryParse(response.Body, out var root))
        {
            return new FileResult(null, null);
        }

        using (root)
        {
            string? commit = null;
            if (root.RootElement.ValueKind == JsonValueKind.Object
                && root.RootElement.TryGetProperty("commit", out var c)
                && c.ValueKind == JsonValueKind.Object
                && c.TryGetProperty("sha", out var commitSha)
                && commitSha.GetString() is { } shaText
                && Sha().IsMatch(shaText))
            {
                commit = shaText;
            }

            string? fileUrl = null;
            if (root.RootElement.ValueKind == JsonValueKind.Object && root.RootElement.TryGetProperty("content", out var file) && file.ValueKind == JsonValueKind.Object)
            {
                fileUrl = SafeUrlOf(file, "html_url", repo);
            }

            return new FileResult(commit, fileUrl);
        }
    }

    public async Task<RunResult> GetWorkflowRunAsync(string credentialName, RepositoryRef repo, long runId, CancellationToken cancellationToken)
    {
        var token = Resolve(credentialName, repo);
        Require(runId > 0, "The run id must be a positive number.");

        var response = await SendAsync(HttpMethod.Get, $"/repos/{repo}/actions/runs/{runId}", token, null, "get-run", cancellationToken);
        Require(TryParse(response.Body, out var root), "GitHub's answer was not understood.", StepRunErrorCategory.InvalidResponse);
        using (root)
        {
            var status = Word(root, "status", RunStatuses) ?? "unknown";
            return new RunResult(status, Word(root, "conclusion", RunConclusions), SafeUrl(root, "html_url", repo));
        }
    }

    public async Task<int> CheckConnectionAsync(string credentialName, CancellationToken cancellationToken)
    {
        if (!store.TryGet(credentialName, GitHubCredentialPart.AllowedRepositories, out var allowedText, out var listError))
        {
            throw new GitHubException(StepRunErrorCategory.ConfigurationError, listError ?? "The credential could not be read.");
        }

        var allowed = AllowedRepositoryGuard.ParseList(allowedText);
        if (allowed.Count == 0)
        {
            throw new GitHubException(StepRunErrorCategory.ConfigurationError, "The credential has no allowed repositories. Set AllowedRepositories to a comma-separated list of owner/name.");
        }

        var token = Resolve(credentialName, allowed[0]);
        await SendAsync(HttpMethod.Get, $"/repos/{allowed[0]}", token, null, "check-connection", cancellationToken);
        return allowed.Count;
    }

    public void Preflight(string credentialName, RepositoryRef repo) => Resolve(credentialName, repo);

    /// <summary>Reads the token and the allow-list for the credential, then checks the repository. Nothing else may read either.</summary>
    private string Resolve(string credentialName, RepositoryRef repo)
    {
        if (!store.TryGet(credentialName, GitHubCredentialPart.AllowedRepositories, out var allowedText, out var listError))
        {
            throw new GitHubException(StepRunErrorCategory.ConfigurationError, listError ?? "The credential could not be read.");
        }

        AllowedRepositoryGuard.Check(AllowedRepositoryGuard.ParseList(allowedText), repo);

        if (!store.TryGet(credentialName, GitHubCredentialPart.Token, out var token, out var tokenError) || string.IsNullOrEmpty(token))
        {
            throw new GitHubException(StepRunErrorCategory.ConfigurationError, Scrubber.Scrub(tokenError ?? "The credential has no token.", token));
        }

        // A pasted or file-mounted secret often ends in a newline. Trim it, and refuse anything else that is not a plain
        // token, so a bad value is a clear configuration error and never a raw exception from the header code.
        token = token.Trim();
        if (!token.All(c => c > ' ' && c < 127))
        {
            throw new GitHubException(StepRunErrorCategory.ConfigurationError, "The configured token contains a space, a line break or a character that is not plain ASCII.");
        }

        return token;
    }

    /// <summary>Reads an optional comma-separated credential setting. Unset gives an empty list, meaning no extra limit.</summary>
    private IReadOnlyList<string> ReadOptionalList(string credentialName, GitHubCredentialPart part) =>
        store.TryGet(credentialName, part, out var text, out _) && !string.IsNullOrWhiteSpace(text)
            ? text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            : [];

    private Task<GitHubResponse> SendJsonAsync(HttpMethod method, string path, string token, string json, string operation, CancellationToken cancellationToken) =>
        SendAsync(method, path, token, json, operation, cancellationToken);

    private async Task<GitHubResponse> SendAsync(HttpMethod method, string path, string token, string? json, string operation, CancellationToken cancellationToken, bool allowNotFound = false)
    {
        using var request = new HttpRequestMessage(method, Host + path);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", ApiVersion);
        request.Headers.UserAgent.ParseAdd("Umbraco.Community.Automate.GitHub");
        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        var response = await GitHubHttp.SendAsync(factory, time, options.Value.TimeoutSeconds, request, cancellationToken);
        if (response.IsSuccess || (allowNotFound && response.Status == System.Net.HttpStatusCode.NotFound))
        {
            logger.LogInformation("GitHub {Operation} finished with status {StatusCode}", operation, (int)response.Status);
            return response;
        }

        var (category, message) = GitHubErrors.Classify(response);
        logger.LogWarning("GitHub {Operation} failed: {Category}, status {StatusCode}", operation, category, (int)response.Status);
        throw new GitHubException(category, Scrubber.Scrub(message, token));
    }

    private static void Require(bool ok, string message, StepRunErrorCategory category = StepRunErrorCategory.Validation)
    {
        if (!ok)
        {
            throw new GitHubException(category, message);
        }
    }

    private static bool TryReadSha(string? json, out string? sha)
    {
        sha = null;
        if (!TryParse(json, out var document))
        {
            return false;
        }

        using (document)
        {
            if (document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("sha", out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { } text && Sha().IsMatch(text))
            {
                sha = text;
            }
        }

        return sha is not null;
    }

    private static bool TryParse(string? json, out JsonDocument document)
    {
        document = null!;
        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            document = JsonDocument.Parse(json);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Takes a string property only when it is one of the known words, so a hostile answer cannot put text into step output.</summary>
    private static string? Word(JsonDocument root, string name, HashSet<string> known) =>
        root.RootElement.ValueKind == JsonValueKind.Object && root.RootElement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { } text && known.Contains(text)
            ? text
            : null;

    private static string? SafeUrl(JsonDocument root, string name, RepositoryRef repo) => root.RootElement.ValueKind == JsonValueKind.Object ? SafeUrlOf(root.RootElement, name, repo) : null;

    /// <summary>
    /// Takes a URL only when it is a plain https address on github.com (no user info, no port) inside the repository the
    /// request was for, so a hostile or odd answer cannot put another address into step output.
    /// </summary>
    private static string? SafeUrlOf(JsonElement element, string name, RepositoryRef repo)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String || value.GetString() is not { Length: > 0 and <= 512 } text)
        {
            return null;
        }

        return text.All(c => c > ' ' && c < 127)
            && Uri.TryCreate(text, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps
            && uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
            && string.IsNullOrEmpty(uri.UserInfo)
            && uri.IsDefaultPort
            && uri.AbsolutePath.StartsWith($"/{repo}/", StringComparison.OrdinalIgnoreCase)
            ? uri.AbsoluteUri
            : null;
    }
}
