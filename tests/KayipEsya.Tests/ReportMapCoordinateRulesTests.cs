using KayipEsya.Api.Services;
using Xunit;

namespace KayipEsya.Tests;

public class ReportMapCoordinateRulesTests
{
    [Fact]
    public void NoCoordinatesRemainOptional()
    {
        Assert.True(ReportMapCoordinateRules.TryNormalize(null, null, out var lat, out var lon));
        Assert.Null(lat);
        Assert.Null(lon);
    }

    [Fact]
    public void CoordinatesAreRoundedBeforeStorage()
    {
        Assert.True(ReportMapCoordinateRules.TryNormalize(38.028719, 32.509317, out var lat, out var lon));
        Assert.Equal(38.029, lat);
        Assert.Equal(32.509, lon);
    }

    [Theory]
    [InlineData(38.0, null)]
    [InlineData(null, 32.0)]
    [InlineData(91.0, 32.0)]
    [InlineData(38.0, 181.0)]
    [InlineData(double.NaN, 30.0)]
    [InlineData(double.PositiveInfinity, 30.0)]
    public void InvalidCoordinatesAreRejected(double? lat, double? lon)
    {
        Assert.False(ReportMapCoordinateRules.TryNormalize(lat, lon, out _, out _));
    }
}
