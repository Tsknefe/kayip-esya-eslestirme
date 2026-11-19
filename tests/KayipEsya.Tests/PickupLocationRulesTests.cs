using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Xunit;

namespace KayipEsya.Tests;

public sealed class PickupLocationRulesTests
{
    private static PickupLocation Location() => new()
    {
        Name = "Ornek Fakultesi Danisma",
        BuildingName = "Ornek Fakultesi",
        FloorDescription = "Zemin kat",
        PublicDirections = "Ana giris danisma alani",
        OpeningHours = "Hafta ici",
        Latitude = 38.0,
        Longitude = 33.0,
        IsVerified = true,
        IsActive = true
    };

    [Fact]
    public void ValidVerifiedActiveLocationCanAppearOnMap()
    {
        Assert.True(PickupLocationRules.CanDisplayOnMap(Location()));
    }

    [Fact]
    public void NewLocationIsNeverPublicByDefault()
    {
        var location = Location();
        location.IsVerified = false;
        location.IsActive = false;

        Assert.False(PickupLocationRules.CanDisplayOnMap(location));
    }

    [Fact]
    public void InactiveOrUnverifiedLocationIsNotPublic()
    {
        var location = Location();

        location.IsActive = false;
        Assert.False(PickupLocationRules.CanDisplayOnMap(location));

        location.IsActive = true;
        location.IsVerified = false;
        Assert.False(PickupLocationRules.CanDisplayOnMap(location));
    }

    [Theory]
    [InlineData(91.0, 33.0)]
    [InlineData(38.0, 181.0)]
    [InlineData(-91.0, 33.0)]
    public void InvalidCoordinatesAreRejected(double lat, double lng)
    {
        Assert.False(PickupLocationRules.HasValidCoordinates(lat, lng));
    }

    [Fact]
    public void NonFiniteCoordinatesAreRejected()
    {
        Assert.False(PickupLocationRules.HasValidCoordinates(
            double.NaN, 33.0));

        Assert.False(PickupLocationRules.HasValidCoordinates(
            38.0, double.PositiveInfinity));
    }

    [Fact]
    public void MissingBuildingOrNameBlocksPublication()
    {
        var location = Location();
        location.Name = "";

        Assert.False(PickupLocationRules.CanDisplayOnMap(location));

        location = Location();
        location.BuildingName = "";

        Assert.False(PickupLocationRules.CanDisplayOnMap(location));
    }

    [Fact]
    public void AssignedStaffCanRespond()
    {
        var location = Location();
        var userId = Guid.NewGuid();

        var assignment = new PickupLocationStaff
        {
            PickupLocationId = location.Id,
            UserId = userId,
            AssignedByUserId = Guid.NewGuid(),
            IsActive = true
        };

        Assert.True(PickupLocationRules.CanRespondAsStaff(
            location, assignment, userId, UserRole.Staff));
    }

    [Fact]
    public void RegularUserCannotUseStaffAssignment()
    {
        var location = Location();
        var userId = Guid.NewGuid();

        var assignment = new PickupLocationStaff
        {
            PickupLocationId = location.Id,
            UserId = userId,
            AssignedByUserId = Guid.NewGuid(),
            IsActive = true
        };

        Assert.False(PickupLocationRules.CanRespondAsStaff(
            location, assignment, userId, UserRole.User));
    }

    [Fact]
    public void StaffCannotAccessAnotherPickupPoint()
    {
        var location = Location();
        var userId = Guid.NewGuid();

        var assignment = new PickupLocationStaff
        {
            PickupLocationId = Guid.NewGuid(),
            UserId = userId,
            AssignedByUserId = Guid.NewGuid(),
            IsActive = true
        };

        Assert.False(PickupLocationRules.CanRespondAsStaff(
            location, assignment, userId, UserRole.Staff));
    }

    [Fact]
    public void RevokedAssignmentBlocksStaffAccess()
    {
        var location = Location();
        var userId = Guid.NewGuid();

        var assignment = new PickupLocationStaff
        {
            PickupLocationId = location.Id,
            UserId = userId,
            AssignedByUserId = Guid.NewGuid(),
            IsActive = false
        };

        Assert.False(PickupLocationRules.CanRespondAsStaff(
            location, assignment, userId, UserRole.Staff));
    }
}