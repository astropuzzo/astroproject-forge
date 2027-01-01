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
using AstroForge.Core.Targets;
using AstroForge.Core.Validation;
using AstroForge.Core.Wbpp;
using static AstroForge.CrossPlatform.Text;

namespace AstroForge.CrossPlatform.Project;

/// <summary>One of the objects found in the folders, as the switch above the nights shows it.</summary>
public sealed record TargetChoice(string Key, string Name, double Seconds, int Lights, bool Chosen, bool Made)
{
    public string Hours => UiFormat.Duration(Seconds);
}

/// <summary>
/// The project on screen: the folders of images, what was read from them, the choices made, and the folder it becomes. Folders often hold
/// more than one object; each is a project of its own, and one at a time is on screen.
/// Knows nothing of windows; <see cref="Changed"/> says that everything shown should be read again.
/// </summary>
public sealed class ProjectSession
{
    /// <summary>What was decided for one object.</summary>
    private sealed class Choices
    {
        public string? Name, Base, KeepApart, Created;
        public ProjectPlan? Plan;
        public bool Made;
    }
    private readonly StructuredEventLog _log = new();
    private readonly JsonHeaderCache _cache = new();
    private readonly HashSet<string> _excluded = new(PathIdentity.Comparer);
    private readonly Dictionary<string, Choices> _choices = [];
    private IReadOnlyList<FrameMetadata> _frames = [];
    private IReadOnlyList<LightCalibrationAnalysis> _lights = [];
    private string? _target;
    /// <summary>Another object has been chosen and is being read: until it is here, the one on screen stays whole.</summary>
    private string? _wanted;
    private Choices? _carried;
    private bool _joined;
    private int _version;
    private Task? _reading;

    public ProjectSession(AppState state) => State = state;

    public event Action? Changed;
    /// <summary>Images read so far, with what was found in them since the last time.</summary>
    public event Action<ScanProgress>? Read;
    public AppState State { get; }
    public List<string> Sources { get; } = [];
    public ExistingProject? Existing { get; private set; }
    /// <summary>Everything read, whatever the object: Flats and Masters serve them all.</summary>
    public ProjectAnalysis? Analysis { get; private set; }
    public IReadOnlyList<TargetGroup> Targets { get; private set; } = [];
    public TargetGroup? Target => _target == Together ? new(Together, "", Targets.SelectMany(target => target.Lights).ToList(), null, null, false) : Targets.FirstOrDefault(target => target.Key == _target) ?? Targets.FirstOrDefault();
    /// <summary>Stands for every object at once: one project for all of them, told apart in WBPP by the TARGET keyword.</summary>
    private const string Together = "*";
    /// <summary>The folders held files PixInsight had already worked on; they were left out.</summary>
    public bool LeftProcessedOut { get; private set; }
    public IReadOnlyList<InstrumentProfile> Gear { get; private set; } = [];
    /// <summary>Frames that name a filter and are kept in the folder of another: worth a question.</summary>
    public IReadOnlyList<FilterDoubt> Doubts { get; private set; } = [];
    public int LibraryMasters { get; private set; }
    public bool IsReading { get; private set; }
    public double Progress { get; private set; }
    /// <summary>One sentence about the last thing that happened, when there is something to say.</summary>
    public string Notice { get; private set; } = "";
    public bool NoticeIsProblem { get; private set; }
    public string? CreatedRoot { get => Mine.Created; private set => Mine.Created = value; }
    private Choices Mine => _choices.TryGetValue(_target ?? "", out var choices) ? choices : _choices[_target ?? ""] = new();

    public bool IsEmpty => Sources.Count == 0 && Existing is null;
    /// <summary>The Lights of the object on screen.</summary>
    public IReadOnlyList<LightCalibrationAnalysis> Lights => _lights;
    public IReadOnlyList<LightCalibrationAnalysis> KeptLights => Lights.Where(item => !_excluded.Contains(item.Light.Path)).ToList();
    public int Open => KeptLights.Count(item => !(item.Flat.IsAccepted && item.Dark.IsAccepted && item.Bias.IsAccepted));
    public bool CanCreate => !IsReading && KeptLights.Count > 0 && Open == 0 && FolderName is not null && BaseFolder is not null && CreatedRoot is null;
    public bool IsNew(FrameMetadata frame) => Existing is null || !PathIdentity.IsWithin(frame.Path, Existing.Root);
    public int NewLights => KeptLights.Count(item => IsNew(item.Light));
    public bool IsExcluded(FrameMetadata frame) => _excluded.Contains(frame.Path);

    public IReadOnlyList<TargetChoice> TargetChoices => Targets.Select(target => new TargetChoice(target.Key, target.Name.Length > 0 ? TargetName.Display(target.Name) : T("Senza nome", "No name"), target.Seconds, target.Lights.Count,
        target.Key == (_wanted ?? Target?.Key), IsMade(target.Key))).Concat(Targets.Count > 1 && Existing is null ? [new TargetChoice(Together, T("Tutti insieme", "All together"), Targets.Sum(target => target.Seconds), Targets.Sum(target => target.Lights.Count), (_wanted ?? _target) == Together, IsMade(Together))] : []).ToList();
    /// <summary>The files are being read for another object of the same folders, not for the first time.</summary>
    public bool IsSwitching { get; private set; }
    private bool IsMade(string key) => _choices.TryGetValue(key, out var choices) && choices.Made;

    /// <summary>Puts another object of the same folders on screen. Each keeps its own name, place and Lights left out.</summary>
    public async Task ChooseTargetAsync(string key)
    {
        if (key == (_wanted ?? _target)) return;
        (_wanted, IsSwitching) = (key, true);
        await ReadAsync();
    }

    // ---- Name and place ----

    public string Name => Existing?.Name.Replace('_', ' ') ?? Mine.Name ?? Target?.Name ?? "";
    /// <summary>The name was not in the files: it comes from where the telescope was pointing.</summary>
    public bool NamedBySky => Existing is null && Mine.Name is null && Target?.NamedBySky == true;

    public string? BaseFolder => Existing is { } project ? Path.GetDirectoryName(project.Root) : Mine.Base ?? State.BaseFolder;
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
        Mine.Name = name.Length == 0 ? null : name;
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
        State.BaseFolder = Mine.Base = folder;
        Save();
        await PlaceAsync();
    }

    /// <summary>Lets go of the project proposed by its target, keeping the name and the place that were on screen.</summary>
    private void Detach()
    {
        Mine.KeepApart = null;
        if (Existing is null) return;
        (Mine.Name, Mine.Base) = (Mine.Name ?? Name, BaseFolder);
        _carried = Mine;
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
        // With other objects still waiting in the same folders, what is dropped joins them.
        if (CreatedRoot is not null && Targets.Count == 1) await StartFromCreatedAsync();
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
        Mine.Base = BaseFolder;
        var name = Name;
        Existing = null;
        _joined = false;
        Mine.KeepApart = root;
        var number = 2;
        while (BaseFolder is { } parent && Directory.Exists(Path.Combine(parent, ProjectExporter.FolderName($"{name} {number}")))) number++;
        Mine.Name = $"{name} {number}";
        _carried = Mine;
        await ReadAsync();
    }

    private void Reset()
    {
        _version++;
        Sources.Clear();
        _excluded.Clear();
        _choices.Clear();
        _frames = [];
        _lights = [];
        _target = _wanted = null;
        _carried = null;
        _joined = false;
        Existing = null;
        Analysis = null;
        Targets = [];
        Gear = [];
        Doubts = [];
        LeftProcessedOut = false;
        Forget();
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
            // Only a folder made for that project: a folder of many things that happens to hold one project is a folder of images.
            var inside = Directory.EnumerateDirectories(path).Where(ExistingProject.IsProject).Take(2).ToList();
            return inside.Count == 1 && TargetName.Key(Path.GetFileName(inside[0])) == TargetName.Key(Path.GetFileName(Path.TrimEndingDirectorySeparator(path))) ? inside[0] : null;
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
        if (!IsSwitching) CreatedRoot = null;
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
            IsReading = IsSwitching = false;
            Refresh();
        }
    }

    private async Task ReadOnceAsync()
    {
        if (IsEmpty) { _frames = []; _lights = []; Analysis = null; Targets = []; Gear = []; Doubts = []; Forget(); return; }
        using var operation = _log.BeginOperation("Lettura", "AF-SCAN-START", "Lettura avviata");
        var settings = Settings;
        var libraries = State.MasterLibraries.Where(item => item.Enabled && Directory.Exists(item.Path)).OrderBy(item => item.Priority).ToList();
        var sources = Sources.ToList();
        var version = _version;
        var progress = new Progress<ScanProgress>(item =>
        {
            Progress = item.Total == 0 ? 0 : (double)item.Completed / item.Total;
            if (version == _version) Read?.Invoke(item);
            Refresh();
        });
        // Enumerating a slow drive is synchronous: keep it off the interface thread.
        var (images, masters, processed) = await Task.Run(async () =>
        {
            var scanner = new ProjectScanner();
            var found = await scanner.ScanAsync(sources, settings, progress, cache: _cache);
            var leftOut = scanner.LastProcessedFiles > 0 || scanner.LastSkippedSteps;
            return (found, await scanner.ScanAsync(libraries.Select(item => item.Path), settings, cache: _cache), leftOut);
        });
        LeftProcessedOut = processed;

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

        // The project of the object being left goes with it; the new one may have a project of its own.
        var (wanted, leaving, existing) = (_wanted ?? _target, _wanted is not null, _wanted is null ? Existing : null);
        var known = existing?.KnownSources;
        // The project is read again too: matching writes on the frames it is given.
        if (existing is not null) existing = await ExistingProject.OpenAsync(existing.Root, settings, cache: _cache);
        var fresh = images.Where(frame => known?.Contains(frame.Path) != true).ToList();
        foreach (var library in libraries) LibraryMetadataResolver.Apply(masters, library.Path, library.Priority);
        _frames = (existing?.Frames ?? []).Concat(masters).Concat(fresh).DistinctBy(frame => frame.Path, PathIdentity.Comparer).ToList();
        foreach (var frame in _frames)
            if (State.Overrides.TryGetValue(frame.Path, out var saved)) { saved.ApplyTo(frame); FrameValidator.Revalidate(frame); }
        ProjectMetadataDefaultsResolver.Apply(_frames, new(State.ProjectDefaultGain, State.ProjectDefaultOffset, State.ProjectDefaultTemperatureC));
        LibraryMasters = masters.Count;
        var (frames, excluded) = (_frames, _excluded.ToHashSet(PathIdentity.Comparer));
        var (matched, plan) = await Task.Run(() => Match(frames, existing, wanted) is var result ? (result, PlanOf(result.Analysis, result.Lights, excluded)) : default);
        (Existing, Analysis, Targets, _target, _lights, Gear, Doubts) = (existing, matched.Analysis, matched.Targets, matched.Target, matched.Lights, matched.Gear, matched.Doubts);
        if (leaving) (_joined, CreatedRoot) = (false, null);
        // Unless yet another one has been chosen in the meantime.
        if (_wanted == wanted) _wanted = null;
        Forget();
        // Worked out beside the rest: on the interface thread it would stop what is moving.
        if (excluded.SetEquals(_excluded)) (_planned, _isPlanned) = (plan, true);
        // What was decided before letting a project go belongs to the images that stay.
        if (_carried is { } carried) { _choices[_target ?? ""] = carried; _carried = null; }
        if (Lights.Count == 0 && sources.Count > 0 && Existing is null)
            Say(images.Count == 0 && processed ? T("Qui ci sono solo file già elaborati da PixInsight o Siril: servono gli originali.", "There are only files PixInsight or Siril has already worked on here: the originals are needed.")
                : images.Count == 0 ? T("Nessun file FITS o XISF in questa cartella.", "No FITS or XISF files in this folder.") : T("Nessun Light tra questi file.", "No Lights among these files."), true);
        else if (known is not null && images.Count > 0 && fresh.Count == 0)
            Say(T("Questi file sono già nel progetto.", "These files are already in the project."));
        operation.Complete("AF-SCAN-OK", $"Lettura completata: {_frames.Count} file, {Open} Light da completare");
        await JoinExistingAsync();
    }

    /// <summary>A night whose target already has a project goes into it, unless told otherwise. "m51" finds the project called "M 51".</summary>
    private async Task JoinExistingAsync()
    {
        if (Existing is not null || Lights.Count == 0 || FolderName is not { } folder) return;
        // A place chosen for this project is an order: a project of the same name somewhere else does not override it.
        var (recent, parent, name, apart) = (Mine.Base is not null ? [] : State.RecentProjects.ToList(), BaseFolder, Name, Mine.KeepApart);
        var key = TargetName.Key(name);
        var root = await Task.Run(() =>
        {
            bool Fits(string path) => !PathIdentity.Equals(path, apart) && ExistingProject.IsProject(path);
            IEnumerable<string> exact = parent is null ? [] : [Path.Combine(parent, folder), Path.Combine(parent, name, folder)];
            return recent.Where(path => string.Equals(Path.GetFileName(path), folder, StringComparison.OrdinalIgnoreCase)).Concat(exact).FirstOrDefault(Fits)
                // A name typed by hand is taken to the letter; one read from the files is recognised in any spelling.
                ?? (Mine.Name is not null || key.Length == 0 ? null : recent.Concat(FoldersIn(parent)).FirstOrDefault(path => TargetName.Key(Path.GetFileName(path)) == key && Fits(path)));
        });
        if (root is null || Existing is not null) return;
        Existing = await ExistingProject.OpenAsync(root, Settings, cache: _cache);
        _joined = true;
        if (IsReading) _version++;
        else await ReadAsync();
    }

    private static IEnumerable<string> FoldersIn(string? parent)
    {
        try { return parent is not null && Directory.Exists(parent) ? Directory.EnumerateDirectories(parent).ToList() : []; }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return []; }
    }

    private sealed record Matched(ProjectAnalysis Analysis, IReadOnlyList<TargetGroup> Targets, string? Target, IReadOnlyList<LightCalibrationAnalysis> Lights, IReadOnlyList<InstrumentProfile> Gear, IReadOnlyList<FilterDoubt> Doubts);

    /// <summary>Everything that follows from the frames, worked out apart so that nothing half done is ever on screen.</summary>
    private Matched Match(IReadOnlyList<FrameMetadata> all, ExistingProject? project, string? wanted)
    {
        PhysicalCameraResolver.Apply(all, EquipmentFor);
        FolderFilterResolver.Apply(all);
        PhysicalFilterResolver.Apply(all, WheelFor);
        var analysis = ProjectAnalyzer.Analyze(all);
        var lights = analysis.Lights.Select(item => item.Light);
        var targets = project is null ? TargetGroups.Split(lights)
            : TargetGroups.Split(lights, project.Name.Replace('_', ' '), frame => PathIdentity.IsWithin(frame.Path, project.Root), _joined ? wanted : null);
        var together = project is null && wanted == Together && targets.Count > 1;
        var target = project is not null ? targets[0] : targets.FirstOrDefault(item => item.Key == wanted) ?? targets.FirstOrDefault();
        var mine = together ? targets.SelectMany(item => item.Lights).ToHashSet<FrameMetadata>(ReferenceEqualityComparer.Instance) : target?.Lights.ToHashSet<FrameMetadata>(ReferenceEqualityComparer.Instance) ?? [];
        // The rigs of this object: another one of the same folders may have been shot with another telescope.
        var frames = all.Where(frame => frame.Kind != FrameKind.Light || mine.Contains(frame)).ToList();
        var homes = analysis.Lights.GroupBy(item => Path.GetDirectoryName(item.Light.Path) ?? "", PathIdentity.Comparer).Select(group => (Folder: group.Key, Mine: group.Any(item => mine.Contains(item.Light)))).ToList();
        var gear = InstrumentProfile.Setups(frames).Where(setup => setup.Lights > 0).Select(setup => InstrumentProfile.Build(frames, WheelFor, EquipmentFor, setup: setup)).OfType<InstrumentProfile>().ToList();
        var doubts = FolderFilterResolver.Doubts(frames).Where(doubt => doubt.Kind == FrameKind.Light || doubt.Frames.Select(flat => Path.GetDirectoryName(flat.Path)).Distinct().Any(IsNearMine)).ToList();
        return new(analysis, targets, together ? Together : target?.Key, analysis.Lights.Where(item => mine.Contains(item.Light)).ToList(), gear, doubts);

        // Flats belong to the Lights they are kept with: those of another object are asked about when that one is on screen.
        bool IsNearMine(string? folder)
        {
            for (; !string.IsNullOrEmpty(folder); folder = Path.GetDirectoryName(folder))
                if (homes.Where(home => PathIdentity.IsWithin(home.Folder, folder)).ToList() is { Count: > 0 } near) return near.Any(home => home.Mine);
            return true;
        }
    }

    private IReadOnlyDictionary<string, string>? WheelFor(string camera) => State.FilterWheelProfiles.GetValueOrDefault(camera);
    private EquipmentOverride? EquipmentFor(string key) => State.EquipmentProfiles.GetValueOrDefault(key);

    // ---- Choices ----

    public FilterIdentity FilterOf(FrameMetadata frame)
    {
        var camera = EquipmentRecognizer.Camera(frame.RawCameraName ?? frame.Camera.Value);
        return FilterRecognizer.Recognize(frame.FilterName.HasOverride ? frame.FilterName.Value : frame.RawFilterName ?? frame.FilterName.Value, camera.IsColor, WheelFor(PhysicalFilterResolver.CameraKey(frame)));
    }

    /// <summary>A filter known only by its name, as a project lists it: read with the wheel of whichever camera has that name on it.</summary>
    public FilterIdentity FilterNamed(string name) => FilterRecognizer.Recognize(name, false, State.FilterWheelProfiles.Values.FirstOrDefault(wheel => wheel.ContainsKey(FilterRecognizer.Normalize(name))));

    /// <summary>The masters of the linked libraries, whether or not a project is open.</summary>
    public Task<IReadOnlyList<FrameMetadata>> LibraryAsync() => Task.Run(async () =>
    {
        var libraries = State.MasterLibraries.Where(item => item.Enabled && Directory.Exists(item.Path)).OrderBy(item => item.Priority).ToList();
        var masters = await new ProjectScanner().ScanAsync(libraries.Select(item => item.Path), Settings, cache: _cache);
        foreach (var library in libraries) LibraryMetadataResolver.Apply(masters, library.Path, library.Priority);
        ProjectMetadataDefaultsResolver.Apply(masters, new(State.ProjectDefaultGain, State.ProjectDefaultOffset, State.ProjectDefaultTemperatureC));
        return masters;
    });

    /// <summary>What was read under a folder.</summary>
    public IReadOnlyList<FrameMetadata> FramesIn(string folder) => _frames.Where(frame => PathIdentity.Equals(frame.Path, folder) || PathIdentity.IsWithin(frame.Path, folder)).ToList();

    /// <summary>The projects made so far: the ones opened lately, and any other in the folder where projects are kept. Newest first.</summary>
    public Task<List<ProjectCard>> ProjectsAsync()
    {
        var (recent, parent) = (State.RecentProjects.ToList(), State.BaseFolder);
        return Task.Run(() => recent.Concat(FoldersIn(parent)).Distinct(PathIdentity.Comparer).Select(ProjectCard.Read).OfType<ProjectCard>().OrderByDescending(card => card.Updated).ToList());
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

    /// <summary>These frames were shot with this filter, whatever their files say.</summary>
    public Task NameFilterAsync(IEnumerable<FrameMetadata> frames, string filter) => CorrectAsync(frames, value => (value.HasFilter, value.Filter) = (true, filter));

    public async Task ReadFromScratchAsync()
    {
        _cache.Clear();
        await ReadAsync();
    }

    public void Include(IEnumerable<FrameMetadata> lights, bool include)
    {
        foreach (var light in lights) if (include) _excluded.Remove(light.Path); else _excluded.Add(light.Path);
        Forget();
        CreatedRoot = null;
        Refresh();
    }

    // ---- Creating the project ----

    public (int Files, long Bytes)? ToCopy() => PlannedCopy() is { } files ? (files.Count, files.Sum(frame => frame.Length)) : null;
    public IReadOnlyList<string> FilesToCopy() => PlannedCopy()?.Select(frame => frame.Path).ToList() ?? [];

    private List<FrameMetadata>? PlannedCopy() => !CanCreate || Planned is not { } plan ? null
        : plan.Files.Select(file => file.Frame).Where(frame => IsNew(frame) && Existing?.KnownSources.Contains(frame.Path) != true).ToList();

    /// <summary>Where each file goes inside the project, for those whose calibration is settled: path of the file, path in the project.</summary>
    public IReadOnlyDictionary<string, string> Layout
    {
        get => _layout ??= Planned?.Files.ToDictionary(file => file.Frame.Path, file => file.RelativePath, PathIdentity.Comparer) ?? [];
    }
    private Dictionary<string, string>? _layout;

    /// <summary>What the settled Lights need, and where each file goes inside the project. The name and the place of the project change nothing here.</summary>
    private ProjectPlan? Planned
    {
        get
        {
            if (!_isPlanned) (_planned, _isPlanned) = (PlanOf(Analysis, _lights, _excluded), true);
            return _planned;
        }
    }
    private ProjectPlan? _planned;
    private bool _isPlanned;
    private void Forget() => (_layout, _planned, _isPlanned) = (null, null, false);

    private static ProjectPlan? PlanOf(ProjectAnalysis? analysis, IReadOnlyList<LightCalibrationAnalysis> lights, IReadOnlySet<string> excluded)
    {
        var settled = lights.Where(item => !excluded.Contains(item.Light.Path) && item.Flat.IsAccepted && item.Dark.IsAccepted && item.Bias.IsAccepted).ToList();
        if (analysis is null || settled.Count == 0) return null;
        try { return ProjectExporter.BuildPlan("x", Path.GetTempPath(), analysis with { Lights = settled }); }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException) { return null; }
    }

    private ProjectPlan BuildPlan() => ProjectExporter.BuildPlan(FolderName!, BaseFolder!, (Analysis! with { Lights = Lights }).Without(_excluded), pixInsightOutputFolderName: State.CreatePixInsightOutputFolder ? State.PixInsightOutputFolderName : null);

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
            Mine.Plan = plan;
            Mine.Made = true;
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
            PixInsightLauncher.Open(WbppInstanceGenerator.Generate(Mine.Plan!));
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
