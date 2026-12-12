namespace KayipEsya.Api.Models;

// Stable database values. These are candidate demo purposes, not approved legal bases.
public enum PrivacyConsentPurpose
{
    LocalPhotoAnalysis = 1,
    MaskedPhotoPublication = 2,
    ApproximateLocationPublication = 3
}

public enum PrivacyConsentAction
{
    Grant = 1,
    Withdraw = 2
}

// Historical event only. No current-permission inference from a registration acknowledgement.
// The future authenticated service must allocate revisions transactionally and validate
// the document against the server-side catalogue before recording an event.
public sealed class PrivacyConsentEvent
{
    private PrivacyConsentEvent() { }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public PrivacyConsentPurpose Purpose { get; private set; }
    public PrivacyConsentAction Action { get; private set; }
    public int Revision { get; private set; }
    public string DocumentVersion { get; private set; } = "";
    public string DocumentSha256 { get; private set; } = "";
    public DateTime RecordedAtUtc { get; private set; }

    public static PrivacyConsentEvent Record(Guid userId, PrivacyConsentPurpose purpose,
        PrivacyConsentAction action, int revision, string documentVersion,
        string documentSha256, DateTime recordedAtUtc)
    {
        if (userId == Guid.Empty)
            throw new ArgumentException("A user identity is required.", nameof(userId));
        if (!Enum.IsDefined(purpose))
            throw new ArgumentOutOfRangeException(nameof(purpose));
        if (!Enum.IsDefined(action))
            throw new ArgumentOutOfRangeException(nameof(action));
        if (revision < 1)
            throw new ArgumentOutOfRangeException(nameof(revision));
        if (string.IsNullOrWhiteSpace(documentVersion) || documentVersion.Length > 64 ||
            documentVersion.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')))
            throw new ArgumentException("Invalid document version.", nameof(documentVersion));
        if (documentSha256 is null || documentSha256.Length != 64 ||
            documentSha256.Any(c => !(c is >= '0' and <= '9' or >= 'a' and <= 'f')))
            throw new ArgumentException("A lowercase SHA-256 hex digest is required.", nameof(documentSha256));
        if (recordedAtUtc.Kind != DateTimeKind.Utc || recordedAtUtc == DateTime.MinValue)
            throw new ArgumentException("UTC server timestamp is required.", nameof(recordedAtUtc));

        return new PrivacyConsentEvent
        {
            Id = Guid.NewGuid(), UserId = userId, Purpose = purpose, Action = action,
            Revision = revision, DocumentVersion = documentVersion,
            DocumentSha256 = documentSha256, RecordedAtUtc = recordedAtUtc
        };
    }
}
