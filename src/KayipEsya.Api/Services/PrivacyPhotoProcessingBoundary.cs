namespace KayipEsya.Api.Services;

/// <summary>
/// Interim deny-only boundary for the new privacy mode. No draft consent event
/// is ever interpreted as authorization. A missing flag retains the legacy
/// preview behavior until the complete release gate is implemented.
/// </summary>
public static class PrivacyPhotoProcessingBoundary
{
    public static bool Blocks(IConfiguration configuration) =>
        Requested(configuration["PrivacyConsent:EnableDraftApi"]) ||
        Requested(configuration["PrivacyConsent:EnableDraftWrites"]) ||
        Requested(configuration["PrivacyConsent:RequireApprovedProcessing"]);

    // Malformed explicit values fail closed rather than silently enabling processing.
    private static bool Requested(string? value) =>
        value is not null && (!bool.TryParse(value, out var enabled) || enabled);
}
