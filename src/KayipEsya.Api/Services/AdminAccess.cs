using System.Security.Claims;
using KayipEsya.Api.Endpoints;
using Microsoft.Extensions.Configuration;

namespace KayipEsya.Api.Services;

/// <summary>
/// Phase 28.1: explicit, local-only administrative allowlist.
/// No registration request, JWT claim or user input can grant admin access.
/// This will be replaced by audited persistent roles before pilot deployment.
/// </summary>
public static class AdminAccess
{
    public static bool IsConfiguredAdmin(ClaimsPrincipal principal, IConfiguration configuration)
    {
        if (principal.Identity?.IsAuthenticated != true ||
            !CurrentUser.TryGetId(principal, out Guid userId))
            return false;
        return IsConfiguredAdmin(userId, configuration);
    }

    public static bool IsConfiguredAdmin(Guid userId, IConfiguration configuration)
    {
        if (userId == Guid.Empty) return false;

        // Supports either Admin:UserIds:0 (user-secrets) or a semicolon/comma
        // separated Admin:UserIds string (process environment). No wildcard.
        var entries = configuration.GetSection("Admin:UserIds").GetChildren()
            .Select(x => x.Value)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Concat(new[] { configuration["Admin:UserIds"] })
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .SelectMany(x => x!.Split(new[] { ',', ';' },
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

        foreach (string entry in entries)
        {
            if (Guid.TryParse(entry, out Guid allowed) && allowed == userId)
                return true;
        }
        return false;
    }
}
