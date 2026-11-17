namespace KayipEsya.Api.Services;

/// <summary>
/// Conservative advisory flag for a disagreement between text and low-level
/// photo-fingerprint scores. Not a detector of object identity or a
/// calibrated probability. Never blocks a match or verifies ownership.
/// </summary>
public static class PhotoEvidenceReview
{
    // A *relative* gap is flagged, not "different object" or "fraud".
    // This heuristic requires future calibration on independently labelled images.
    public const double TextVisualGapForReview = 0.20;

    public const string PhotoUnavailable = "photo_unavailable";
    public const string VisualBelowText = "visual_below_text";
    public const string VisualUnverified = "visual_unverified";

    public static string Classify(double textScore, double? imageScore)
    {
        if (!double.IsFinite(textScore) || textScore is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(textScore));
        if (imageScore is double image && (!double.IsFinite(image) || image is < 0 or > 1))
            throw new ArgumentOutOfRangeException(nameof(imageScore));

        if (!imageScore.HasValue) return PhotoUnavailable;

        // Use a small tolerance for boundary rounding of the two components.
        return textScore - imageScore.Value >= TextVisualGapForReview - 1e-9
            ? VisualBelowText
            : VisualUnverified;
    }
}
