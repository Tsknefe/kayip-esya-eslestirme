namespace KayipEsya.Api.Services;

/// <summary>
/// Explainable prototype score: text remains the primary signal.
/// Visual evidence is used only when both sanitized images have usable texture.
/// Scores are ranking heuristics, not probabilities or proof of ownership.
/// </summary>
public sealed record HybridScore(
    double Score,
    double TextScore,
    double? ImageScore,
    bool PhotoUsed);

public static class HybridMatchingService
{
    private const double TextWeight = 0.75;
    private const double ImageWeight = 0.25;

    public static HybridScore Combine(double textScore, double? imageScore)
    {
        if (!double.IsFinite(textScore) || textScore is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(textScore));
        if (imageScore is double image &&
            (!double.IsFinite(image) || image is < 0 or > 1))
            throw new ArgumentOutOfRangeException(nameof(imageScore));

        double combined = imageScore.HasValue
            ? TextWeight * textScore + ImageWeight * imageScore.Value
            : textScore;

        return new HybridScore(Math.Round(combined, 4),
            Math.Round(textScore, 4),
            imageScore.HasValue ? Math.Round(imageScore.Value, 4) : null,
            imageScore.HasValue);
    }
}
