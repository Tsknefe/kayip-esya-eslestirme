namespace KayipEsya.Api.Models;

/// <summary>
/// A private conversation between a requester and an approved pickup point.
/// The staff member authorized to answer is resolved at request time from
/// active assignments; never trust a staff identifier supplied by the client.
/// </summary>
public enum PickupConversationStatus
{
    Open = 1,
    Closed = 2
}

public sealed class PickupConversation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PickupLocationId { get; set; }
    public Guid RequesterId { get; set; }
    public PickupConversationStatus Status { get; set; } = PickupConversationStatus.Open;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ClosedAtUtc { get; set; }
}

public sealed class PickupConversationMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PickupConversationId { get; set; }
    public Guid SenderId { get; set; }
    public string Body { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? EditedAtUtc { get; set; }
    public DateTime? DeletedAtUtc { get; set; }
    public int Revision { get; set; }
}
