using AstroForge.App.Services;
using AstroForge.Core.Analysis;
using AstroForge.Core.Diagnostics;
using AstroForge.Core.Equipment;
using AstroForge.Core.Export;
using AstroForge.Core.Filters;
using AstroForge.Core.IO;
using AstroForge.Core.Models;
using AstroForge.Core.Scanning;
using AstroForge.Core.Sessions;
using AstroForge.Core.Validation;
using AstroForge.Core.Wbpp;
using static AstroForge.CrossPlatform.Text;

namespace AstroForge.CrossPlatform.Project;

/// <summary>
/// The project on screen: the folders of images, what was read from them, the choices made, and the folder it becomes.
/// Knows nothing of windows; <see cref="Changed"/> says that everything shown should be read again.
/// </summary>
public sealed partial class ProjectSession
{
    private readonly StructuredEventLog _log = new();
    private readonly JsonHeaderCache _cache = new();
    private readonly HashSet<string> _excluded = new(PathIdentity.Comparer);
    private IReadOnlyList<FrameMetadata> _frames = [];
    private string? _typedName;
    private string? _typedBase;
    private bool _joined;
    private string? _keepApart;
    private int _version;
    private Task? _reading;
    private ProjectPlan? _created;

    public ProjectSession(AppState state) => State = state;

    public event Action? Changed;
    public AppState State { get; }
    public List<string> Sources { get; } = [];
    public ExistingProject? Existing { get; private set; }
    public ProjectAnalysis? Analysis { get; private set; }
    public IReadOnlyList<InstrumentProfile> Gear { get; private set; } = [];
    public int LibraryMasters { get; private set; }
    public bool IsReading { get; private set; }
    public double Progress { get; private set; }
    /// <summary>One sentence about the last thing that happened, when there is something to say.</summary>
    public string Notice { get; private set; } = "";
    public bool NoticeIsProblem { get; private set; }
    public string? CreatedRoot { get; private set; }

    public bool IsEmpty => Sources.Count == 0 && Existing is null;
    public IReadOnlyList<LightCalibrationAnalysis> Lights => Analysis?.Lights ?? [];
    public IReadOnlyList<LightCalibrationAnalysis> KeptLights => Lights.Where(item => !_excluded.Contains(item.Light.Path)).ToList();
    public int Open => KeptLights.Count(item => !(item.Flat.IsAccepted && item.Dark.IsAccepted && item.Bias.IsAccepted));
    public bool CanCreate => !IsReading && KeptLights.Count > 0 && Open == 0 && FolderName is not null && BaseFolder is not null && CreatedRoot is null;
    public bool IsNew(FrameMetadata frame) => Existing is null || !PathIdentity.IsWithin(frame.Path, Existing.Root);
    public int NewLights => KeptLights.Count(item => IsNew(item.Light));
    public bool IsExcluded(FrameMetadata frame) => _excluded.Contains(frame.Path);

    // ---- Name and place ----

    public string Name => Existing?.Name.Replace('_', ' ') ?? _typedName ?? SuggestedName;
    private string SuggestedName => Lights.Select(item => TargetOf(item.Light)).Where(name => !string.IsNullOrEmpty(name))
        .GroupBy(name => name, StringComparer.OrdinalIgnoreCase).OrderByDescending(group => group.Count()).Select(group => group.Key).FirstOrDefault() ?? "";

    // ASIAIR writes no OBJECT: the target is only in the file name ("Light_M 31_300.0s_Bin1_…").
    [System.Text.RegularExpressions.GeneratedRegex(@"^Light_(.+?)_\d+(?:\.\d+)?m?s_", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex AsiairName();
    private static string? TargetOf(FrameMetadata light) => light.ObjectName.Value?.Trim() is { Length: > 0 } target ? target
        : AsiairName().Match(light.FileName) is { Success: true } match ? match.Groups[1].Value : null;

    public string? BaseFolder => Existing is { } project ? Path.GetDirectoryName(project.Root) : _typedBase ?? State.BaseFolder;
    /// <summary>A project that was opened, or just made, stays where it is. One found by its target is only a proposal.</summary>
    public bool CanMove => (Existing is null || _joined) && CreatedRoot is null;
    /// <summary>The project already exists and these images join it because the target is the same.</summary>
    public bool Joined => _joined && Existing is not null;
    private string? FolderName
    {
        get
        {
            if (Existing is not null) return Existing.Name;
            try { return string.IsNullOrWhiteSpace(Name) ? null : ProjectExporter.FolderName(Name); }
            catch (ArgumentException) { return null; }
        }
    }
    public string? TargetFolder => Existing?.Root ?? (BaseFolder is { } parent && FolderName is { } name ? Path.Combine(parent, name) : null);

    public async Task RenameAsync(string name)
    {
        name = name.Trim();
        if (!CanMove || name == Name) return;
        Detach();
        _typedName = name.Length == 0 ? null : name;
        await PlaceAsync();
    }

    public async Task SetBaseFolderAsync(string folder)
    {
        folder = folder.Trim().Trim('"');
        if (!CanMove || folder.Length == 0 || (BaseFolder is { } now && PathIdentity.Equals(now, folder))) return;
        if (!Path.IsPathFullyQualified(folder) || folder.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
        {
            Say(T("Scrivi il percorso intero della cartella, per esempio E:\\immagini.", "Write the whole path of the folder, for example E:\\images."), true);
            return;
        }
        Detach();
        State.BaseFolder = _typedBase = folder;
        Save();
        await PlaceAsync();
    }

    /// <summary>Lets go of the project proposed by its target, keeping the name and the place that were on screen.</summary>
    private void Detach()
    {
        _keepApart = null;
        if (Existing is null) return;
        _typedName ??= Name;
        _typedBase = BaseFolder;
        Existing = null;
        _joined = false;
        _detached = true;
    }
    private bool _detached;

    private async Task PlaceAsync()
    {
        Say("");
        // The frames on screen include the copies of the project just left: they have to be read again.
        if (_detached) { _detached = false; await ReadAsync(); return; }
        await JoinExistingAsync();
        Refresh();
    }

    public void SetResultsFolder(bool create, string name)
    {
        name = name.Trim();
        if (create == State.CreatePixInsightOutputFolder && name == State.PixInsightOutputFolderName) return;
        State.CreatePixInsightOutputFolder = create;
        if (name.Length > 0) State.PixInsightOutputFolderName = name;
        Save();
        Refresh();
    }

    // ---- Input ----

    /// <summary>Folders and files dropped or chosen: a project folder is opened, anything else is added to the project on screen.</summary>
    public async Task AddAsync(IEnumerable<string> paths, DropTarget target = DropTarget.Captures)
    {
        var dropped = paths.ToList();
        if (target == DropTarget.Captures && dropped.Select(ProjectRootOf).FirstOrDefault(root => root is not null) is { } project)
        {
            await OpenAsync(project);
            return;
        }
        var plan = DroppedItems.Plan(dropped, target);
        if (plan.Accepted == 0)
        {
            Say(T("Qui servono cartelle, o file FITS e XISF.", "This needs folders, or FITS and XISF files."), true);
            return;
        }
        if (CreatedRoot is not null) await StartFromCreatedAsync();
        foreach (var path in plan.Paths)
            if (target == DropTarget.MasterLibrary) AddLibrary(path);
            else if (!Sources.Contains(path, PathIdentity.Comparer)) Sources.Add(path);
        await ReadAsync();
    }

    public async Task RemoveSourceAsync(string path) { Sources.RemoveAll(item => PathIdentity.Equals(item, path)); await ReadAsync(); }

    public async Task RemoveLibraryAsync(string path)
    {
        State.MasterLibraries.RemoveAll(item => PathIdentity.Equals(item.Path, path));
        Save();
        await ReadAsync();
    }

    public async Task OpenAsync(string root)
    {
        Reset();
        if (!ExistingProject.IsProject(root))
        {
            Say(T($"Non trovo {root}. È stato spostato, o il disco non è collegato?", $"{root} is not there. Was it moved, or is the drive not connected?"), true);
            return;
        }
        try { Existing = await ExistingProject.OpenAsync(root, Settings, cache: _cache); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
        {
            Fail("AF-PROJECT-OPEN-001", exception, T("Il progetto non si apre", "The project cannot be opened"));
            return;
        }
        Remember(root);
        await ReadAsync();
    }

    public void Clear() { Reset(); Refresh(); }

    /// <summary>Stop adding to the project found under the same name and make a separate one.</summary>
    public async Task KeepApartAsync()
    {
        if (Existing is null) return;
        var root = Existing.Root;
        _typedBase = BaseFolder;
        var name = Name;
        Existing = null;
        _joined = false;
        _keepApart = root;
        var number = 2;
        while (BaseFolder is { } parent && Directory.Exists(Path.Combine(parent, ProjectExporter.FolderName($"{name} {number}")))) number++;
        _typedName = $"{name} {number}";
        await ReadAsync();
    }

    private void Reset()
    {
        _version++;
        Sources.Clear();
        _excluded.Clear();
        _frames = [];
        _typedName = _typedBase = _keepApart = null;
        _joined = false;
        _created = null;
        Existing = null;
        Analysis = null;
        Gear = [];
        CreatedRoot = null;
        Notice = "";
        NoticeIsProblem = false;
    }

    private async Task StartFromCreatedAsync()
    {
        var root = CreatedRoot!;
        Reset();
        Existing = await ExistingProject.OpenAsync(root, Settings, cache: _cache);
    }

    private static string? ProjectRootOf(string path)
    {
        if (ExistingProject.IsProject(path)) return path;
        // "Sh2 232\Sh2_232": 1.x left the project one level below the folder people made for it.
        if (!Directory.Exists(path)) return null;
        try
        {
            var inside = Directory.EnumerateDirectories(path).Where(ExistingProject.IsProject).Take(2).ToList();
            return inside.Count == 1 ? inside[0] : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return null; }
    }

    private void AddLibrary(string path)
    {
        if (State.MasterLibraries.Any(item => PathIdentity.Equals(item.Path, path))) return;
        State.MasterLibraries.Add(new() { Name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path)), Path = path, Priority = State.MasterLibraries.Count + 1 });
        Save();
    }

    // ---- Reading ----

    private SessionSettings Settings => new(TimeZoneInfo.Local, new TimeOnly(Math.Clamp(State.SessionBoundaryHour, 0, 23), 0));

    /// <summary>Reads everything again. A change made while reading makes the result stale, so it is read once more.</summary>
    public async Task ReadAsync()
    {
        _version++;
        if (_reading is { IsCompleted: false } running) { await running; return; }
        _reading = ReadUntilCurrentAsync();
        await _reading;
    }

    private async Task ReadUntilCurrentAsync()
    {
        IsReading = true;
        Notice = "";
        NoticeIsProblem = false;
        CreatedRoot = null;
        try
        {
            int version;
            do
            {
                version = _version;
                Progress = 0;
                Refresh();
                await ReadOnceAsync();
            }
            while (version != _version);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Fail("AF-SCAN-001", exception, T("Lettura non riuscita", "Reading failed"));
        }
        finally
        {
            IsReading = false;
            Refresh();
        }
    }

    private async Task ReadOnceAsync()
    {
        if (IsEmpty) { _frames = []; Analysis = null; Gear = []; return; }
        using var operation = _log.BeginOperation("Lettura", "AF-SCAN-START", "Lettura avviata");
        var settings = Settings;
        var libraries = State.MasterLibraries.Where(item => item.Enabled && Directory.Exists(item.Path)).OrderBy(item => item.Priority).ToList();
        var sources = Sources.ToList();
        var progress = new Progress<ScanProgress>(item => { Progress = item.Total == 0 ? 0 : (double)item.Completed / item.Total; Refresh(); });
        // Enumerating a slow drive is synchronous: keep it off the interface thread.
        var (images, masters) = await Task.Run(async () =>
        {
            var scanner = new ProjectScanner();
            var found = await scanner.ScanAsync(sources, settings, progress, cache: _cache);
            return (found, await scanner.ScanAsync(libraries.Select(item => item.Path), settings, cache: _cache));
        });

        // A folder that holds nothing but Masters is a library: it is worth remembering for every project.
        foreach (var source in sources.Where(Directory.Exists))
        {
            var inside = images.Where(frame => PathIdentity.IsWithin(frame.Path, source)).ToList();
            if (inside.Count == 0 || inside.Any(frame => !frame.IsMaster || frame.Kind is not (FrameKind.Dark or FrameKind.Bias or FrameKind.DarkFlat))) continue;
            Sources.Remove(source);
            AddLibrary(source);
            _version++;
            Say(T($"“{Path.GetFileName(source)}” contiene solo Master: ora è la tua libreria.", $"“{Path.GetFileName(source)}” holds only masters: it is now your library."));
        }

        var known = Existing?.KnownSources;
        // The project is read again too: matching writes on the frames it is given.
        if (Existing is { } project) Existing = await ExistingProject.OpenAsync(project.Root, settings, cache: _cache);
        var fresh = images.Where(frame => known?.Contains(frame.Path) != true).ToList();
        foreach (var library in libraries) LibraryMetadataResolver.Apply(masters, library.Path, library.Priority);
        _frames = (Existing?.Frames ?? []).Concat(masters).Concat(fresh).DistinctBy(frame => frame.Path, PathIdentity.Comparer).ToList();
        foreach (var frame in _frames)
            if (State.Overrides.TryGetValue(frame.Path, out var saved)) { saved.ApplyTo(frame); FrameValidator.Revalidate(frame); }
        ProjectMetadataDefaultsResolver.Apply(_frames, new(State.ProjectDefaultGain, State.ProjectDefaultOffset, State.ProjectDefaultTemperatureC));
        LibraryMasters = masters.Count;
        Match();
        if (Lights.Count == 0 && sources.Count > 0 && Existing is null)
            Say(images.Count == 0 ? T("Nessun file FITS o XISF in questa cartella.", "No FITS or XISF files in this folder.") : T("Nessun Light tra questi file.", "No Lights among these files."), true);
        else if (known is not null && images.Count > 0 && fresh.Count == 0)
            Say(T("Questi file sono già nel progetto.", "These files are already in the project."));
        operation.Complete("AF-SCAN-OK", $"Lettura completata: {_frames.Count} file, {Open} Light da completare");
        await JoinExistingAsync();
    }

    /// <summary>A night whose target already has a project goes into it, unless told otherwise.</summary>
    private async Task JoinExistingAsync()
    {
        if (Existing is not null || Lights.Count == 0 || FolderName is not { } folder) return;
        // A place chosen for this project is an order: a project of the same name somewhere else does not override it.
        var candidates = _typedBase is not null ? [] : State.RecentProjects.Where(root => string.Equals(Path.GetFileName(root), folder, StringComparison.OrdinalIgnoreCase));
        if (BaseFolder is { } parent) candidates = candidates.Append(Path.Combine(parent, folder)).Append(Path.Combine(parent, Name, folder));
        var root = candidates.FirstOrDefault(path => !PathIdentity.Equals(path, _keepApart) && ExistingProject.IsProject(path));
        if (root is null) return;
        Existing = await ExistingProject.OpenAsync(root, Settings, cache: _cache);
        _joined = true;
        if (IsReading) _version++;
        else await ReadAsync();
    }

    private void Match()
    {
        PhysicalCameraResolver.Apply(_frames, EquipmentFor);
        PhysicalFilterResolver.Apply(_frames, WheelFor);
        Analysis = ProjectAnalyzer.Analyze(_frames);
        Gear = InstrumentProfile.Setups(_frames).Select(setup => InstrumentProfile.Build(_frames, WheelFor, EquipmentFor, setup: setup)).OfType<InstrumentProfile>().ToList();
    }

    private IReadOnlyDictionary<string, string>? WheelFor(string camera) => State.FilterWheelProfiles.GetValueOrDefault(camera);
    private EquipmentOverride? EquipmentFor(string key) => State.EquipmentProfiles.GetValueOrDefault(key);

    // ---- Choices ----

    public FilterIdentity FilterOf(FrameMetadata frame)
    {
        var camera = EquipmentRecognizer.Camera(frame.RawCameraName ?? frame.Camera.Value);
        return FilterRecognizer.Recognize(frame.FilterName.HasOverride ? frame.FilterName.Value : frame.RawFilterName ?? frame.FilterName.Value, camera.IsColor, WheelFor(PhysicalFilterResolver.CameraKey(frame)));
    }

    /// <summary>What a name on the wheel really is, for this camera in every project; null goes back to the automatic answer.</summary>
    public async Task SetFilterAsync(FrameMetadata frame, string? catalogId)
    {
        var camera = PhysicalFilterResolver.CameraKey(frame);
        if (!State.FilterWheelProfiles.TryGetValue(camera, out var wheel)) State.FilterWheelProfiles[camera] = wheel = new(StringComparer.OrdinalIgnoreCase);
        var name = FilterRecognizer.Normalize((frame.FilterName.HasOverride ? frame.FilterName.Value : frame.RawFilterName ?? frame.FilterName.Value) ?? "");
        if (catalogId is null) wheel.Remove(name); else wheel[name] = catalogId;
        Save();
        await ReadAsync();
    }

    public async Task SetGearAsync(InstrumentProfile gear, EquipmentOverride value)
    {
        // Camera and pixel belong to the camera; optics and reducer to the train they were used in.
        if (gear.Setup is { IsPrimary: false } setup)
        {
            var camera = (EquipmentFor(setup.CameraKey) ?? new()) with { CameraId = value.CameraId, CameraName = value.CameraName, CameraType = value.CameraType, PixelUm = value.PixelUm };
            Put(setup.CameraKey, camera);
            Put(setup.Key, value with { CameraId = null, CameraName = null, CameraType = null, PixelUm = null });
        }
        else Put(gear.CameraKey, value);
        Save();
        await ReadAsync();

        void Put(string key, EquipmentOverride equipment) { if (equipment.IsEmpty) State.EquipmentProfiles.Remove(key); else State.EquipmentProfiles[key] = equipment; }
    }

    /// <summary>Uses <paramref name="candidate"/> for these Lights; null gives the choice back to the app.</summary>
    public async Task ChooseAsync(FrameKind kind, IReadOnlyList<FrameMetadata> lights, FrameMetadata? candidate)
    {
        var changed = new List<FrameMetadata>(lights);
        if (kind == FrameKind.Flat)
        {
            string? id = null;
            if (candidate is not null && Analysis?.FlatGroups.FirstOrDefault(item => PathIdentity.Equals(item.Representative.Path, candidate.Path)) is { } group)
            {
                id = string.IsNullOrWhiteSpace(candidate.FlatSetId.Value) ? group.Id : candidate.FlatSetId.Value;
                foreach (var flat in group.Frames) Edit(flat, value => { value.HasFlatSet = true; value.FlatSet = id; });
            }
            foreach (var light in lights) Edit(light, value => { value.HasFlatSet = id is not null; value.FlatSet = id; });
        }
        else
            foreach (var light in lights)
                Edit(light, value =>
                {
                    if (kind == FrameKind.Dark) { value.HasManualDark = candidate is not null; value.ManualDarkPath = candidate?.Path; }
                    else { value.HasManualBias = candidate is not null; value.ManualBiasPath = candidate?.Path; }
                });
        Save();
        await ReadAsync();

        void Edit(FrameMetadata frame, Action<FrameOverrides> change)
        {
            if (!State.Overrides.TryGetValue(frame.Path, out var value)) value = new();
            change(value);
            if (value.IsEmpty) State.Overrides.Remove(frame.Path); else State.Overrides[frame.Path] = value;
        }
    }

    /// <summary>Corrects what the files say about themselves; the files stay as they are.</summary>
    public async Task CorrectAsync(IEnumerable<FrameMetadata> frames, Action<FrameOverrides> change)
    {
        foreach (var frame in frames)
        {
            if (!State.Overrides.TryGetValue(frame.Path, out var value)) value = new();
            change(value);
            if (value.IsEmpty) State.Overrides.Remove(frame.Path); else State.Overrides[frame.Path] = value;
        }
        Save();
        await ReadAsync();
    }

    public async Task ReadFromScratchAsync()
    {
        _cache.Clear();
        await ReadAsync();
    }

    public void Include(IEnumerable<FrameMetadata> lights, bool include)
    {
        foreach (var light in lights) if (include) _excluded.Remove(light.Path); else _excluded.Add(light.Path);
        CreatedRoot = null;
        Refresh();
    }

    // ---- Creating the project ----

    public (int Files, long Bytes)? ToCopy()
    {
        if (!CanCreate) return null;
        try
        {
            var files = BuildPlan().Files.Where(file => IsNew(file.Frame) && Existing?.KnownSources.Contains(file.Frame.Path) != true).ToList();
            return (files.Count, files.Sum(file => new FileInfo(file.Frame.Path).Length));
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException) { return null; }
    }

    private ProjectPlan BuildPlan() => ProjectExporter.BuildPlan(FolderName!, BaseFolder!, Analysis!.Without(_excluded), pixInsightOutputFolderName: State.CreatePixInsightOutputFolder ? State.PixInsightOutputFolderName : null);

    public async Task CreateAsync(IProgress<ExportProgress> progress, ExportExecutionControl control, CancellationToken cancellationToken)
    {
        using var operation = _log.BeginOperation("Creazione progetto", "AF-EXPORT-START", "Copia avviata");
        try
        {
            var plan = BuildPlan();
            var options = new ExportPreflightOptions(State.ExportMarginPercent, (long)(State.ExportMinimumReserveGiB * 1024 * 1024 * 1024), SourceRoots: Sources.Where(Directory.Exists).ToList());
            Directory.CreateDirectory(BaseFolder!);
            var output = await Task.Run(() => ProjectExporter.ExecuteAsync(plan, progress, cancellationToken, control, preflightOptions: options), cancellationToken);
            await Task.Run(() => WbppInstanceGenerator.Generate(plan), cancellationToken);
            _created = plan;
            CreatedRoot = output;
            Remember(output);
            Say("");
            operation.Complete("AF-EXPORT-OK", $"Copia completata: {plan.Files.Count} file");
        }
        catch (OperationCanceledException)
        {
            operation.Complete("AF-EXPORT-CANCELLED", "Copia interrotta");
            Say(T("Copia interrotta. Riprende da qui la prossima volta.", "Copy stopped. It picks up from here next time."));
        }
        catch (ExportPreflightException exception)
        {
            operation.Fail("AF-EXPORT-BLOCKED", string.Join(", ", exception.Report.Findings.Where(item => item.Severity == ExportPreflightSeverity.Error).Select(item => item.Code).Distinct()), exception);
            Say(Explain(exception.Report), true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            operation.Fail("AF-EXPORT-001", "Copia non completata", exception);
            Say($"{T("La copia si è fermata", "The copy stopped")}: {exception.Message}", true);
        }
        Refresh();
    }

    private static string Explain(ExportPreflightReport report)
    {
        var errors = report.Findings.Where(item => item.Severity == ExportPreflightSeverity.Error).ToList();
        var first = errors[0];
        var count = errors.Count(item => item.Code == first.Code);
        return T("Non ho copiato nulla. ", "Nothing was copied. ") + first.Code switch
        {
            "space.insufficient" => T($"Spazio insufficiente: servono {UiFormat.Size(report.RequiredFreeBytes)}, liberi {UiFormat.Size(report.AvailableFreeBytes ?? 0)}.",
                $"Not enough space: {UiFormat.Size(report.RequiredFreeBytes)} needed, {UiFormat.Size(report.AvailableFreeBytes ?? 0)} free."),
            "source.missing" or "source.unreadable" => T($"{count} file non si leggono: il disco è collegato?", $"{count} files cannot be read: is the drive connected?"),
            "destination.unmanaged" => T("Esiste già una cartella con questo nome, e non è un progetto. Cambia nome.", "A folder with this name already exists, and it is not a project. Change the name."),
            "destination.overlap" or "source.inside_destination" => T("Il progetto finirebbe dentro la cartella delle immagini. Scegli un altro posto.", "The project would end up inside the images folder. Choose another place."),
            "update.manifest_conflict" or "update.size_conflict" or "update.hash_conflict" => T($"{count} file sono cambiati dopo l’ultima copia.", $"{count} files changed since the last copy."),
            _ => $"{first.Title}. {first.Detail}"
        };
    }

    public void OpenInPixInsight()
    {
        try
        {
            if (CreatedRoot is null) return;
            PixInsightLauncher.Open(WbppInstanceGenerator.Generate(_created!));
            Say(T("PixInsight si sta aprendo con WBPP pronto. Controlla la scheda Calibration, poi premi Run.", "PixInsight is opening with WBPP filled in. Check the Calibration tab, then press Run."));
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Fail("AF-WBPP-001", exception, T("PixInsight non si apre", "PixInsight does not open"));
        }
    }

    // ---- Shared ----

    public void Refresh() => Changed?.Invoke();
    public void Save()
    {
        try { AppStateStore.Save(State); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { Fail("AF-STATE-001", exception, T("Impostazioni non salvate", "Settings not saved")); }
    }
    public void Say(string text, bool problem = false) { Notice = text; NoticeIsProblem = problem; Refresh(); }
    public void Fail(string code, Exception exception, string text)
    {
        _log.Write("Error", code, text, exception);
        Say($"{text}: {exception.Message}", true);
    }

    private void Remember(string root)
    {
        State.RecentProjects.RemoveAll(item => PathIdentity.Equals(item, root));
        State.RecentProjects.Insert(0, root);
        if (State.RecentProjects.Count > 12) State.RecentProjects.RemoveRange(12, State.RecentProjects.Count - 12);
        Save();
    }
}
