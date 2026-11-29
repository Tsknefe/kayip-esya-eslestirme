namespace KayipEsya.Api.Models;

/// <summary>
/// Stored private text belonging to one ownership claim. Not a public feed.
/// No recipient email/phone, participant display names or images are stored.
/// </summary>
public sealed class ClaimMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OwnershipClaimId { get; set; }
    public OwnershipClaim OwnershipClaim { get; set; } = null!;
    public Guid SenderId { get; set; }
    public AppUser Sender { get; set; } = null!;
    public string Body { get; set; } = "";
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    public DateTime? EditedAtUtc { get; set; }
    public DateTime? DeletedAtUtc { get; set; }
    public int Revision { get; set; }
}
