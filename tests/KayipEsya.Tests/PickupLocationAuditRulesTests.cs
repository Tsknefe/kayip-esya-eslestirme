using KayipEsya.Api.Models;
using KayipEsya.Api.Services;
using Xunit;

namespace KayipEsya.Tests;

public sealed class PickupLocationAuditRulesTests
{
    private static PickupLocationAuditLog Entry(
        PickupLocationAuditAction action,
        Guid? target = null)
    {
        return new PickupLocationAuditLog
        {
            PickupLocationId = Guid.NewGuid(),
            ActorId = Guid.NewGuid(),
            Action = action,
            TargetUserId = target,
            OccurredAtUtc = DateTime.UtcNow
        };
    }

    [Theory]
    [InlineData(PickupLocationAuditAction.Created)]
    [InlineData(PickupLocationAuditAction.Approved)]
    [InlineData(PickupLocationAuditAction.Deactivated)]
    public void LocationActionsDoNotRequireStaff(
        PickupLocationAuditAction action)
    {
        Assert.True(
            PickupLocationAuditRules.IsWellFormed(Entry(action)));
    }

    [Theory]
    [InlineData(PickupLocationAuditAction.StaffAssigned)]
    [InlineData(PickupLocationAuditAction.StaffRevoked)]
    [InlineData(PickupLocationAuditAction.StaffReactivated)]
    public void StaffActionsRequireTargetUser(
        PickupLocationAuditAction action)
    {
        Assert.False(
            PickupLocationAuditRules.IsWellFormed(Entry(action)));

        Assert.True(
            PickupLocationAuditRules.IsWellFormed(
                Entry(action, Guid.NewGuid())));
    }

    [Fact]
    public void LocationActionRejectsUnnecessaryTarget()
    {
        Assert.False(PickupLocationAuditRules.IsWellFormed(
            Entry(PickupLocationAuditAction.Approved, Guid.NewGuid())));
    }

    [Fact]
    public void EmptyActorIsRejected()
    {
        var entry = Entry(PickupLocationAuditAction.Created);
        entry.ActorId = Guid.Empty;

        Assert.False(PickupLocationAuditRules.IsWellFormed(entry));
    }

    [Fact]
    public void EmptyPickupLocationIsRejected()
    {
        var entry = Entry(PickupLocationAuditAction.Created);
        entry.PickupLocationId = Guid.Empty;

        Assert.False(PickupLocationAuditRules.IsWellFormed(entry));
    }

    [Fact]
    public void UnknownActionIsRejected()
    {
        Assert.False(PickupLocationAuditRules.IsWellFormed(
            Entry((PickupLocationAuditAction)999)));
    }

    [Fact]
    public void EmptyTargetUserIsRejected()
    {
        Assert.False(PickupLocationAuditRules.IsWellFormed(
            Entry(PickupLocationAuditAction.StaffAssigned, Guid.Empty)));
    }

    [Fact]
    public void NonUtcTimeIsRejected()
    {
        var entry = Entry(PickupLocationAuditAction.Deactivated);
        entry.OccurredAtUtc = DateTime.SpecifyKind(
            DateTime.Now, DateTimeKind.Local);

        Assert.False(PickupLocationAuditRules.IsWellFormed(entry));
    }

    [Fact]
    public void NullRecordIsRejected()
    {
        Assert.False(PickupLocationAuditRules.IsWellFormed(null));
    }
}