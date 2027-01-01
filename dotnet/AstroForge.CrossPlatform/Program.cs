using AstroForge.Core.IO;
using Avalonia;
using Avalonia.Media;

namespace AstroForge.CrossPlatform;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // The self-check creates projects and saves settings: it gets an empty data folder of its own, never the person's.
        if ((args.Contains(SelfCheck.SmokeArgument) || args.Contains(SelfCheck.CaptureArgument)) && Environment.GetEnvironmentVariable(AppDataPaths.DataFolderVariable) is null)
            Environment.SetEnvironmentVariable(AppDataPaths.DataFolderVariable, Directory.CreateTempSubdirectory("AstroProjectForge-check-").FullName);
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont()
        // Inter stands in for what the interface typeface lacks: Greek letters and the signs of arcminutes and arcseconds.
        .With(new FontManagerOptions { DefaultFamilyName = "avares://AstroProjectForge/Assets/Fonts#Forge Sans", FontFallbacks = [new FontFallback { FontFamily = new("fonts:Inter#Inter") }] })
        .LogToTrace();
}
