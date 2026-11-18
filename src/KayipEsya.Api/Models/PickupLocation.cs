namespace KayipEsya.Api.Models;

/// <summary>
/// Institution-managed pickup location. Never publicly visible by default.
/// Coordinates represent a public building-level location, not a private room.
/// </summary>
public sealed class PickupLocation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string BuildingName { get; set; } = "";
    public string? FloorDescription { get; set; }
    public string? PublicDirections { get; set; }
    public string? OpeningHours { get; set; }
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public bool IsVerified { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}