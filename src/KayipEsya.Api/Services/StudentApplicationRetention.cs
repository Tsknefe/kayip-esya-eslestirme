using System.Globalization;
using KayipEsya.Api.Data;
using KayipEsya.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace KayipEsya.Api.Services;

// Read-only planning. No deletion, updates, scheduler or implicit policy.
public static class StudentApplicationRetention
{
    public sealed record Policy(int PendingDays, int RejectedDays);
    public sealed record Preview(bool DryRun, DateTime EvaluatedAtUtc,
        DateTime PendingCutoffUtc, DateTime RejectedCutoffUtc,
        int PendingCandidates, int RejectedCandidates);

    public static bool TryReadPolicy(IConfiguration config, out Policy? policy)
    {
        policy = null;
        if (!bool.TryParse(config["StudentApplications:Retention:EnablePreview"], out var enabled) || !enabled ||
            !int.TryParse(config["StudentApplications:Retention:PendingDays"], NumberStyles.None,
                CultureInfo.InvariantCulture, out var pending) ||
            !int.TryParse(config["StudentApplications:Retention:RejectedDays"], NumberStyles.None,
                CultureInfo.InvariantCulture, out var rejected) ||
            pending is < 1 or > 3650 || rejected is < 1 or > 3650)
            return false;
        policy = new Policy(pending, rejected);
        return true;
    }

    public static async Task<Preview> PreviewAsync(AppDbContext db, Policy policy,
        DateTime nowUtc, CancellationToken ct = default)
    {
        if (nowUtc.Kind != DateTimeKind.Utc ||
            policy.PendingDays is < 1 or > 3650 || policy.RejectedDays is < 1 or > 3650)
            throw new ArgumentException("Invalid UTC time or retention preview policy.");
        var pendingCutoff = nowUtc.AddDays(-policy.PendingDays);
        var rejectedCutoff = nowUtc.AddDays(-policy.RejectedDays);
        // Completed approvals, incomplete decisions and inconsistent linked accounts are excluded.
        // Only aggregate counts leave the database; no applicant fields are materialized.
        var counts = await db.StudentApplications.AsNoTracking()
            .Where(a => a.ApprovedUserId == null &&
                ((a.Status == StudentApplicationStatus.Pending && a.ReviewedAtUtc == null &&
                  a.CreatedAtUtc <= pendingCutoff) ||
                 (a.Status == StudentApplicationStatus.Rejected && a.ReviewedAtUtc != null &&
                  a.ReviewedAtUtc <= rejectedCutoff)))
            .GroupBy(a => a.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(ct);
        return new Preview(true, nowUtc, pendingCutoff, rejectedCutoff,
            counts.SingleOrDefault(x => x.Status == StudentApplicationStatus.Pending)?.Count ?? 0,
            counts.SingleOrDefault(x => x.Status == StudentApplicationStatus.Rejected)?.Count ?? 0);
    }
}
