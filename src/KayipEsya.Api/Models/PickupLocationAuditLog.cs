namespace KayipEsya.Api.Models;

public enum PickupLocationAuditAction
{
    Created = 1,
    Approved = 2,
    Deactivated = 3,
    StaffAssigned = 4,
    StaffRevoked = 5,
    StaffReactivated = 6
}

/// <summary>
/// Append-only record of a privileged pickup-location action.
/// Identifiers are stored without copying personal contact data.
/// </summary>
public sealed class PickupLocationAuditLog
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PickupLocationId { get; set; }
    public Guid ActorId { get; set; }
    public Guid? TargetUserId { get; set; }
    public PickupLocationAuditAction Action { get; set; }
    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;
}