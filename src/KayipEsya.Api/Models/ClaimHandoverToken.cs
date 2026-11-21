namespace KayipEsya.Api.Models;

// Exactly one current challenge per claim. Rotation replaces the digest.
// The raw code is never persisted or returned after issuance.
public sealed class ClaimHandoverToken
{
    public Guid OwnershipClaimId { get; set; }
    public string CodeSha256 { get; set; } = string.Empty;
    public DateTime IssuedAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? ConsumedAtUtc { get; set; }
    public Guid? ConsumedById { get; set; }
}
