using System.Text.Json;
using AstroForge.Core.Analysis;
using AstroForge.Core.Demo;
using AstroForge.Core.Export;
using AstroForge.Core.Models;
using AstroForge.Core.Scanning;
using AstroForge.Core.Sessions;
using AstroForge.Core.Wbpp;

/// <summary>A second night added to a project after the first night's drive, and the library, are gone.</summary>
internal static class ExistingProjectQa
{
    public static async Task RunAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), $"AstroForge-QA-Continue-{Guid.NewGuid():N}");
        try
        {
            var demo = Path.Combine(root, "demo");
            await DemoDatasetGenerator.GenerateAsync(demo);
            var settings = new SessionSettings(TimeZoneInfo.Utc, new TimeOnly(12, 0));
            var options = new ExportPreflightOptions(MinimumReserveBytes: 0);
            var library = Path.Combine(demo, "Libreria Master");
            var output = Path.Combine(root, "out");

            var first = await new ProjectScanner().ScanAsync([Path.Combine(demo, "ASIAIR"), library], settings);
            var gone = first.Where(frame => frame.Kind == FrameKind.Light).ToArray();
            await ProjectExporter.ExecuteAsync(ProjectExporter.BuildPlan("Two Nights", output, ProjectAnalyzer.Analyze(first)), preflightOptions: options);
            Directory.Delete(Path.Combine(demo, "ASIAIR"), true);
            Directory.Delete(library, true);

            var projectRoot = Path.Combine(output, "Two_Nights");
            Assert(ExistingProject.IsProject(projectRoot) && !ExistingProject.IsProject(output), "Cartella di progetto non riconosciuta.");
            var existing = await ExistingProject.OpenAsync(projectRoot, settings);
            Assert(existing.MissingCopies == 0 && existing.Frames.Count == first.Count, $"Riletti {existing.Frames.Count} file su {first.Count}.");
            Assert(gone.All(frame => existing.KnownSources.Contains(frame.Path)), "Gli originali già copiati devono restare noti.");

            var second = await new ProjectScanner().ScanAsync([Path.Combine(demo, "NINA")], settings);
            var analysis = ProjectAnalyzer.Analyze([.. existing.Frames, .. second]);
            Assert(analysis.Ready, "Le copie di Dark e Bias del progetto devono calibrare la notte nuova.");
            var plan = ProjectExporter.BuildPlan(existing.Name, output, analysis);
            var report = await ProjectExportPreflight.AnalyzeAsync(plan, options);
            Assert(report.IsReady && report.NewFileCount == second.Count, $"Da copiare solo la notte nuova: {report.NewFileCount} su {second.Count}. {string.Join("; ", report.Findings.Where(item => item.Severity == ExportPreflightSeverity.Error).Select(item => item.Detail))}");
            await ProjectExporter.ExecuteAsync(plan, preflightOptions: options);

            using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(projectRoot, "_AstroForge", "manifest.json")));
            var sources = manifest.RootElement.GetProperty("files").EnumerateArray().Select(file => file.GetProperty("source").GetString()!).ToArray();
            Assert(sources.Length == first.Count + second.Count && sources.All(source => !source.StartsWith(projectRoot, StringComparison.OrdinalIgnoreCase)), "Il manifest deve ricordare gli originali, non le copie.");
            var instance = await File.ReadAllTextAsync(WbppInstanceGenerator.LauncherPath(WbppInstanceGenerator.Generate(plan)));
            Assert(instance.Length > 0 && Directory.EnumerateFiles(Path.Combine(projectRoot, "Light"), "*", SearchOption.AllDirectories).Count() == 16, "Il progetto deve contenere i Light di entrambe le notti.");
            Console.WriteLine("PASS: una notte aggiunta a un progetto con gli originali scollegati (copie riusate, manifest e istanza WBPP) verificata.");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private static void Assert(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
