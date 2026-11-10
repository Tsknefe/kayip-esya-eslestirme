namespace KayipEsya.Api.Models;

/// <summary>
/// Append-only audit for manual, independently authorized visibility changes.
/// Records only IDs, state transitions and a reason (no private photos).
/// </summary>
public sealed class ReportVisibilityAudit
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ReportId { get; set; }
    public Guid ActorId { get; set; }
    public Guid? ModerationCaseId { get; set; }
    public bool WasHidden { get; set; }
    public bool IsHidden { get; set; }
    public string Reason { get; set; } = "";
    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;
}
