using System.Diagnostics;
using AstroForge.App.Services;
using AstroForge.Core.Equipment;
using AstroForge.Core.Export;
using AstroForge.Core.IO;
using AstroForge.Core.Models;
using AstroForge.CrossPlatform.Project;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using static AstroForge.CrossPlatform.Text;

namespace AstroForge.CrossPlatform;

public sealed record RecentProject(string Name, string Root, Avalonia.Media.Imaging.Bitmap? Cover);

public sealed partial class MainWindow : Window
{
    private readonly ProjectSession _session;
    private readonly Darkroom _darkroom = new();
    private CancellationTokenSource? _copying;
    private ExportExecutionControl? _copy;
    private Task _editing = Task.CompletedTask;
    private bool _refreshing;

    public MainWindow() : this(new ProjectSession(AppStateStore.Load())) { }

    public MainWindow(ProjectSession session)
    {
        _session = session;
        Use(session.State.UiLanguage);
        InitializeComponent();
        Updates = new Updater(session);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => DropHint.IsVisible = false);
        AddHandler(DragDrop.DropEvent, OnDrop);
        // The gear line shares its row with the buttons at the top right.
        Viewer.SizeChanged += (_, _) => GearLines.MaxWidth = Math.Max(120, Viewer.Bounds.Width - TopRight.Bounds.Width - 48);
        TopRight.SizeChanged += (_, _) => GearLines.MaxWidth = Math.Max(120, Viewer.Bounds.Width - TopRight.Bounds.Width - 48);
        Strip.Picked += index => _ = ShowPoseAsync(index);
        Strip.Toggled += Discard;
        Opened += (_, _) => { _session.Changed += Later; Show_(); };
        Closed += (_, _) => { _session.Changed -= Later; _measuring?.Cancel(); };
        Closing += (_, args) => { if (_copying is not null) { args.Cancel = true; _copying.Cancel(); } };
        Show_();
    }

    public ProjectSession Session => _session;
    public Updater Updates { get; }

    // Many changes in a row (reading reports one per file) end in one redraw.
    private void Later()
    {
        if (_refreshing) return;
        _refreshing = true;
        Dispatcher.UIThread.Post(() => { _refreshing = false; Show_(); }, DispatcherPriority.Background);
    }

    private object? _shownAnalysis;
    private int _shownExcluded = -1;
    private string _shownRecents = "?";

    private void Show_()
    {
        var empty = _session.IsEmpty;
        StartPage.IsVisible = empty;
        ProjectPage.IsVisible = !empty;
        OpenButton.IsVisible = empty;
        var libraries = _session.State.MasterLibraries;
        LibraryButton.Content = libraries.Count == 0 ? T("Collega la libreria Master", "Link the master library") : T("Libreria Master", "Master library");
        StartNotice.IsVisible = empty && _session.Notice.Length > 0;
        StartNoticeText.Text = _session.Notice;
        StartNoticeText.Foreground = Brush(_session.NoticeIsProblem ? "Problem" : "Ink");
        if (empty) { _ = ShowRecentsAsync(); return; }
        ShowProject();
        ShowFooter();
    }

    private async Task ShowRecentsAsync()
    {
        var roots = _session.State.RecentProjects.Where(ExistingProject.IsProject).Take(5).ToList();
        var key = string.Join('|', roots);
        if (key == _shownRecents) return;
        _shownRecents = key;
        RecentArea.IsVisible = roots.Count > 0;
        var recents = roots.Select(root => new RecentProject(Path.GetFileName(root).Replace('_', ' '), root, null)).ToList();
        Recents.ItemsSource = recents.ToList();
        StartPhoto.Source = null;
        for (var index = 0; index < recents.Count; index++)
        {
            var cover = await Darkroom.CoverAsync(roots[index]);
            if (_shownRecents != key) return;
            recents[index] = recents[index] with { Cover = cover };
            StartPhoto.Source ??= cover;
            Recents.ItemsSource = recents.ToList();
        }
    }

    private void ShowProject()
    {
        _shownRecents = "?";
        ShowFields();
        var kept = _session.KeptLights;
        var nights = kept.Select(item => item.Light.SessionId.Value).Distinct().Count();
        Hours.Text = kept.Count == 0 ? "" : UiFormat.Duration(kept.Sum(item => item.Light.ExposureSeconds.Value ?? 0));
        Summary.Text = kept.Count == 0 ? "" : $"{UiFormat.Count(kept.Count, T("posa", "frame"), T("pose", "frames"))} · {UiFormat.Count(nights, T("notte", "night"), T("notti", "nights"))}";
        SourcesButton.Content = UiFormat.Count(_session.Sources.Count, T("cartella", "folder"), T("cartelle", "folders"));
        SourcesButton.IsVisible = _session.Sources.Count > 0;

        // The list is rebuilt only when what it shows changed, so an open menu or the scroll position survive progress reports.
        var excluded = _session.Lights.Count - kept.Count;
        if (!ReferenceEquals(_shownAnalysis, _session.Analysis) || excluded != _shownExcluded)
        {
            _shownAnalysis = _session.Analysis;
            _shownExcluded = excluded;
            var rows = NightRow.Build(_session);
            var before = _night?.Key;
            Rows.ItemsSource = rows;
            Rows.SelectedItem = rows.FirstOrDefault(row => row.Key == before) ?? rows.FirstOrDefault();
            GearLines.Children.Clear();
            foreach (var gear in _session.Gear)
            {
                var line = new Button { Classes = { "over" }, Content = new TextBlock { Text = Describe(gear), TextTrimming = TextTrimming.CharacterEllipsis }, Tag = gear, Margin = new(0, 0, 0, 6) };
                ToolTip.SetTip(line, $"{Describe(gear)}\n{T("Clicca per correggere", "Click to correct")}");
                line.Click += Gear_Click;
                GearLines.Children.Add(line);
            }
        }
        if (_session.Lights.Count == 0) { _night = null; Photo.Source = null; PoseArea.IsVisible = false; PhotoNote.Text = _session.IsReading ? T("Leggo i file…", "Reading the files…") : ""; }
    }

    // ---- Name, place, results ----

    private void ShowFields()
    {
        // What is being typed is never replaced under the cursor.
        if (!NameBox.IsFocused) NameBox.Text = _session.Name;
        if (!PlaceBox.IsFocused) PlaceBox.Text = _session.BaseFolder ?? "";
        if (!ResultsBox.IsFocused) ResultsBox.Text = _session.State.PixInsightOutputFolderName;
        ResultsCheck.IsChecked = _session.State.CreatePixInsightOutputFolder;
        var free = _copying is null;
        NameBox.IsEnabled = PlaceBox.IsEnabled = PlaceButton.IsEnabled = free;
        // A finished project keeps its name and place: they stay readable, and the button opens the folder instead.
        NameBox.IsReadOnly = PlaceBox.IsReadOnly = !_session.CanMove;
        PlaceButton.IsVisible = _session.CreatedRoot is null;
        PlaceButton.Content = _session.CanMove ? T("Sfoglia", "Browse") : T("Apri", "Open");
        ResultsCheck.IsEnabled = free && _session.CreatedRoot is null;
        ResultsBox.IsEnabled = ResultsCheck.IsEnabled && _session.State.CreatePixInsightOutputFolder;
        ToolTip.SetTip(PlaceBox, _session.TargetFolder);
        ToolTip.SetTip(PlaceText, _session.TargetFolder);
        PlaceText.Text = _session.TargetFolder ?? (_session.BaseFolder is null ? T("Scegli dove salvare il progetto", "Choose where to save the project") : T("Qui dentro nasce la cartella del progetto", "The project folder is made in here"));
        FreeText.Text = FreeLine();
        JoinedBar.IsVisible = _session.Existing is not null && _session.CreatedRoot is null;
        ApartButton.IsVisible = free && _session.Joined;
        JoinedText.Text = _session.Joined ? T("Esiste già: le pose si aggiungono.", "It exists already: the frames join it.") : T("Progetto già creato: nome e posto restano questi.", "This project is already made: its name and place stay.");
    }

    private string FreeLine()
    {
        if (_session.BaseFolder is not { } target) return "";
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(target)!);
            return drive.IsReady ? T($"{UiFormat.Size(drive.AvailableFreeSpace)} liberi", $"{UiFormat.Size(drive.AvailableFreeSpace)} free") : T("Il disco non è collegato", "The drive is not connected");
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException) { return ""; }
    }

    private void Field_LostFocus(object? sender, RoutedEventArgs e) => Commit(sender);
    private void Field_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { NameBox.Text = _session.Name; PlaceBox.Text = _session.BaseFolder ?? ""; ResultsBox.Text = _session.State.PixInsightOutputFolderName; }
        else if (e.Key != Key.Enter) return;
        e.Handled = true;
        if (sender == ResultsBox) Results_LostFocus(null, e); else Commit(sender);
    }

    // A name or a place still being typed is enough for the button: pressing it takes them first.
    private void Field_TextChanged(object? sender, TextChangedEventArgs e) { if (sender is TextBox { IsFocused: true }) MainButton.IsEnabled = Ready; }
    private bool Ready => _copying is null && !_session.IsReading && (_session.CreatedRoot is not null
        || _session.KeptLights.Count > 0 && _session.Open == 0 && !string.IsNullOrWhiteSpace(NameBox.Text) && (NeedsPlace || !string.IsNullOrWhiteSpace(PlaceBox.Text)));

    private void Commit(object? sender)
    {
        if (_copying is not null) return;
        var text = ((TextBox)sender!).Text ?? "";
        _editing = After(_editing, () => sender == NameBox ? _session.RenameAsync(text) : _session.SetBaseFolderAsync(text));
        async Task After(Task before, Func<Task> work) { await before; await Safely(work); }
    }

    private void Results_Click(object? sender, RoutedEventArgs e) => _session.SetResultsFolder(ResultsCheck.IsChecked == true, ResultsBox.Text ?? "");
    private void Results_LostFocus(object? sender, RoutedEventArgs e) => _session.SetResultsFolder(ResultsCheck.IsChecked == true, ResultsBox.Text ?? "");

    private async void Data_Click(object? sender, RoutedEventArgs e) => await Safely(async () => { if (_night is { } night) await CorrectAsync(night.Lights, $"{night.Night} · {night.Filter} · {night.Count}"); });

    private async Task CorrectAsync(IReadOnlyList<FrameMetadata> frames, string title)
    {
        if (_copying is null && await new DataWindow(frames, title).ShowDialog<Action<FrameOverrides>?>(this) is { } change) await _session.CorrectAsync(frames, change);
    }

    // ---- The photograph ----

    private NightRow? _night;
    private int _pose;
    private CancellationTokenSource? _measuring;
    private CancellationTokenSource? _developing;
    private double _arcsec;

    private void Rows_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (Rows.SelectedItem is not NightRow row) return;
        var same = _night?.Key == row.Key;
        _night = row;
        _arcsec = _session.Gear.FirstOrDefault(gear => string.Equals(gear.CameraKey, AstroForge.Core.Filters.PhysicalFilterResolver.CameraKey(row.Lights[0]), StringComparison.OrdinalIgnoreCase))?.ImageScale ?? 0;
        PoseArea.IsVisible = true;
        if (same) { _pose = Math.Clamp(_pose, 0, row.Lights.Count - 1); ShowStrip(); return; }
        _ = ShowPoseAsync(row.Lights.Count / 2);
        _measuring?.Cancel();
        _measuring = new();
        _ = MeasureAsync(row, _measuring.Token);
    }

    private async Task MeasureAsync(NightRow row, CancellationToken cancellation)
    {
        var due = false;
        // Off the interface thread, and a redraw at most ten times a second.
        try
        {
            await Task.Run(() => _darkroom.MeasureAsync(row.Lights, () =>
            {
                if (due) return;
                due = true;
                Dispatcher.UIThread.Post(async () => { await Task.Delay(100); due = false; if (_night?.Key == row.Key) ShowStrip(); });
            }, cancellation), cancellation);
        }
        catch (OperationCanceledException) { }
    }

    private async Task ShowPoseAsync(int index)
    {
        if (_night is not { } night) return;
        _pose = index;
        ShowStrip();
        _developing?.Cancel();
        var cancellation = (_developing = new()).Token;
        var light = night.Lights[index];
        try
        {
            var picture = await _darkroom.DevelopAsync(light, cancellation);
            if (cancellation.IsCancellationRequested) return;
            Photo.Source = picture;
            PhotoNote.Text = picture is null ? T("Questa posa non si può mostrare: per ora l’anteprima legge solo i FITS.", "This frame cannot be shown: the preview reads only FITS for now.") : "";
            if (index + 1 < night.Lights.Count) await _darkroom.DevelopAsync(night.Lights[index + 1], cancellation);
        }
        catch (OperationCanceledException) { }
    }

    private void ShowStrip()
    {
        if (_night is not { } night) return;
        var soft = _darkroom.Soft(night.Lights);
        Strip.Show(night.Lights.Select(light => new Pose(light.Path, _darkroom.SharpnessOf(light.Path)?.Fwhm ?? 0, soft.Contains(light.Path), _session.IsExcluded(light))).ToList(), _pose);
        var shown = night.Lights[_pose];
        var time = AstroForge.Core.Sessions.AstronomicalSessionResolver.LocalTime(shown, TimeZoneInfo.Local);
        PoseTitle.Text = T($"Posa {_pose + 1} di {night.Lights.Count}", $"Frame {_pose + 1} of {night.Lights.Count}");
        var parts = new List<string>();
        if (time is { } at) parts.Add($"{UiFormat.Night(shown.SessionId.Value)}, {at.ToString("HH:mm", Culture)}");
        if (_darkroom.SharpnessOf(shown.Path) is { } sharp) parts.Add(sharp.Fwhm <= 0 ? T("nessuna stella misurabile", "no star to measure") : _arcsec > 0 ? T($"stelle larghe {UiFormat.Number(sharp.Fwhm * _arcsec, "0.0")}″", $"stars {UiFormat.Number(sharp.Fwhm * _arcsec, "0.0")}″ wide") : T($"stelle larghe {UiFormat.Number(sharp.Fwhm, "0.0")} px", $"stars {UiFormat.Number(sharp.Fwhm, "0.0")} px wide"));
        if (_session.IsExcluded(shown)) parts.Add(T("scartata", "left out"));
        PoseDetail.Text = string.Join(" · ", parts);
        DiscardButton.Content = _session.IsExcluded(shown) ? T("Riprendi posa", "Take it back") : T("Scarta posa", "Leave out");
        var drop = night.Lights.Count(light => soft.Contains(light.Path) && !_session.IsExcluded(light));
        SoftButton.IsVisible = drop > 0;
        SoftButton.Content = T(drop == 1 ? "Scarta 1 posa sfocata" : $"Scarta {drop} pose sfocate", drop == 1 ? "Leave out 1 soft frame" : $"Leave out {drop} soft frames");
        Photo.Opacity = _session.IsExcluded(shown) ? 0.35 : 1;
    }

    private void Discard_Click(object? sender, RoutedEventArgs e) => Discard();
    private void Discard()
    {
        if (_night is not { } night || _copying is not null) return;
        _session.Include([night.Lights[_pose]], _session.IsExcluded(night.Lights[_pose]));
        ShowStrip();
    }
    private void Soft_Click(object? sender, RoutedEventArgs e)
    {
        if (_night is not { } night) return;
        var soft = _darkroom.Soft(night.Lights);
        _session.Include(night.Lights.Where(light => soft.Contains(light.Path)), false);
        ShowStrip();
    }

    private static string Describe(InstrumentProfile gear)
    {
        var parts = new List<string> { gear.Camera.IsRecognized || gear.Camera.RawName.Length > 0 ? gear.Camera.DisplayName : T("Camera sconosciuta", "Unknown camera") };
        if (gear.Telescope.Telescope is { } telescope) parts.Add(telescope.Name);
        else if (gear.Telescope.RawName.Length > 0) parts.Add(gear.Telescope.RawName);
        if (gear.FocalMm is { } focal) parts.Add($"{UiFormat.Number(focal, "0")} mm");
        if (gear.ImageScale is { } scale) parts.Add($"{UiFormat.Number(scale, "0.00")}″/px");
        if (gear.FieldOfView is { } field) parts.Add($"{UiFormat.Number(field.Width, "0.0")}° × {UiFormat.Number(field.Height, "0.0")}°");
        return string.Join(" · ", parts);
    }

    private void ShowFooter()
    {
        var created = _session.CreatedRoot is not null;
        var busy = _session.IsReading || _copying is not null;
        var notice = _session.Notice;
        Bar.IsVisible = busy;
        if (_session.IsReading) Bar.Value = _session.Progress;
        SecondButton.IsVisible = created || _copying is not null;
        SecondButton.Content = _copying is not null ? T("Interrompi", "Stop") : T("Cartella", "Folder");
        FooterText.Foreground = Brush(_session.NoticeIsProblem ? "Problem" : "Ink");
        FooterText.IsVisible = true;
        Rows.IsEnabled = SourceButtons.IsEnabled = Viewer.IsEnabled = NewButton.IsEnabled = TopRight.IsEnabled = _copying is null;
        DataButton.IsVisible = _session.Lights.Count > 0;
        if (_copying is not null)
        {
            MainButton.IsEnabled = true;
            MainButton.Content = _copy!.IsPaused ? T("Riprendi", "Resume") : T("Pausa", "Pause");
            return;
        }

        if (created)
        {
            MainButton.Content = T("Apri in PixInsight", "Open in PixInsight");
            MainButton.IsEnabled = true;
            FooterText.Text = notice.Length > 0 ? notice : T("Progetto pronto. I file sono copiati e verificati.", "Project ready. The files are copied and verified.");
            return;
        }
        var amount = busy ? null : _session.ToCopy();
        var adding = _session.Existing is not null;
        MainButton.IsEnabled = Ready;
        MainButton.Content = NeedsPlace ? T("Scegli dove", "Choose where")
            : amount is { Files: 0 } ? T("Prepara per PixInsight", "Prepare for PixInsight")
            : adding ? T("Aggiungi al progetto", "Add to the project") : T("Crea progetto", "Create project");
        FooterText.Text = _session.IsReading ? T("Leggo i file…", "Reading the files…")
            : notice.Length > 0 ? notice
            : _session.Open > 0 ? OpenText(_session.Open)
            : amount is { Files: > 0 } copy ? T($"Tutto pronto: {copy.Files} file da copiare, {UiFormat.Size(copy.Bytes)}", $"All set: {copy.Files} files to copy, {UiFormat.Size(copy.Bytes)}")
            : amount is not null ? T("Niente da copiare: il progetto è aggiornato", "Nothing to copy: the project is up to date")
            : _session.Name.Length == 0 && _session.KeptLights.Count > 0 ? T("Dai un nome al progetto", "Give the project a name")
            : _session.KeptLights.Count == 0 ? T("Nessun Light scelto", "No Lights chosen") : T("Scegli dove mettere i progetti", "Choose where projects go");
    }

    private string OpenText(int lights) => _session.State.MasterLibraries.Count == 0
        ? T($"{lights} Light senza calibrazione completa. I tuoi Master sono in una cartella? Collegala in alto a destra.", $"{lights} Lights are not fully calibrated. Are your masters in a folder? Link it at the top right.")
        : T($"{lights} Light senza calibrazione completa: apri le etichette ambra, o togli la spunta alla notte.", $"{lights} Lights are not fully calibrated: open the amber labels, or untick the night.");
    private bool NeedsPlace => _session.BaseFolder is null && _session.KeptLights.Count > 0 && _session.Open == 0;
    private IBrush Brush(string key) => (IBrush)Application.Current!.FindResource(key)!;

    // ---- Commands ----

    private async Task Safely(Func<Task> work)
    {
        try { await work(); }
        catch (Exception exception) { _session.Fail("AF-UI-001", exception, T("Non riuscito", "That did not work")); }
    }

    private void New_Click(object? sender, RoutedEventArgs e) { if (_copying is null) _session.Clear(); }
    private async void Open_Click(object? sender, RoutedEventArgs e) => await Safely(async () =>
    {
        if (_copying is not null || await PickFolder(T("Scegli la cartella del progetto", "Choose the project folder"), _session.State.BaseFolder) is not { } folder) return;
        if (ExistingProject.IsProject(folder) || (Directory.Exists(folder) && Directory.EnumerateDirectories(folder).Count(ExistingProject.IsProject) == 1)) await _session.AddAsync([folder]);
        else _session.Say(T("Questa cartella non è un progetto creato con l’app.", "This folder is not a project made with the app."), true);
    });
    private async void AddFolder_Click(object? sender, RoutedEventArgs e) => await Safely(async () =>
    {
        if (_copying is null && await PickFolder(T("Scegli la cartella delle immagini", "Choose the images folder")) is { } folder) await _session.AddAsync([folder]);
    });
    private async void Recent_Click(object? sender, RoutedEventArgs e) => await Safely(() => _session.OpenAsync((string)((Button)sender!).Tag!));
    private async void RemoveSource_Click(object? sender, RoutedEventArgs e) { if (_copying is null) await Safely(() => _session.RemoveSourceAsync((string)((Button)sender!).Tag!)); }
    private async void KeepApart_Click(object? sender, RoutedEventArgs e) { if (_copying is null) await Safely(_session.KeepApartAsync); }
    private async void Place_Click(object? sender, RoutedEventArgs e) => await Safely(async () => { if (_session.CanMove) await ChoosePlace(); else if (_session.TargetFolder is { } folder) OpenPath(folder); });

    private async Task ChoosePlace()
    {
        if (await PickFolder(T("Dove salvo il progetto?", "Where should the project go?"), _session.BaseFolder) is { } folder) await _session.SetBaseFolderAsync(folder);
    }

    private async void Main_Click(object? sender, RoutedEventArgs e) => await Safely(RunMainAsync);

    public async Task RunMainAsync()
    {
        if (_copy is { } copy) { if (copy.IsPaused) copy.Resume(); else copy.Pause(); Show_(); return; }
        if (_session.CreatedRoot is not null) { _session.OpenInPixInsight(); return; }
        // What was typed counts; if it turned out to name a project that exists, show that before copying anything.
        var before = _session.Existing?.Root;
        if (NameBox.IsFocused) Commit(NameBox);
        if (PlaceBox.IsFocused) Commit(PlaceBox);
        await _editing;
        if (_session.Existing?.Root != before) return;
        if (NeedsPlace) { await ChoosePlace(); return; }
        if (!_session.CanCreate || _copying is not null) return;
        _copying = new();
        _copy = new();
        Bar.Value = 0;
        FooterText.Text = T("Controllo spazio e file…", "Checking space and files…");
        Show_();
        try
        {
            await _session.CreateAsync(new Progress<ExportProgress>(item =>
            {
                Bar.Value = item.TotalBytes == 0 ? 0 : (double)item.BytesCopied / item.TotalBytes;
                var left = item.EstimatedRemaining is { TotalSeconds: > 5 } time ? T($", ancora {Remaining(time)}", $", {Remaining(time)} left") : "";
                if (_copying is not null && _copy?.IsPaused != true) FooterText.Text = T($"Copio e verifico: {item.Completed} file su {item.Total}{left}", $"Copying and verifying: {item.Completed} of {item.Total} files{left}");
            }), _copy, _copying.Token);
        }
        finally
        {
            _copying.Dispose();
            _copying = null;
            _copy = null;
            Show_();
        }
    }

    private static string Remaining(TimeSpan time) => time.TotalSeconds < 60 ? $"{Math.Ceiling(time.TotalSeconds / 5) * 5:0} s" : UiFormat.Duration(time.TotalSeconds);

    private void Second_Click(object? sender, RoutedEventArgs e)
    {
        if (_copying is not null) _copying.Cancel();
        else if (_session.CreatedRoot is { } root) OpenPath(root);
    }

    private async void Settings_Click(object? sender, RoutedEventArgs e) => await Safely(async () =>
    {
        var language = _session.State.UiLanguage;
        await new SettingsWindow(_session, Updates).ShowDialog(this);
        if (language == _session.State.UiLanguage) return;
        // Texts are read when a window is built: a new language means a new window on the same project.
        var next = new MainWindow(_session) { Position = Position, Width = Width, Height = Height, WindowState = WindowState, WindowStartupLocation = WindowStartupLocation.Manual };
        if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop) desktop.MainWindow = next;
        next.Show();
        Close();
    });

    // ---- Menus on the table ----

    private void Include_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: NightRow row } box) _session.Include(row.Lights, box.IsChecked == true);
    }

    private void Sources_Click(object? sender, RoutedEventArgs e)
    {
        Flyout? flyout = null;
        var list = new StackPanel { Spacing = 4 };
        foreach (var source in _session.Sources)
        {
            var remove = new Button { Classes = { "plain" }, Content = T("Togli", "Remove"), Tag = source };
            AutomationProperties.SetName(remove, T($"Togli {source}", $"Remove {source}"));
            remove.Click += (_, _) => flyout?.Hide();
            remove.Click += RemoveSource_Click;
            var line = new Grid { ColumnDefinitions = new("*,Auto"), Children = { new TextBlock { Text = source, TextWrapping = TextWrapping.Wrap, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }, remove } };
            Grid.SetColumn(remove, 1);
            list.Children.Add(line);
        }
        flyout = Open(SourcesButton, T("Cartelle in questo progetto", "Folders in this project"), list);
    }

    private void Cell_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: CalibrationCell cell } button) return;
        var candidates = cell.Row.CandidatesFor(cell.Kind);
        var name = cell.Kind.ToString();
        var list = new StackPanel { Spacing = 2 };
        Flyout? flyout = null;
        foreach (var candidate in candidates)
        {
            var text = new StackPanel { Children = { new TextBlock { Text = candidate.Title, FontWeight = candidate.Chosen ? FontWeight.SemiBold : FontWeight.Normal }, Quiet(candidate.Chosen ? T("in uso · ", "in use · ") + candidate.Detail : candidate.Detail) } };
            var item = new Button { Classes = { "plain" }, Content = text, IsEnabled = candidate.Fits, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Left };
            item.Click += async (_, _) => { flyout?.Hide(); await Safely(() => _session.ChooseAsync(cell.Kind, cell.Row.Lights, candidate.Frame)); };
            var correct = new Button { Classes = { "plain" }, Content = T("Correggi", "Correct"), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            AutomationProperties.SetName(correct, T($"Correggi i dati di {candidate.Title}", $"Correct the data of {candidate.Title}"));
            correct.Click += async (_, _) => { flyout?.Hide(); await Safely(() => CorrectAsync(cell.Row.FramesOf(cell.Kind, candidate.Frame), candidate.Title)); };
            Grid.SetColumn(correct, 1);
            list.Children.Add(new Grid { ColumnDefinitions = new("*,Auto"), Children = { item, correct } });
        }
        var automatic = cell.Row.Lights.Any(light => cell.Kind switch { FrameKind.Flat => light.FlatSetId.HasOverride, FrameKind.Dark => light.ManualDarkPath.HasOverride, _ => light.ManualBiasPath.HasOverride });
        if (automatic)
        {
            var back = new Button { Classes = { "plain" }, Content = T("Torna alla scelta automatica", "Back to the automatic choice") };
            back.Click += async (_, _) => { flyout?.Hide(); await Safely(() => _session.ChooseAsync(cell.Kind, cell.Row.Lights, null)); };
            list.Children.Add(back);
        }
        if (cell.NeedsYou && !candidates.Any(candidate => candidate.Fits))
        {
            if (cell.Kind == FrameKind.Bias) list.Children.Add(Quiet(T("Vanno bene anche i Dark Flat.", "Dark Flats work too.")));
            var add = new Button { Content = cell.Kind == FrameKind.Flat ? T("Aggiungi la cartella dei Flat", "Add the Flats folder") : T("Collega una libreria Master", "Link a master library"), Margin = new(8, 8, 8, 4) };
            add.Click += async (_, _) => { flyout?.Hide(); if (cell.Kind == FrameKind.Flat) AddFolder_Click(null, new()); else await AddLibraryAsync(); };
            list.Children.Add(add);
        }
        flyout = Open(button, candidates.Count == 0 ? T($"Nessun {name} trovato", $"No {name} found")
            : candidates.Any(candidate => candidate.Fits) ? T($"Quale {name} usare", $"Which {name} to use") : T($"Nessun {name} adatto. I più vicini:", $"No {name} fits. The nearest:"), list);
    }

    private void Filter_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: NightRow row } button) return;
        if (row.Lights[0].FilterName.Value is null) return;
        Flyout? flyout = null;
        var picker = Pickers.Filters(row, async id => { flyout?.Hide(); await Safely(() => _session.SetFilterAsync(row.Lights[0], id)); }, _session);
        flyout = Open(button, T($"Che filtro è “{row.Filter}”?", $"Which filter is “{row.Filter}”?"), picker);
        Dispatcher.UIThread.Post(() => (picker.Children[0] as TextBox)?.Focus(), DispatcherPriority.Background);
    }

    private async void Gear_Click(object? sender, RoutedEventArgs e) => await Safely(async () =>
    {
        if (await new GearWindow((InstrumentProfile)((Button)sender!).Tag!).ShowDialog<EquipmentOverride?>(this) is { } gear)
            await _session.SetGearAsync((InstrumentProfile)((Button)sender!).Tag!, gear);
    });

    private void Library_Click(object? sender, RoutedEventArgs e)
    {
        if (_session.State.MasterLibraries.Count == 0) { _ = Safely(AddLibraryAsync); return; }
        Flyout? flyout = null;
        var list = new StackPanel { Spacing = 4 };
        foreach (var library in _session.State.MasterLibraries)
        {
            var remove = new Button { Classes = { "plain" }, Content = "×" };
            AutomationProperties.SetName(remove, T("Scollega", "Unlink"));
            ToolTip.SetTip(remove, T("Scollega (i file restano)", "Unlink (files stay)"));
            remove.Click += async (_, _) => { flyout?.Hide(); await Safely(() => _session.RemoveLibraryAsync(library.Path)); };
            var line = new Grid { ColumnDefinitions = new("*,Auto"), Children = { new StackPanel { Children = { new TextBlock { Text = library.Path }, Quiet(Directory.Exists(library.Path) ? T("collegata", "linked") : T("non raggiungibile: il disco è collegato?", "not reachable: is the drive connected?")) } }, remove } };
            Grid.SetColumn(remove, 1);
            list.Children.Add(line);
        }
        var add = new Button { Content = T("Aggiungi un’altra cartella", "Add another folder"), Margin = new(0, 8, 0, 0) };
        add.Click += async (_, _) => { flyout?.Hide(); await Safely(AddLibraryAsync); };
        list.Children.Add(add);
        flyout = Open(LibraryButton, T("Dark e Bias usati per ogni progetto", "Darks and Bias used for every project"), list);
    }

    private async Task AddLibraryAsync()
    {
        if (_copying is null && await PickFolder(T("Scegli la cartella dei Master Dark e Bias", "Choose the folder of master Darks and Bias")) is { } folder) await _session.AddAsync([folder], DropTarget.MasterLibrary);
    }

    /// <summary>The menu opened last, for the self-check.</summary>
    internal static Flyout? LastFlyout { get; private set; }

    private Flyout Open(Control at, string title, Control content)
    {
        var flyout = new Flyout
        {
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            Content = new StackPanel { Spacing = 8, MinWidth = 300, MaxWidth = 460, Children = { new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap }, new ScrollViewer { MaxHeight = 340, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = content } } }
        };
        LastFlyout = flyout;
        flyout.ShowAt(at);
        return flyout;
    }

    private static TextBlock Quiet(string text) => new() { Text = text, Classes = { "quiet", "small" }, TextWrapping = TextWrapping.Wrap };

    // ---- Drag and drop, keys ----

    private bool OverLibrary(DragEventArgs e) => LibraryButton.Bounds.Inflate(12).Contains(e.GetPosition(TopRight));

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var welcome = _copying is null && e.DataTransfer.Contains(DataFormat.File);
        e.DragEffects = welcome ? DragDropEffects.Copy : DragDropEffects.None;
        DropHint.IsVisible = welcome;
        DropText.Text = OverLibrary(e) ? T("Usa come libreria Master", "Use as master library") : _session.IsEmpty ? T("Lascia qui", "Drop here") : T("Aggiungi al progetto", "Add to the project");
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        DropHint.IsVisible = false;
        if (_copying is not null) return;
        var target = OverLibrary(e) ? DropTarget.MasterLibrary : DropTarget.Captures;
        var paths = e.DataTransfer.TryGetFiles()?.Select(item => item.TryGetLocalPath()).OfType<string>().ToList() ?? [];
        Activate();
        await Safely(() => _session.AddAsync(paths, target));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || !(e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta))) return;
        switch (e.Key)
        {
            case Key.N: New_Click(null, new()); break;
            case Key.O: Open_Click(null, new()); break;
            case Key.Enter: Main_Click(null, new()); break;
            default: return;
        }
        e.Handled = true;
    }

    // ---- System ----

    private async Task<string?> PickFolder(string title, string? start = null)
    {
        var from = start is not null && Directory.Exists(start) ? await StorageProvider.TryGetFolderFromPathAsync(start) : null;
        var picked = await StorageProvider.OpenFolderPickerAsync(new() { Title = title, SuggestedStartLocation = from });
        return picked.FirstOrDefault()?.TryGetLocalPath();
    }

    public static void OpenPath(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
}
