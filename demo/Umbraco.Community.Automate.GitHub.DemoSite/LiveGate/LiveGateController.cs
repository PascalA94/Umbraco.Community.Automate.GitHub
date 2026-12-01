using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Umbraco.Automate.Core.Automations;
using Umbraco.Automate.Core.Connections;
using Umbraco.Automate.Core.Execution;
using Umbraco.Automate.Core.Runs;
using Umbraco.Automate.Core.Triggers;
using Umbraco.Automate.Core.Workspaces;
using Umbraco.Cms.Core.Models;
using Umbraco.Cms.Core.Models.Membership;
using Umbraco.Cms.Core.Services;

namespace Umbraco.Community.Automate.GitHub.DemoSite.LiveGate;

/// <summary>
/// Demo-only driver for the live gate (plan Task 12): creates a connection and one-step automations through Automate's
/// own services, runs them and reads the stored runs back. Compiled only with -p:DemoLive=true, Development environment
/// and loopback callers only, because it creates an admin-group API user. Never part of the package.
/// </summary>
[Route("demo/live")]
public sealed class LiveGateController(
    IUserService users,
    IWorkspaceService workspaces,
    IAutomationService automations,
    IAutomationExecutor executor,
    IAutomationRunService runs,
    IConnectionService connections,
    IConfiguration configuration,
    IWebHostEnvironment environment) : Controller
{
    private const string ApiEmail = "demo-live-api@example.test";
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };

    // Loopback alone is not enough: a page open in the developer's browser can send a simple cross-site POST to
    // localhost. The custom header forces a CORS preflight (this site allows none), and the Host and Origin checks block
    // DNS rebinding. Callers (curl) send: -H 'X-Demo-Live: 1'.
    private bool Allowed()
    {
        var request = HttpContext.Request;
        var origin = request.Headers.Origin.ToString();
        return environment.IsDevelopment()
            && System.Net.IPAddress.IsLoopback(HttpContext.Connection.RemoteIpAddress!)
            && request.Headers["X-Demo-Live"] == "1"
            && request.Host.Host is "localhost" or "127.0.0.1" or "[::1]"
            && (origin.Length == 0 || origin.StartsWith("https://localhost:", StringComparison.Ordinal));
    }

    /// <summary>Creates a community.github.token connection, runs Automate's own connection test and reports what leaked, never a credential.</summary>
    [HttpPost("connection")]
    public async Task<IActionResult> Connection([FromQuery] string credential, [FromQuery] int coalesce, [FromQuery] int wait, CancellationToken ct)
    {
        if (!Allowed())
        {
            return NotFound();
        }

        // The name goes into a configuration key, so it must be a plain name (the package's own rule: 1 to 32 lower-case letters or digits).
        if (!System.Text.RegularExpressions.Regex.IsMatch(credential ?? string.Empty, @"^[a-z0-9]{1,32}\z"))
        {
            return BadRequest("The credential must be 1 to 32 lower-case letters or digits.");
        }

        var created = await connections.CreateConnectionAsync(
            new Umbraco.Automate.Core.Connections.Connection
            {
                Alias = "github" + DateTime.UtcNow.Ticks,
                Name = "GitHub (" + credential + ")",
                Type = "community.github.token",
                Settings = new Dictionary<string, object> { ["credentialName"] = credential, ["coalesceSeconds"] = coalesce, ["maxWaitSeconds"] = wait <= 0 ? 300 : wait },
            },
            null,
            ct);
        var result = await connections.TestConnectionAsync(created.Id, ct);
        var stored = await connections.GetConnectionAsync(created.Id, ct);
        var storedJson = JsonSerializer.Serialize(stored?.Settings);

        var token = configuration[$"Umbraco:Automate:GitHub:Credentials:{credential}:Token"] ?? string.Empty;
        var dataDir = Path.Combine(environment.ContentRootPath, "umbraco", "Data");
        var dbHasToken = token.Length > 0 && Directory.EnumerateFiles(dataDir, "*", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}TEMP{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Any(f =>
            {
                // Shared read: the live SQLite files and Umbraco's own lock files are open while the site runs.
                using var stream = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
                return reader.ReadToEnd().Contains(token, StringComparison.Ordinal);
            });
        var message = $"{result.Status}: {result.Message}";
        return Json(new
        {
            connectionId = created.Id,
            validate = token.Length > 0 ? message.Replace(token, "<token>", StringComparison.Ordinal) : message,
            messageHasToken = token.Length > 0 && message.Contains(token, StringComparison.Ordinal),
            storedSettings = storedJson,
            storedHasToken = token.Length > 0 && storedJson.Contains(token, StringComparison.Ordinal),
            dbHasToken,
        });
    }

    /// <summary>Runs one action as a one-step manual automation and waits for the run. The body is the step's settings object.</summary>
    [HttpPost("run")]
    public async Task<IActionResult> Run([FromQuery] Guid connectionId, [FromQuery] string action, [FromBody] Dictionary<string, object?> settings, CancellationToken ct)
    {
        if (!Allowed())
        {
            return NotFound();
        }

        var admin = users.GetByEmail("admin@example.test");
        if (admin is null)
        {
            return Conflict("unattended admin user missing");
        }

        var workspace = await EnsureWorkspaceAsync(admin, ct);

        // A workspace may only use the connections it allows, so each connection the gate makes is allowed here.
        if (!workspace.AllowedConnections.Contains(connectionId))
        {
            workspace.AllowedConnections.Add(connectionId);
            workspace = await workspaces.UpdateWorkspaceAsync(workspace, admin.Key, ct);
        }

        var step = new StepConfiguration
        {
            Id = Guid.NewGuid(),
            Alias = "step",
            Name = "step",
            ActionAlias = action,
            ConnectionId = connectionId,
            Settings = settings,
            ErrorBehavior = StepErrorBehavior.Terminate,
        };
        var alias = "live" + DateTime.UtcNow.Ticks;
        var created = await automations.CreateAutomationAsync(new Automation
        {
            Alias = alias,
            Name = alias,
            WorkspaceId = workspace.Id,
            Trigger = new TriggerConfiguration { TriggerAlias = "umbracoAutomate.manual", Settings = [] },
            Steps = [step],
            Connections = [new StepConnection { SourceStepId = Guid.Empty, TargetStepId = step.Id }],
        }, admin.Key, ct);
        Automation published;
        try
        {
            published = await automations.PublishAutomationAsync(created.Id, admin.Key, ct);
        }
        catch (Umbraco.Automate.Core.Automations.AutomationValidationException ex)
        {
            // The validation errors name the setting or step at fault; they hold no credential.
            return Content(JsonSerializer.Serialize(new { validationFailed = true, errors = ex.GetType().GetProperties().Where(p => p.Name.Contains("Error")).ToDictionary(p => p.Name, p => p.GetValue(ex)) }, Pretty), "application/json");
        }

        var runId = await executor.ExecuteAsync(published, TriggerInitiatorType.User, admin.Key.ToString(), new Dictionary<string, object?>(), ct);
        return Content(Redact(JsonSerializer.Serialize(await WaitForRunAsync(runId, ct), Pretty), connectionId), "application/json");
    }

    // Belt and braces: never return a configured token, even if one slipped into a run record.
    private string Redact(string json, Guid connectionId)
    {
        foreach (var credential in new[] { "sandbox", "badtoken" })
        {
            var token = configuration[$"Umbraco:Automate:GitHub:Credentials:{credential}:Token"];
            if (!string.IsNullOrEmpty(token))
            {
                json = json.Replace(token, "<token>", StringComparison.Ordinal);
            }
        }

        return json;
    }

    private async Task<object> WaitForRunAsync(Guid runId, CancellationToken ct)
    {
        for (var i = 0; i < 80; i++)
        {
            var run = await runs.GetRunAsync(runId, ct);
            if (run is { Status: not (AutomationRunStatus.Pending or AutomationRunStatus.Running) })
            {
                break;
            }

            await Task.Delay(500, ct);
        }

        var finished = await runs.GetRunAsync(runId, ct);
        return new
        {
            runId,
            status = finished?.Status.ToString(),
            error = finished?.Error,
            steps = finished?.StepRuns.OrderBy(s => s.StartedUtc).Select(s => new
            {
                s.ActionAlias,
                status = s.Status.ToString(),
                s.Error,
                category = s.ErrorCategory?.ToString(),
                s.InputData,
                s.OutputData,
                logs = s.LogEntries.Select(l => l.Message),
            }),
        };
    }

    private async Task<Workspace> EnsureWorkspaceAsync(IUser admin, CancellationToken ct)
    {
        var service = users.GetByEmail(ApiEmail);
        if (service is null)
        {
            var created = await users.CreateAsync(admin.Key, new UserCreateModel
            {
                Email = ApiEmail,
                UserName = ApiEmail,
                Name = "Demo Live API",
                Kind = UserKind.Api,
                UserGroupKeys = new HashSet<Guid> { Umbraco.Cms.Core.Constants.Security.AdminGroupKey },
            }, approveUser: true);
            service = created.Result.CreatedUser!;
        }

        return await workspaces.GetWorkspaceByAliasAsync("demo", ct)
            ?? await workspaces.CreateWorkspaceAsync(new Workspace { Alias = "demo", Name = "Demo", ServiceAccountKey = service.Key }, admin.Key, ct);
    }
}
