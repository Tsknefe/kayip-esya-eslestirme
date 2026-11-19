namespace KayipEsya.Api.Models;

/// <summary>
/// Explicit staff assignment to one pickup location.
/// Assignment alone does not grant an administrative role.
/// </summary>
public sealed class PickupLocationStaff
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PickupLocationId { get; set; }
    public Guid UserId { get; set; }
    public Guid AssignedByUserId { get; set; }
    public bool IsActive { get; set; }
    public DateTime AssignedAtUtc { get; set; } = DateTime.UtcNow;
}