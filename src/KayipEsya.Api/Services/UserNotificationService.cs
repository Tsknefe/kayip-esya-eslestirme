using KayipEsya.Api.Data;
using KayipEsya.Api.Models;

namespace KayipEsya.Api.Services;

/// <summary>
/// Adds a minimal, recipient-scoped notification to the caller's DbContext.
/// Callers save it in the SAME transaction as the state change or message.
/// No arbitrary notification-creation API is exposed to users.
/// </summary>
public static class UserNotificationService
{
    public static bool Queue(
        AppDbContext db,
        Guid recipientId,
        Guid actorId,
        UserNotificationKind kind,
        Guid resourceId,
        string eventKey)
    {
        if (recipientId == Guid.Empty || recipientId == actorId)
            return false;

        if (resourceId == Guid.Empty)
            throw new ArgumentException("Resource id is required.", nameof(resourceId));

        if (!Enum.IsDefined(kind))
            throw new ArgumentOutOfRangeException(nameof(kind));

        if (string.IsNullOrWhiteSpace(eventKey) ||
            eventKey.Length > 100 ||
            eventKey.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is ':' or '-')))
            throw new ArgumentException("Invalid opaque event key.", nameof(eventKey));

        db.UserNotifications.Add(new UserNotification
        {
            RecipientId = recipientId,
            Kind = kind,
            ResourceId = resourceId,
            EventKey = eventKey,
            CreatedAtUtc = DateTime.UtcNow
        });
        return true;
    }
}
