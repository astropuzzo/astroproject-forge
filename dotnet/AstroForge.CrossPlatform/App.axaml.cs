using System.Text.Json;
using AstroForge.Core.Diagnostics;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using static AstroForge.CrossPlatform.Text;

namespace AstroForge.CrossPlatform;

public sealed partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var args = desktop.Args ?? [];
            var window = new MainWindow();
            desktop.MainWindow = window;
            if (args.Contains(SelfCheck.SmokeArgument) || args.Contains(SelfCheck.CaptureArgument))
                window.Opened += async (_, _) => desktop.Shutdown(await SelfCheck.RunAsync(window, args));
            else
            {
                // An unexpected error is logged and shown; the project on screen survives it. The self-check lets it crash instead.
                Dispatcher.UIThread.UnhandledException += (_, error) =>
                {
                    error.Handled = true;
                    ((desktop.MainWindow as MainWindow) ?? window).Session.Fail("AF-UNHANDLED-001", error.Exception, T("Errore inatteso", "Unexpected error"));
                };
                window.Opened += async (_, _) => await StartAsync(window, args);
            }
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static async Task StartAsync(MainWindow window, string[] args)
    {
        var session = window.Session;
        var paths = args.Where(arg => !arg.StartsWith("--") && (File.Exists(arg) || Directory.Exists(arg))).SelectMany(Expand).ToList();
        if (paths.Count > 0) await session.AddAsync(paths);
        if (!session.State.CheckForUpdates) return;
        await window.Updates.LookAsync();
        // The button at the top says it too; these words are for whoever has just opened the app.
        if (window.Updates is { Available: { } version } updates && session.Notice.Length == 0 && session.IsEmpty)
            session.Say(updates.IsReady ? T($"La {version} è pronta: la installi dal pulsante in alto.", $"{version} is ready: install it from the button at the top.") : T($"È uscita la {version}: la scarichi dal pulsante in alto.", $"{version} is out: download it from the button at the top."));
    }

    /// <summary>A 1.x project file only pointed at folders: open those.</summary>
    private static IEnumerable<string> Expand(string path)
    {
        if (!path.EndsWith(".astroforge", StringComparison.OrdinalIgnoreCase)) return [path];
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            return document.RootElement.GetProperty("SourcePaths").EnumerateArray().Select(item => item.GetString()!).Where(Path.Exists).ToList();
        }
        catch (Exception exception) when (exception is JsonException or IOException or KeyNotFoundException or InvalidOperationException) { return []; }
    }
}
