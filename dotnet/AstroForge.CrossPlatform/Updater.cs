using System.Diagnostics;
using AstroForge.App.Services;
using AstroForge.Core.IO;
using AstroForge.Core.Releases;
using AstroForge.CrossPlatform.Project;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using static AstroForge.CrossPlatform.Text;

namespace AstroForge.CrossPlatform;

/// <summary>Looks for a new version and installs it. The download is checked (size, SHA-256) by the update service.</summary>
public sealed class Updater(ProjectSession session)
{
    private readonly UpdateService _service = new();
    private ReleaseManifest? _found;
    public string? Available => _found?.Version;

    public async Task<bool> LookAsync()
    {
        var channel = Enum.TryParse<ReleaseChannel>(session.State.UpdateChannel, true, out var value) ? value : ReleaseChannel.Stable;
        var decision = await _service.CheckChannelAsync(ReleaseIdentity.Version, channel);
        _found = decision.IsAvailable ? decision.Manifest : null;
        return decision.IsAvailable;
    }

    /// <summary>First press looks, second installs. Returns what to tell the person.</summary>
    public async Task<string> RunAsync(IProgress<double> progress)
    {
        try
        {
            if (_found is null) return await LookAsync() ? T($"È uscita la {Available}.", $"{Available} is out.") : T($"Hai già l’ultima versione ({ReleaseIdentity.Version}).", $"You have the latest version ({ReleaseIdentity.Version}).");
            var folder = AppDataPaths.Combine("Updates");
            Directory.CreateDirectory(folder);
            var path = await _service.DownloadVerifiedAsync(_found.Installer, Path.Combine(folder, _found.Installer.FileName), progress, requireAuthenticode: OperatingSystem.IsWindows() && _found.Signed);
            if (!OperatingSystem.IsWindows())
            {
                MainWindow.OpenPath(path);
                return T("Scaricato. Completa l’installazione nella finestra che si è aperta.", "Downloaded. Finish the installation in the window that opened.");
            }
            // /SILENT keeps the installer's own progress window; it reopens the app with --updated (installer/AstroProjectForge.iss).
            var start = new ProcessStartInfo(path) { UseShellExecute = true };
            foreach (var argument in new[] { "/SP-", "/SILENT", "/NORESTART", "/CLOSEAPPLICATIONS", "/FORCECLOSEAPPLICATIONS", "/APFUPDATE=1", "/APFVISIBLE=1", $"/LOG={Path.Combine(folder, "installer.log")}" }) start.ArgumentList.Add(argument);
            if (Process.Start(start) is null) throw new InvalidOperationException(T("L’installazione non è partita.", "The installer did not start."));
            (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
            return "";
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or InvalidDataException or InvalidOperationException or OperationCanceledException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return T($"Aggiornamento non riuscito: {exception.Message}", $"The update failed: {exception.Message}");
        }
    }
}
