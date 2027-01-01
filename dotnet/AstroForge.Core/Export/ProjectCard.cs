using System.Text.Json;

namespace AstroForge.Core.Export;

/// <summary>What a project is at a glance, read from its own small files: its frames are not opened.</summary>
public sealed record ProjectCard(string Root, string Name, double Seconds, int Lights, int Nights, DateTimeOffset? LastCapture, DateTime Updated,
    IReadOnlyList<(string Filter, double Seconds)> Filters)
{
    /// <summary>Null when the folder is not a project, or its files cannot be read.</summary>
    public static ProjectCard? Read(string root)
    {
        try
        {
            if (!ExistingProject.IsProject(root)) return null;
            var control = Path.Combine(root, "_AstroForge");
            var updated = File.GetLastWriteTimeUtc(Path.Combine(control, "manifest.json"));
            var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(root)).Replace('_', ' ');
            var statistics = Path.Combine(control, "project-statistics.json");
            if (!File.Exists(statistics)) return new(root, name, 0, 0, 0, null, updated, []);
            using var document = JsonDocument.Parse(File.ReadAllText(statistics));
            var data = document.RootElement;
            var filters = data.TryGetProperty("Filters", out var list) && list.ValueKind == JsonValueKind.Array
                ? list.EnumerateArray().Select(item => (item.GetProperty("Filter").GetString() ?? "", item.GetProperty("ExposureSeconds").GetDouble())).OrderByDescending(item => item.Item2).ToArray() : [];
            return new(root, name, Number("ExposureSeconds"), (int)Number("LightCount"), (int)Number("NightCount"),
                data.TryGetProperty("LastCapture", out var last) && last.ValueKind == JsonValueKind.String && last.TryGetDateTimeOffset(out var when) ? when : null, updated, filters);

            double Number(string key) => data.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }
}
