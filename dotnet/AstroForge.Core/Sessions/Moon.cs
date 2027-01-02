using System.Globalization;

namespace AstroForge.Core.Sessions;

/// <summary>The Moon of a night, to a few hours: enough to remember why that night was for narrowband.</summary>
public static class Moon
{
    /// <param name="night">The date the night starts on, yyyy-MM-dd.</param>
    /// <returns>Lit share of the disc at midnight, and whether it was growing; null for a night without a date.</returns>
    public static (double Lit, bool Growing)? Of(string? night)
    {
        if (!DateTime.TryParseExact(night, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return null;
        var days = (date.AddDays(1) - new DateTime(2000, 1, 1, 12, 0, 0)).TotalDays;
        var sun = 280.459 + 0.98564736 * days + 1.915 * Sin(357.529 + 0.98560028 * days);
        var ahead = Longitude(days) - sun;
        return ((1 - Cos(ahead)) / 2, Sin(ahead) > 0);
    }

    /// <summary>When the Moon was above the horizon, in hours of the night's own clock: 22.5 is half past ten, 25 one in the morning. Good to a few minutes.</summary>
    /// <param name="utcOffset">Of the site's clock that night.</param>
    public static IReadOnlyList<(double From, double To)> Up(DateOnly night, double latitude, double longitude, TimeSpan utcOffset, double from, double to)
    {
        const double step = 0.25;
        var spans = new List<(double, double)>();
        var start = night.ToDateTime(TimeOnly.MinValue) - utcOffset;
        double Height(double hour) => Altitude((start.AddHours(hour) - new DateTime(2000, 1, 1, 12, 0, 0)).TotalDays, latitude, longitude);
        double? rose = Height(from) > 0 ? from : null;
        for (var hour = from; hour < to; hour += step)
        {
            var (one, other) = (Height(hour), Height(hour + step));
            if (one > 0 == other > 0) continue;
            var crossing = hour + step * one / (one - other);
            if (other > 0) rose = crossing; else if (rose is { } began) { spans.Add((began, crossing)); rose = null; }
        }
        if (rose is { } last) spans.Add((last, to));
        return spans;
    }

    private static double Sin(double degrees) => Math.Sin(degrees * Math.PI / 180);
    private static double Cos(double degrees) => Math.Cos(degrees * Math.PI / 180);

    private static double Longitude(double days)
    {
        var (anomaly, elongation) = (134.963 + 13.064993 * days, 297.85 + 12.190749 * days);
        return 218.316 + 13.176396 * days + 6.289 * Sin(anomaly) + 1.274 * Sin(2 * elongation - anomaly) + 0.658 * Sin(2 * elongation) - 0.186 * Sin(357.5 + 0.9856 * days);
    }

    // The largest terms of the Moon's motion only: a few tenths of a degree.
    private static double Altitude(double days, double latitude, double longitude)
    {
        var (along, above) = (Longitude(days), 5.128 * Sin(93.272 + 13.22935 * days));
        const double tilt = 23.44;
        var (x, y, z) = (Cos(above) * Cos(along), Cos(tilt) * Cos(above) * Sin(along) - Sin(tilt) * Sin(above), Sin(tilt) * Cos(above) * Sin(along) + Cos(tilt) * Sin(above));
        var (right, declination) = (Math.Atan2(y, x) * 180 / Math.PI, Math.Asin(z) * 180 / Math.PI);
        var turned = 280.46062 + 360.98564737 * days + longitude - right;
        return Math.Asin(Sin(latitude) * Sin(declination) + Cos(latitude) * Cos(declination) * Cos(turned)) * 180 / Math.PI;
    }
}
