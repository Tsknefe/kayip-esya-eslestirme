namespace KayipEsya.Api.Services;

/// <summary>
/// Optional manual map selection; coordinates are reduced to roughly 100 m precision
/// and MUST NOT be obtained from device GPS or silently collected.
/// </summary>
public static class ReportMapCoordinateRules
{
    public static bool TryNormalize(
        double? latitude, double? longitude,
        out double? normalizedLatitude, out double? normalizedLongitude)
    {
        normalizedLatitude = null;
        normalizedLongitude = null;
        if (latitude is null && longitude is null) return true;
        if (latitude is not double lat || longitude is not double lon ||
            !double.IsFinite(lat) || !double.IsFinite(lon) ||
            lat < -90 || lat > 90 || lon < -180 || lon > 180)
            return false;
        normalizedLatitude = Math.Round(lat, 3, MidpointRounding.AwayFromZero);
        normalizedLongitude = Math.Round(lon, 3, MidpointRounding.AwayFromZero);
        return true;
    }
}
