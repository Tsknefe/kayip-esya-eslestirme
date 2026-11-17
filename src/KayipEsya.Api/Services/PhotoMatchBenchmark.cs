namespace KayipEsya.Api.Services;

/// <summary>
/// Offline, opt-in visual-matching benchmark statistics. No API endpoints,
/// model changes, identity verification or production threshold updates.
/// </summary>
public static class PhotoMatchBenchmark
{
    public sealed record PairScore(
        string PairId, string Split, string LeftObjectId, string RightObjectId,
        bool SamePhysicalObject, double VisualScore);

    public sealed record Metrics(
        int TruePositive, int FalsePositive, int TrueNegative, int FalseNegative,
        double? Precision, double? Recall, double? FalsePositiveRate,
        double? FalseNegativeRate, double? Specificity, double? BalancedAccuracy);

    public sealed record Summary(
        int DevelopmentPairs, int HoldoutPairs, int DevelopmentObjects,
        int HoldoutObjects, bool DevelopmentSufficient, bool HoldoutSufficient,
        double BaselineThreshold, Metrics DevelopmentBaseline, Metrics HoldoutBaseline,
        double? ExploratoryThreshold, Metrics? HoldoutAtExploratoryThreshold,
        string Status, string Note);

    public static Metrics ScoreAt(IReadOnlyCollection<PairScore> scores, double threshold)
    {
        if (!double.IsFinite(threshold) || threshold < 0 || threshold > 1)
            throw new ArgumentOutOfRangeException(nameof(threshold));

        int tp = 0, fp = 0, tn = 0, fn = 0;
        foreach (var pair in scores)
        {
            if (!double.IsFinite(pair.VisualScore) ||
                pair.VisualScore < 0 || pair.VisualScore > 1)
                throw new ArgumentOutOfRangeException(nameof(scores), "Invalid score.");
            bool predictedSame = pair.VisualScore >= threshold;
            if (predictedSame && pair.SamePhysicalObject) tp++;
            else if (predictedSame) fp++;
            else if (pair.SamePhysicalObject) fn++;
            else tn++;
        }

        static double? Ratio(int a, int b) => b == 0 ? null : (double)a / b;
        double? tpr = Ratio(tp, tp + fn);
        double? tnr = Ratio(tn, tn + fp);
        return new Metrics(tp, fp, tn, fn,
            Ratio(tp, tp + fp), tpr, Ratio(fp, tn + fp),
            Ratio(fn, tp + fn), tnr,
            tpr.HasValue && tnr.HasValue ? (tpr.Value + tnr.Value) / 2 : null);
    }

    public static Summary Evaluate(IReadOnlyCollection<PairScore> input,
        double baselineThreshold = 0.80)
    {
        if (input is null || input.Count is < 1 or > 10000)
            throw new ArgumentException("Provide 1-10000 pair scores.", nameof(input));
        if (!double.IsFinite(baselineThreshold) ||
            baselineThreshold < 0 || baselineThreshold > 1)
            throw new ArgumentOutOfRangeException(nameof(baselineThreshold));

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var objectSplits = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in input)
        {
            if (string.IsNullOrWhiteSpace(p.PairId) || p.PairId.Length > 100 ||
                !seenIds.Add(p.PairId) ||
                p.Split is not ("development" or "holdout") ||
                string.IsNullOrWhiteSpace(p.LeftObjectId) ||
                string.IsNullOrWhiteSpace(p.RightObjectId) ||
                p.LeftObjectId.Length > 100 || p.RightObjectId.Length > 100 ||
                p.SamePhysicalObject !=
                    string.Equals(p.LeftObjectId, p.RightObjectId, StringComparison.Ordinal) ||
                !double.IsFinite(p.VisualScore) ||
                p.VisualScore is < 0 or > 1)
                throw new ArgumentException(
                    "Invalid pair ID, object label, split, or score.", nameof(input));

            foreach (var objectId in new[] { p.LeftObjectId, p.RightObjectId })
            {
                if (objectSplits.TryGetValue(objectId, out string? split) &&
                    split != p.Split)
                    throw new ArgumentException(
                        "Object leakage between development and holdout.", nameof(input));
                objectSplits[objectId] = p.Split;
            }
        }

        var dev = input.Where(p => p.Split == "development").ToArray();
        var holdout = input.Where(p => p.Split == "holdout").ToArray();
        static int UniqueObjectCount(IEnumerable<PairScore> items) =>
            items.SelectMany(p => new[] { p.LeftObjectId, p.RightObjectId })
                .Distinct(StringComparer.Ordinal).Count();

        int devObjects = UniqueObjectCount(dev);
        int holdoutObjects = UniqueObjectCount(holdout);
        static bool Sufficient(PairScore[] pairs, int objects) =>
            pairs.Count(p => p.SamePhysicalObject) >= 20 &&
            pairs.Count(p => !p.SamePhysicalObject) >= 20 && objects >= 10;

        bool enoughDev = Sufficient(dev, devObjects);
        bool enoughHoldout = Sufficient(holdout, holdoutObjects);
        double? candidateThreshold = null;
        Metrics? holdoutCandidate = null;
        if (enoughDev)
        {
            // The holdout is NOT involved in candidate selection. Tie-breaking
            // favors the more conservative threshold, not a false certainty.
            double best = double.NegativeInfinity;
            for (int i = 0; i <= 100; i++)
            {
                double threshold = i / 100.0;
                double balanced = ScoreAt(dev, threshold).BalancedAccuracy ?? -1;
                if (balanced > best + 1e-12 ||
                    Math.Abs(balanced - best) <= 1e-12 &&
                    (candidateThreshold is null || threshold > candidateThreshold))
                {
                    best = balanced;
                    candidateThreshold = threshold;
                }
            }
            if (enoughHoldout)
                holdoutCandidate = ScoreAt(holdout, candidateThreshold!.Value);
        }

        string status = !enoughDev ? "insufficient_development_data" :
            !enoughHoldout ? "insufficient_holdout_data" : "exploratory_only";
        string note = "Offline, non-independent pair observations; counts are not " +
            "confidence bounds or real-world accuracy. No production threshold " +
            "is changed. Obtain consented, independently collected images, " +
            "document capture conditions and perform a locked external validation.";

        return new Summary(dev.Length, holdout.Length, devObjects,
            holdoutObjects, enoughDev, enoughHoldout, baselineThreshold,
            ScoreAt(dev, baselineThreshold), ScoreAt(holdout, baselineThreshold),
            candidateThreshold, holdoutCandidate, status, note);
    }
}
