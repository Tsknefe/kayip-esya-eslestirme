using KayipEsya.Api.Models;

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

    internal static PhotoFingerprint? UsablePhoto(PhotoStorage storage, Guid reportId)
    {
        var photo = PhotoSimilarity.TryFingerprint(storage.FullPath(reportId));
        return photo is not null && PhotoSimilarity.HasUsableTexture(photo) ? photo : null;
    }

    internal static HybridScore? TryScore(ItemReport source, ItemReport candidate,
        PhotoStorage storage, PhotoFingerprint? sourcePhoto)
    {
        if (MatchingService.TrySimilarity(source, candidate) is not double text) return null;
        var candidatePhoto = sourcePhoto is null ? null : UsablePhoto(storage, candidate.Id);
        double? image = sourcePhoto is not null && candidatePhoto is not null
            ? PhotoSimilarity.Score(sourcePhoto, candidatePhoto) : null;
        return Combine(text, image);
    }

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
