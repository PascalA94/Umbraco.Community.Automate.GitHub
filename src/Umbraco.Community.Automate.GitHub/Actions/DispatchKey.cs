using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Umbraco.Community.Automate.GitHub.Coalescing;

namespace Umbraco.Community.Automate.GitHub.Actions;

/// <summary>Builds the coalescing key: two requests merge only when they would send exactly the same thing.</summary>
internal static class DispatchKey
{
    public static CoalesceKey ForWorkflow(Guid connectionId, RepositoryRef repo, string workflow, string gitRef, IReadOnlyDictionary<string, string> inputs) =>
        new(connectionId, $"workflow:{repo.ToString().ToLowerInvariant()}:{workflow}:{gitRef}:{Hash(JsonSerializer.Serialize(inputs.OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary(p => p.Key, p => p.Value)))}");

    public static CoalesceKey ForRepositoryDispatch(Guid connectionId, RepositoryRef repo, string eventType, string payloadJson) =>
        new(connectionId, $"dispatch:{repo.ToString().ToLowerInvariant()}:{eventType}:{Hash(payloadJson)}");

    // A short digest keeps the key small and keeps payload text out of the map and out of any log.
    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
}
