using static AstroForge.CrossPlatform.Text;

namespace AstroForge.App.Services;

/// <summary>Numbers, dates, sizes and durations written one way everywhere, in the culture of the interface language.</summary>
public static class UiFormat
{
    public static string Number(double value, string format = "0.##") => value.ToString(format, Culture);
    public static string Count(int count, string one, string many) => $"{count} {(count == 1 ? one : many)}";
    // The unit never goes to the next line without its number.
    public static string Celsius(double value) => $"{Number(value, "0.#").Replace("-", "−")}\u00A0°C";
    public static string Seconds(double value) => $"{Number(value)}\u00A0s";
    public static string Night(string? night) => DateTime.TryParseExact(night, "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out var date)
        ? date.ToString(date.Year == DateTime.Today.Year ? "d MMM" : "d MMM yyyy", Culture) : T("senza data", "no date");

    public static string Day(DateTime day) => day.ToString(day.Year == DateTime.Today.Year ? "d MMM" : "d MMM yyyy", Culture);

    /// <summary>"45 min", "3 h", "1 h 20 min".</summary>
    public static string Duration(double seconds)
    {
        var minutes = (int)Math.Round(Math.Max(0, seconds) / 60);
        if (minutes < 60) return $"{minutes} min";
        return minutes % 60 == 0 ? $"{minutes / 60} h" : $"{minutes / 60} h {minutes % 60:00} min";
    }

    public static string Size(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var value = (double)Math.Max(0, bytes);
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        return $"{Number(value, unit < 2 || value >= 100 ? "0" : "0.#")} {units[unit]}";
    }
}
