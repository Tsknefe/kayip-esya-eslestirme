using System.Security.Claims;
using KayipEsya.Api.Endpoints;
using KayipEsya.Api.Models;
using Microsoft.Extensions.Configuration;

namespace KayipEsya.Api.Services;

/// <summary>
/// Bootstrap allowlist for privileged role administration.
/// No registration request, JWT claim or user input can grant admin access.
/// Persistent delegated roles are stored in the database and checked per request.
/// </summary>
/// <summary>
/// UI capabilities, calculated from the persisted role and a separately
/// configured bootstrap allowlist. Never trust these flags for authorization.
/// </summary>
public sealed record AdminCapabilities(
    bool CanViewDashboard,
    bool CanViewReports,
    bool CanViewClaims,
    bool CanViewUsers,
    bool CanReviewModeration,
    bool CanHideReports,
    bool CanRestoreReports,
    bool CanViewAudit,
    bool CanManageRoles);

public static class AdminAccess
{
    public static bool HasMinimumRole(
        Guid userId, UserRole storedRole, IConfiguration configuration,
        UserRole minimumRole = UserRole.Staff)
    {
        if (userId == Guid.Empty || !Enum.IsDefined(storedRole) ||
            !Enum.IsDefined(minimumRole)) return false;
        // A separately controlled bootstrap allowlist can access all admin
        // read APIs even before its persistent role is first assigned.
        return IsConfiguredAdmin(userId, configuration) || storedRole >= minimumRole;
    }

    /// <summary>
    /// Server-derived UI permissions. This is only a display hint: endpoint
    /// authorization always rechecks the database and bootstrap configuration.
    /// </summary>
    public static AdminCapabilities DescribeCapabilities(UserRole storedRole, bool bootstrap)
    {
        bool staff = Enum.IsDefined(storedRole) &&
            (bootstrap || storedRole >= UserRole.Staff);
        bool moderator = staff && (bootstrap || storedRole >= UserRole.Moderator);
        bool administrator = staff &&
            (bootstrap || storedRole >= UserRole.Administrator);

        return new AdminCapabilities(
            CanViewDashboard: staff,
            CanViewReports: staff,
            CanViewClaims: staff,
            CanViewUsers: moderator,
            CanReviewModeration: moderator,
            CanHideReports: moderator,
            CanRestoreReports: administrator,
            CanViewAudit: administrator,
            CanManageRoles: bootstrap
        );
    }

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
