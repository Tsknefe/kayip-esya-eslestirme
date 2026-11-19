namespace KayipEsya.Api.Models;

// Only coarse event categories are persisted. Never store message text,
// names, e-mails, phone numbers, or item descriptions in notifications.
public enum UserNotificationKind
{
    ClaimReceived = 1,
    ClaimReviewed = 2,
    ClaimMessageReceived = 3,
    ClaimDelivered = 4
}

public sealed class UserNotification
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid RecipientId { get; set; }
    public UserNotificationKind Kind { get; set; }
    public Guid ResourceId { get; set; } // An ownership-claim ID, never an external URL.
    public string EventKey { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ReadAtUtc { get; set; }
}
