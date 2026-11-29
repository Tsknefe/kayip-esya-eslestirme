namespace KayipEsya.Api.Services;

/// <summary>
/// Explains an owner's *empty* hybrid result without exposing any other users'
/// reports, identifiers, exact similarity scores, or individual photo metadata.
/// Does not certify that matching candidates never exist beyond the bounded scan.
/// </summary>
public static class MatchExplanation
{
    public sealed record Summary(
        string Code, string Message, bool PartialScan,
        bool PhotoComparisonUsed, double Threshold);

    public static Summary Build(
        bool sourceActive, int oppositeVisible, int sameCategory,
        int aboveThreshold, bool partialScan, bool photoComparisonUsed,
        double threshold)
    {
        if (!double.IsFinite(threshold) || threshold is < 0.45 or > 1 ||
            oppositeVisible < 0 || sameCategory < 0 || aboveThreshold < 0 ||
            sameCategory > oppositeVisible || aboveThreshold > sameCategory)
            throw new ArgumentOutOfRangeException(nameof(threshold));

        if (!sourceActive)
            return new("source_inactive",
                "İlan pasif veya gizli olduğu için eşleştirme yapılmıyor.",
                false, false, threshold);

        string? prefix = partialScan
            ? "Yalnızca en güncel 200 uygun ilan tarandı. " : null;

        if (oppositeVisible == 0)
            return new("no_opposite_reports",
                "Karşı türde aktif ve görünür ilan bulunamadı.",
                partialScan, false, threshold);

        if (sameCategory == 0)
            return new("no_category_candidates",
                prefix + "İncelenen ilanlarda uyumlu eşya türü veya yeterli ayırt edici eşya bilgisi bulunamadı.",
                partialScan, false, threshold);

        if (aboveThreshold == 0)
            return new("below_threshold",
                prefix + "Eşya bilgileri uyumlu adaylar var, ancak hiçbiri seçilen benzerlik eşiğine ulaşmadı.",
                partialScan, photoComparisonUsed, threshold);

        return new("matches_available",
            prefix + "Benzerlik eşiğini karşılayan en az bir aday var. Eşleştirme listesini yenile.",
            partialScan, photoComparisonUsed, threshold);
    }
}
