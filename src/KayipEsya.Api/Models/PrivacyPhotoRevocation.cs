namespace KayipEsya.Api.Models;

/// <summary>
/// Irreversible revocation marker for one specific future publication generation.
/// Its presence never authorizes publication. Completion records file cleanup only;
/// the marker remains. No filesystem path or draft consent is stored here.
/// </summary>
public sealed class PrivacyPhotoRevocation
{
    private PrivacyPhotoRevocation() { }

    public Guid ReportId { get; private set; }
    public Guid GenerationId { get; private set; }
    public DateTime RevokedAtUtc { get; private set; }
    public DateTime? CleanupCompletedAtUtc { get; private set; }

    public static PrivacyPhotoRevocation Record(Guid reportId, Guid generationId, DateTime revokedAtUtc)
    {
        if (reportId == Guid.Empty) throw new ArgumentException("Report required.", nameof(reportId));
        if (generationId == Guid.Empty) throw new ArgumentException("Generation required.", nameof(generationId));
        RequireUtc(revokedAtUtc);
        return new() { ReportId = reportId, GenerationId = generationId, RevokedAtUtc = revokedAtUtc };
    }

    // The future worker must verify that this exact generation's artifact is absent
    // before calling this method. Completion does not make it publishable again.
    public bool MarkCleanupCompleted(DateTime completedAtUtc)
    {
        RequireUtc(completedAtUtc);
        if (completedAtUtc < RevokedAtUtc)
            throw new ArgumentOutOfRangeException(nameof(completedAtUtc));
        if (CleanupCompletedAtUtc.HasValue) return false;
        CleanupCompletedAtUtc = completedAtUtc;
        return true;
    }

    private static void RequireUtc(DateTime value)
    {
        if (value.Kind != DateTimeKind.Utc || value == DateTime.MinValue)
            throw new ArgumentException("UTC timestamp required.");
    }
}
