using KayipEsya.Api.Services;
using Xunit;

namespace KayipEsya.Tests;

public sealed class PhotoMatchBenchmarkTests
{
    private static PhotoMatchBenchmark.PairScore Pair(
        string id, string split, string left, string right,
        bool same, double score) =>
        new(id, split, left, right, same, score);

    [Fact]
    public void MetricsSeparateFalsePositivesFromFalseNegatives()
    {
        var pairs = new[]
        {
            Pair("a", "development", "a", "a", true, .95),
            Pair("b", "development", "b", "b", true, .20),
            Pair("c", "development", "c", "d", false, .83),
            Pair("d", "development", "e", "f", false, .15)
        };
        var m = PhotoMatchBenchmark.ScoreAt(pairs, .80);
        Assert.Equal(1, m.TruePositive);
        Assert.Equal(1, m.FalsePositive);
        Assert.Equal(1, m.TrueNegative);
        Assert.Equal(1, m.FalseNegative);
        Assert.Equal(.5, m.Precision);
        Assert.Equal(.5, m.Recall);
        Assert.Equal(.5, m.FalsePositiveRate);
        Assert.Equal(.5, m.FalseNegativeRate);
        Assert.Equal(.5, m.BalancedAccuracy);
    }

    [Fact]
    public void MissingDenominatorsAreNullNotFabricatedPercentages()
    {
        var samples = new[] { Pair("a","development","a","a",true,.1) };
        var m = PhotoMatchBenchmark.ScoreAt(samples, .8);
        Assert.Null(m.Precision);
        Assert.Null(m.FalsePositiveRate);
        Assert.Equal(0, m.Recall);
    }

    [Fact]
    public void OneExampleCannotProduceCalibratedThreshold()
    {
        var r = PhotoMatchBenchmark.Evaluate(
            new[] { Pair("sample", "development", "one", "one", true, 1) });
        Assert.Equal("insufficient_development_data", r.Status);
        Assert.Null(r.ExploratoryThreshold);
        Assert.Null(r.HoldoutAtExploratoryThreshold);
    }

    private static PhotoMatchBenchmark.PairScore[] TwoSplits(double holdoutPositive)
    {
        var pairs = new List<PhotoMatchBenchmark.PairScore>();
        for (int i = 0; i < 20; i++)
        {
            string a = "development-object-" + i;
            string b = "development-object-" + ((i + 1) % 20);
            pairs.Add(Pair("dp" + i, "development", a, a, true, .90));
            pairs.Add(Pair("dn" + i, "development", a, b, false, .10));
            string c = "holdout-object-" + i;
            string d = "holdout-object-" + ((i + 1) % 20);
            pairs.Add(Pair("hp" + i, "holdout", c, c, true, holdoutPositive));
            pairs.Add(Pair("hn" + i, "holdout", c, d, false, .12));
        }
        return pairs.ToArray();
    }

    [Fact]
    public void ThresholdIsSelectedOnlyFromDevelopmentNeverFromHoldout()
    {
        var a = PhotoMatchBenchmark.Evaluate(TwoSplits(.85));
        var b = PhotoMatchBenchmark.Evaluate(TwoSplits(.99));
        Assert.Equal("exploratory_only", a.Status);
        Assert.True(a.DevelopmentSufficient);
        Assert.True(a.HoldoutSufficient);
        Assert.Equal(.90, a.ExploratoryThreshold!.Value, 10);
        Assert.Equal(a.ExploratoryThreshold, b.ExploratoryThreshold);
        Assert.Equal(20, a.HoldoutAtExploratoryThreshold!.FalseNegative);
        Assert.Equal(0, b.HoldoutAtExploratoryThreshold!.FalseNegative);
        Assert.Contains("No production threshold", a.Note);
    }

    [Fact]
    public void SmallHoldoutDisablesHoldoutCandidateScoring()
    {
        var pairs = TwoSplits(.85).Where(p => p.Split == "development")
            .Concat(new[] {
                Pair("hp0", "holdout", "extra", "extra", true, .91),
                Pair("hn0", "holdout", "extra", "other", false, .14)
            }).ToArray();
        var r = PhotoMatchBenchmark.Evaluate(pairs);
        Assert.Equal("insufficient_holdout_data", r.Status);
        Assert.NotNull(r.ExploratoryThreshold);
        Assert.Null(r.HoldoutAtExploratoryThreshold);
    }

    [Fact]
    public void SameObjectCannotLeakAcrossSplits()
    {
        var pairs = new[]
        {
            Pair("a", "development", "shared","shared",true,.7),
            Pair("b", "holdout", "shared","other",false,.2)
        };
        Assert.Throws<ArgumentException>(() => PhotoMatchBenchmark.Evaluate(pairs));
    }

    [Fact]
    public void SelfContradictoryPhysicalLabelsAreRejected()
    {
        Assert.Throws<ArgumentException>(() =>
            PhotoMatchBenchmark.Evaluate(new[]{
                Pair("a", "development", "same","same",false,.5)
            }));
        Assert.Throws<ArgumentException>(() =>
            PhotoMatchBenchmark.Evaluate(new[]{
                Pair("a", "development", "left","right",true,.5)
            }));
    }

    [Fact]
    public void DuplicatePairIdsOrUnknownSplitsAreRejected()
    {
        Assert.Throws<ArgumentException>(() => PhotoMatchBenchmark.Evaluate(new[]{
            Pair("same","development","a","a",true,.7),
            Pair("same","development","b","b",true,.7)
        }));
        Assert.Throws<ArgumentException>(() => PhotoMatchBenchmark.Evaluate(new[]{
            Pair("bad","test","a","a",true,.7)
        }));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(-0.01)]
    [InlineData(1.01)]
    public void InvalidScoresAndThresholdAreRejected(double value)
    {
        Assert.Throws<ArgumentException>(() =>
            PhotoMatchBenchmark.Evaluate(new[] {
                Pair("x","development","a","a",true,value)
            }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PhotoMatchBenchmark.ScoreAt(
                new[]{ Pair("x","development","a","a",true,.2) }, value));
    }
}
