using KayipEsya.Api.Models;

namespace KayipEsya.Api.Services;

public static class PickupLocationAuditRules
{
    public static bool IsWellFormed(PickupLocationAuditLog? record)
    {
        if (record is null ||
            record.Id == Guid.Empty ||
            record.PickupLocationId == Guid.Empty ||
            record.ActorId == Guid.Empty ||
            record.OccurredAtUtc.Kind != DateTimeKind.Utc)
            return false;

        return record.Action switch
        {
            PickupLocationAuditAction.Created or
            PickupLocationAuditAction.Approved or
            PickupLocationAuditAction.Deactivated
                => record.TargetUserId is null,

            PickupLocationAuditAction.StaffAssigned or
            PickupLocationAuditAction.StaffRevoked or
            PickupLocationAuditAction.StaffReactivated
                => record.TargetUserId.HasValue &&
                   record.TargetUserId.Value != Guid.Empty,

            _ => false
        };
    }
}