
namespace KayipEsya.Api.Models;

public enum OwnershipClaimStatus
{
    Pending = 0,
    Approved = 1,
    Rejected = 2,
    Cancelled = 3,
    Delivered = 4
}

public sealed class OwnershipClaim
{
    public Guid Id { get; set; } = Guid.NewGuid();

    // Kaybedilen esyanin bildirimi
    public Guid LostReportId { get; set; }
    public ItemReport LostReport { get; set; } = null!;

    // Bulunan esyanin bildirimi
    public Guid FoundReportId { get; set; }
    public ItemReport FoundReport { get; set; } = null!;

    // Sahiplik talebi olusturan kullanici
    public Guid RequesterId { get; set; }
    public AppUser Requester { get; set; } = null!;

    // Talebi degerlendiren kullanici
    public Guid? ReviewerId { get; set; }
    public AppUser? Reviewer { get; set; }

    public OwnershipClaimStatus Status { get; set; }
        = OwnershipClaimStatus.Pending;

    public DateTime CreatedAtUtc { get; set; }
        = DateTime.UtcNow;

    public DateTime? ReviewedAtUtc { get; set; }

    public DateTime? DeliveredAtUtc { get; set; }
}
