using System.Globalization;

namespace AstroForge.Core.Sessions;

/// <summary>The Moon of a night, to a few hours: enough to remember why that night was for narrowband.</summary>
public static class Moon
{
    private const double SynodicMonth = 29.530588853;
    // New Moon of 6 January 2000, 18:14 UTC.
    private static readonly DateTime NewMoon = new(2000, 1, 6, 18, 14, 0, DateTimeKind.Utc);

    /// <param name="night">The date the night starts on, yyyy-MM-dd.</param>
    /// <returns>Lit share of the disc at midnight, and whether it was growing; null for a night without a date.</returns>
    public static (double Lit, bool Growing)? Of(string? night)
    {
        if (!DateTime.TryParseExact(night, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return null;
        var age = ((DateTime.SpecifyKind(date.AddDays(1), DateTimeKind.Utc) - NewMoon).TotalDays % SynodicMonth + SynodicMonth) % SynodicMonth;
        return ((1 - Math.Cos(2 * Math.PI * age / SynodicMonth)) / 2, age < SynodicMonth / 2);
    }
}
