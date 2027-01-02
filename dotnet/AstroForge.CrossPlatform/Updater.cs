using System.Diagnostics;
using System.Security.Cryptography;
using AstroForge.App.Services;
using AstroForge.Core.Diagnostics;
using AstroForge.Core.IO;
using AstroForge.Core.Releases;
using AstroForge.CrossPlatform.Project;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using static AstroForge.CrossPlatform.Text;

namespace AstroForge.CrossPlatform;

/// <summary>Looks for a new version, downloads it by itself when allowed to, and installs it only when asked. Every download is checked (size, SHA-256) by the update service.</summary>
public sealed class Updater(ProjectSession session, UpdateService? service = null)
{
    private readonly UpdateService _service = service ?? new();
    private ReleaseManifest? _found;
    private string? _ready;
    private Task<bool>? _fetching;

    public string? Available => _found?.Version;
    /// <summary>Downloaded and checked: one press installs it.</summary>
    public bool IsReady => _ready is not null;
    public bool IsFetching => _fetching is { IsCompleted: false };
    public double Progress { get; private set; }
    /// <summary>What went wrong last, or nothing.</summary>
    public string Problem { get; private set; } = "";
    public string? NotesUrl => _found?.ReleaseNotesUrl is { } url && url.StartsWith("https://github.com/astropuzzo/", StringComparison.OrdinalIgnoreCase) ? url : null;
    /// <summary>Always on the thread it was called from.</summary>
    public event Action? Changed;

    private static string Folder => AppDataPaths.Combine("Updates");

    /// <summary>Looks, and downloads what it finds when the settings say so. False when there was no answer.</summary>
    public async Task<bool> LookAsync()
    {
        Problem = "";
        try
        {
            var channel = Enum.TryParse<ReleaseChannel>(session.State.UpdateChannel, true, out var value) ? value : ReleaseChannel.Stable;
            var decision = await _service.CheckChannelAsync(ReleaseIdentity.Version, channel);
            if (!decision.IsAvailable) (_found, _ready) = (null, null);
            else if (_found?.Installer.Sha256 != decision.Manifest.Installer.Sha256)
            {
                // Downloaded the last time and not installed yet: no need to do it again.
                _found = decision.Manifest;
                var path = PathOf(_found);
                _ready = await Task.Run(() => Matches(path, _found.Installer.Sha256)) ? path : null;
            }
        }
        catch (Exception exception) when (Expected(exception)) { return Failed(exception); }
        Changed?.Invoke();
        return !session.State.DownloadUpdates || _found is null || _ready is not null || await FetchAsync();
    }

    public Task<bool> FetchAsync() => IsFetching ? _fetching! : _fetching = Fetch();

    private async Task<bool> Fetch()
    {
        if (_found is not { } found || _ready is not null) return true;
        (Problem, Progress) = ("", 0);
        // The task must be known before anyone is told about it.
        await Task.Yield();
        Changed?.Invoke();
        try
        {
            Directory.CreateDirectory(Folder);
            var path = await _service.DownloadVerifiedAsync(found.Installer, PathOf(found), new Progress<double>(value => { if (value - Progress < 1) return; Progress = value; Changed?.Invoke(); }), requireAuthenticode: OperatingSystem.IsWindows() && found.Signed);
            _ready = path;
            foreach (var old in Directory.EnumerateFiles(Folder, "AstroProjectForge-*").Where(file => !PathIdentity.Comparer.Equals(file, path)).ToList())
                try { File.Delete(old); } catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
        }
        catch (Exception exception) when (Expected(exception)) { _fetching = null; return Failed(exception); }
        _fetching = null;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Closes the app and installs. Returns what to tell the person when it could not.</summary>
    public async Task<string> InstallAsync()
    {
        if (_found is not { } found || _ready is not { } path) return "";
        try
        {
            // It may have been lying there for days.
            if (!await Task.Run(() => Matches(path, found.Installer.Sha256))) { _ready = null; Changed?.Invoke(); return T("Il file scaricato non è più integro: scaricalo di nuovo.", "The downloaded file is damaged: download it again."); }
            if (!OperatingSystem.IsWindows())
            {
                MainWindow.OpenPath(path);
                return T("Completa l’installazione nella finestra che si è aperta.", "Finish the installation in the window that opened.");
            }
            // /SILENT keeps the installer's own progress window; it reopens the app with --updated (installer/AstroProjectForge.iss).
            var start = new ProcessStartInfo(path) { UseShellExecute = true };
            foreach (var argument in new[] { "/SP-", "/SILENT", "/NORESTART", "/CLOSEAPPLICATIONS", "/FORCECLOSEAPPLICATIONS", "/APFUPDATE=1", "/APFVISIBLE=1", $"/LOG={Path.Combine(Folder, "installer.log")}" }) start.ArgumentList.Add(argument);
            if (Process.Start(start) is null) throw new InvalidOperationException(T("L’installazione non è partita.", "The installer did not start."));
            (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
            return "";
        }
        catch (Exception exception) when (Expected(exception)) { return T($"Aggiornamento non riuscito: {exception.Message}", $"The update failed: {exception.Message}"); }
    }

    private static string PathOf(ReleaseManifest found) => Path.Combine(Folder, found.Installer.FileName);

    private static bool Matches(string path, string sha256)
    {
        try
        {
            if (!File.Exists(path)) return false;
            using var file = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(file)).Equals(sha256, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return false; }
    }

    private bool Failed(Exception exception)
    {
        new StructuredEventLog().Write("Warning", "AF-UPDATE-CHECK-001", "Aggiornamento non riuscito", exception);
        Problem = exception is HttpRequestException or OperationCanceledException ? T("Non riesco a raggiungere GitHub. Riprova quando c’è rete.", "GitHub cannot be reached. Try again when there is a connection.") : T($"Aggiornamento non riuscito: {exception.Message}", $"The update failed: {exception.Message}");
        Changed?.Invoke();
        return false;
    }

    private static bool Expected(Exception exception) => exception is HttpRequestException or IOException or InvalidDataException or InvalidOperationException or OperationCanceledException or UnauthorizedAccessException or CryptographicException or System.Text.Json.JsonException or System.ComponentModel.Win32Exception;
}
