using KayipEsya.Api.Models;

namespace KayipEsya.Api.Services;

/// <summary>
/// Fail-closed domain rules for pickup points and their assigned staff.
/// API endpoints must additionally verify claim and custody authorization.
/// </summary>
public static class PickupLocationRules
{
    private static bool Required(string? value, int max) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Trim().Length is >= 3 &&
        value.Trim().Length <= max;

    private static bool Optional(string? value, int max) =>
        value is null ||
        (value.Trim().Length <= max &&
         !value.Any(char.IsControl));

    public static bool HasValidCoordinates(double latitude, double longitude) =>
        double.IsFinite(latitude) &&
        double.IsFinite(longitude) &&
        latitude is >= -90 and <= 90 &&
        longitude is >= -180 and <= 180;

    public static bool IsConfigured(PickupLocation? location) =>
        location is not null &&
        location.Id != Guid.Empty &&
        Required(location.Name, 120) &&
        Required(location.BuildingName, 120) &&
        Optional(location.FloorDescription, 80) &&
        Optional(location.PublicDirections, 250) &&
        Optional(location.OpeningHours, 120) &&
        HasValidCoordinates(location.Latitude, location.Longitude);

    public static bool CanDisplayOnMap(PickupLocation? location) =>
        location is not null &&
        location.IsActive &&
        location.IsVerified &&
        IsConfigured(location);

    public static bool CanRespondAsStaff(
        PickupLocation? location,
        PickupLocationStaff? assignment,
        Guid userId,
        UserRole storedRole) =>
        CanDisplayOnMap(location) &&
        assignment is not null &&
        userId != Guid.Empty &&
        Enum.IsDefined(storedRole) &&
        storedRole >= UserRole.Staff &&
        assignment.IsActive &&
        assignment.UserId == userId &&
        assignment.PickupLocationId == location!.Id &&
        assignment.AssignedByUserId != Guid.Empty;
}