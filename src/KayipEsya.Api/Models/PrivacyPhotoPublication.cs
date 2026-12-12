namespace KayipEsya.Api.Models;

public enum PrivacyPhotoPublicationState
{
    Staged = 0,
    Published = 1,
    Revoked = 2
}

/// <summary>
/// Durable publication identity and evidence binding.
/// Staging does not establish legal processing authorization.
/// No publication activation method is provided in this phase.
/// </summary>
public sealed class PrivacyPhotoPublication
{
    private PrivacyPhotoPublication() { }

    public Guid GenerationId { get; private set; }
    public Guid ReportId { get; private set; }
    public Guid OwnerId { get; private set; }
    public Guid AuthorizationEvidenceId { get; private set; }

    public string ControllerProfile { get; private set; } = "";

    public PrivacyConsentPurpose Purpose { get; private set; }

    public int GrantRevision { get; private set; }
    public string DocumentVersion { get; private set; } = "";
    public string DocumentSha256 { get; private set; } = "";
    public string ArtifactSha256 { get; private set; } = "";

    public PrivacyPhotoPublicationState State { get; private set; }
    public DateTime StagedAtUtc { get; private set; }
    public DateTime? RevokedAtUtc { get; private set; }

    public static PrivacyPhotoPublication Stage(
        Guid reportId,
        Guid ownerId,
        Guid generationId,
        Guid authorizationEvidenceId,
        string controllerProfile,
        int grantRevision,
        string documentVersion,
        string documentSha256,
        string artifactSha256,
        DateTime stagedAtUtc)
    {
        if (reportId == Guid.Empty ||
            ownerId == Guid.Empty ||
            generationId == Guid.Empty ||
            authorizationEvidenceId == Guid.Empty)
        {
            throw new ArgumentException(
                "Publication identity and evidence are required.");
        }

        ValidateIdentifier(controllerProfile, nameof(controllerProfile));
        ValidateIdentifier(documentVersion, nameof(documentVersion));

        if (documentVersion.StartsWith(
            "review-draft", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "Draft consent evidence cannot authorize publication.",
                nameof(documentVersion));
        }

        if (grantRevision < 1)
            throw new ArgumentOutOfRangeException(nameof(grantRevision));

        ValidateDigest(documentSha256, nameof(documentSha256));
        ValidateDigest(artifactSha256, nameof(artifactSha256));

        RequireUtc(stagedAtUtc);

        return new PrivacyPhotoPublication
        {
            ReportId = reportId,
            OwnerId = ownerId,
            GenerationId = generationId,
            AuthorizationEvidenceId = authorizationEvidenceId,
            ControllerProfile = controllerProfile,
            Purpose = PrivacyConsentPurpose.MaskedPhotoPublication,
            GrantRevision = grantRevision,
            DocumentVersion = documentVersion,
            DocumentSha256 = documentSha256,
            ArtifactSha256 = artifactSha256,
            StagedAtUtc = stagedAtUtc,
            State = PrivacyPhotoPublicationState.Staged
        };
    }

    public bool Revoke(DateTime revokedAtUtc)
    {
        RequireUtc(revokedAtUtc);

        if (revokedAtUtc < StagedAtUtc)
            throw new ArgumentOutOfRangeException(nameof(revokedAtUtc));

        if (State == PrivacyPhotoPublicationState.Revoked)
            return false;

        if (State is not (
            PrivacyPhotoPublicationState.Staged or
            PrivacyPhotoPublicationState.Published))
        {
            throw new InvalidOperationException(
                "Unexpected publication state.");
        }

        State = PrivacyPhotoPublicationState.Revoked;
        RevokedAtUtc = revokedAtUtc;

        return true;
    }

    private static void ValidateIdentifier(string value, string name)
    {
        if (string.IsNullOrWhiteSpace(value) ||
            value.Length > 64 ||
            value.Any(c => !(char.IsAsciiLetterOrDigit(c) ||
                             c is '.' or '-' or '_')))
        {
            throw new ArgumentException("Invalid identifier.", name);
        }
    }

    private static void ValidateDigest(string value, string name)
    {
        if (value is null ||
            value.Length != 64 ||
            value.Any(c => !(c is >= '0' and <= '9' ||
                             c is >= 'a' and <= 'f')))
        {
            throw new ArgumentException(
                "Expected lowercase SHA-256 digest.", name);
        }
    }

    private static void RequireUtc(DateTime value)
    {
        if (value.Kind != DateTimeKind.Utc ||
            value == DateTime.MinValue)
        {
            throw new ArgumentException("UTC timestamp required.");
        }
    }
}
