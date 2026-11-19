using KayipEsya.Api.Models;

namespace KayipEsya.Api.Services;

/// <summary>
/// Provider-independent, fail-closed authorization rules. HTTP endpoints must
/// load the current database role and active assignment on every request.
/// These rules do not implement endpoints, persistence or encryption.
/// </summary>
public static class PickupConversationRules
{
    public const int MaxMessageLength = 500;

    public static bool CanStart(PickupLocation? location, Guid requesterId) =>
        requesterId != Guid.Empty &&
        location is not null &&
        location.Id != Guid.Empty &&
        location.IsVerified &&
        location.IsActive;

    public static bool CanRead(
        PickupConversation? conversation,
        PickupLocation? location,
        Guid viewerId,
        PickupLocationStaff? assignment,
        UserRole? currentDatabaseRole)
    {
        if (!HasMatchingConversation(conversation, location) ||
            viewerId == Guid.Empty)
            return false;

        // A requester may read their own historical conversation even if
        // the institution later deactivates the pickup point.
        if (conversation!.RequesterId == viewerId)
            return true;

        // Staff access is revoked immediately when the role or assignment
        // is withdrawn. An inactive point does not expose messages to staff.
        return location!.IsVerified &&
               location.IsActive &&
               currentDatabaseRole.HasValue &&
               Enum.IsDefined(currentDatabaseRole.Value) &&
               currentDatabaseRole.Value >= UserRole.Staff &&
               assignment is not null &&
               assignment.Id != Guid.Empty &&
               assignment.IsActive &&
               assignment.UserId == viewerId &&
               assignment.PickupLocationId == conversation.PickupLocationId;
    }

    public static bool CanSend(
        PickupConversation? conversation,
        PickupLocation? location,
        Guid senderId,
        PickupLocationStaff? assignment,
        UserRole? currentDatabaseRole)
    {
        return conversation is not null &&
               conversation.Status == PickupConversationStatus.Open &&
               location is not null &&
               location.IsVerified &&
               location.IsActive &&
               CanRead(conversation, location, senderId, assignment,
                   currentDatabaseRole);
    }

    public static bool IsValidMessage(string? message)
    {
        if (message is null || message.Length != message.Trim().Length ||
            message.Length < 2 || message.Length > MaxMessageLength)
            return false;

        return !message.Any(char.IsControl);
    }

    private static bool HasMatchingConversation(
        PickupConversation? conversation,
        PickupLocation? location)
    {
        return conversation is not null &&
               conversation.Id != Guid.Empty &&
               conversation.PickupLocationId != Guid.Empty &&
               conversation.RequesterId != Guid.Empty &&
               Enum.IsDefined(conversation.Status) &&
               location is not null &&
               location.Id == conversation.PickupLocationId;
    }
}
