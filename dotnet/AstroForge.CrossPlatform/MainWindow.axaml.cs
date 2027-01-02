using System.Diagnostics;
using AstroForge.App.Services;
using AstroForge.Core.Export;
using AstroForge.Core.IO;
using AstroForge.CrossPlatform.Project;
using AstroForge.CrossPlatform.Views;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using static AstroForge.CrossPlatform.Text;

namespace AstroForge.CrossPlatform;

/// <summary>The window: what is on screen and when. Folders, sessions and files are in MainWindow.Files.cs, the start page in MainWindow.Start.cs, menus in MainWindow.Menus.cs.</summary>
public sealed partial class MainWindow : Window
{
    private readonly ProjectSession _session;
    private CancellationTokenSource? _copying;
    private ExportExecutionControl? _copy;
    private Task _editing = Task.CompletedTask;
    private bool _refreshing;

    public MainWindow() : this(new ProjectSession(AppStateStore.Load())) { }

    public MainWindow(ProjectSession session, Updater? updates = null)
    {
        _session = session;
        Use(session.State.UiLanguage);
        Motion.Off |= session.State.ReducedMotion;
        InitializeComponent();
        FitScreen();
        Updates = updates ?? new Updater(session);
        // The title bar is part of the window. Linux window managers draw their own.
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS())
        {
            ExtendClientAreaToDecorationsHint = true;
            ExtendClientAreaTitleBarHeightHint = TopBar.Height;
            TopRight.Margin = new(0, 0, OperatingSystem.IsWindows() ? 150 : 16, 0);
            if (OperatingSystem.IsMacOS()) TopLeft.Margin = new(84, 0, 0, 0);
        }
        else TopRight.Margin = new(0, 0, 16, 0);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => { DropHint.IsVisible = false; if (_session.IsEmpty) ReadyForDrop(false); });
        AddHandler(DragDrop.DropEvent, OnDrop);
        Root.SizeChanged += (_, _) => { Fit(); ShowUpdate(); };
        NameBox.SizeChanged += (_, _) => SayName();
        TopLeft.SizeChanged += (_, _) => FitHeading();
        TopRight.SizeChanged += (_, _) => FitHeading();
        Detail.SizeChanged += (_, _) => FitFacts();
        Opened += (_, _) => TidyFrame();
        Opened += (_, _) => { _session.Changed += Later; _session.Read += Seen; Updates.Changed += ShowUpdate; ShowUpdate(); Show_(); };
        Closed += (_, _) => { _session.Changed -= Later; _session.Read -= Seen; Updates.Changed -= ShowUpdate; };
        PrepareMap();
        PrepareStart();
        Closing += (_, args) => { if (_copying is not null) { args.Cancel = true; _copying.Cancel(); } };
        Show_();
    }

    /// <summary>Opens whole where the screen is smaller than the window would like: a laptop with large text, or this computer seen from a tablet.</summary>
    private void FitScreen()
    {
        if (RoomOn(this) is not { } room || Width <= room.Width - 24 && Height <= room.Height - 24) return;
        (Width, Height) = (Math.Clamp(room.Width * 0.92, MinWidth, Math.Max(MinWidth, Width)), Math.Clamp(room.Height * 0.88, MinHeight, Math.Max(MinHeight, Height)));
        WindowState = WindowState.Maximized;
    }

    /// <summary>The free part of the screen a window is on, in the window's own units.</summary>
    internal static Size? RoomOn(Window window) => (window.Screens.ScreenFromWindow(window) ?? window.Screens.Primary) is { Scaling: > 0 } screen
        ? new(screen.WorkingArea.Width / screen.Scaling, screen.WorkingArea.Height / screen.Scaling) : null;

    private void Fit()
    {
        // Below this height title, notes and dates would leave the nights a strip.
        Map.Low = Root.Bounds.Height is > 0 and < 600;
        Root.Classes.Set("low", Map.Low);
        ProjectPage.Margin = new(28, Map.Low ? -TopBar.Height : 0, 28, 0);
        Heading.Height = Map.Low ? TopBar.Height : double.NaN;
        // The button after the words stays inside.
        FooterText.MaxWidth = Math.Max(200, Root.Bounds.Width - 260);
        FitHeading();
        var wide = Root.Bounds.Width >= 1180;
        // Folders and sessions side by side need room for both: in a narrow window the sessions say the same.
        FolderPane.IsVisible = Root.Bounds.Width >= 1000;
        (Panes.ColumnDefinitions[0].Width, Panes.ColumnSpacing) = FolderPane.IsVisible ? (new GridLength(Root.Bounds.Width >= 1900 ? 460 : Root.Bounds.Width >= 1250 ? 380 : 300), 14d) : (new GridLength(0), 0d);
        (Resources["FocalColumn"], Resources["BiasColumn"], Resources["WideTable"]) = (wide ? new GridLength(0.85, GridUnitType.Star) : new GridLength(0), wide ? new GridLength(1, GridUnitType.Star) : new GridLength(0), wide);
        PlaceDetail();
    }

    private IReadOnlyList<TargetChoice> _choices = [];

    /// <summary>The line over the nights, in order of need: the name, the other targets side by side or behind one button, and the summary only when it fits whole.</summary>
    private void FitHeading()
    {
        // In a low window it lies in the bar above, between the way back and the commands.
        var (left, right) = Map.Low ? (TopLeft.Margin.Left + TopLeft.Bounds.Width - 14, TopRight.Bounds.Width + TopRight.Margin.Right - 12) : (0, 0);
        Heading.Margin = new(left, 0, right, Map.Low ? 0 : 8);
        var room = Root.Bounds.Width - 56 - left - right;
        if (room <= 0) return;
        var (size, several) = (Map.Low ? 19 : 32, _choices.Count > 1);
        var name = Wide(ProjectTitle.Text, size, FontWeight.SemiBold);
        var each = _choices.Sum(choice => Wide(choice.Name, 14, FontWeight.Medium) + Wide(choice.Hours, 14, FontWeight.Normal) + (choice.Made ? 21 : 0) + 38);
        (TargetList.IsVisible, TargetsButton.IsVisible) = (several && name + 24 + each <= room, several && name + 24 + each > room);
        // "All together" is a way to choose, not one of them.
        var others = _session.Targets.Count(target => _choices.Any(choice => choice.Key == target.Key && !choice.Chosen));
        var more = others == _session.Targets.Count ? T("Scegli un soggetto", "Choose a target") : others == 1 ? T("Un altro soggetto", "Another target") : T($"Altri {others} soggetti", $"{others} more targets");
        TargetsButton.Content = more;
        room -= TargetList.IsVisible ? each + 24 : TargetsButton.IsVisible ? Wide(more, 14, FontWeight.Medium) + 50 : 0;
        ProjectTitle.MaxWidth = Math.Max(90, room);
        // The rings say it in the middle.
        Summary.IsVisible = _asList && name + 16 + Wide(SummaryOf(), Map.Low ? 13.5 : 15, FontWeight.Normal) <= room;
    }

    private double Wide(string? text, double size, FontWeight weight) => string.IsNullOrEmpty(text) ? 0
        : new FormattedText(text, Culture, FlowDirection.LeftToRight, new Typeface(FontFamily, FontStyle.Normal, weight), size, null).WidthIncludingTrailingWhitespace + 1;

    private void FitFacts()
    {
        // In a low window what was recognised lies beside the files: one above the other, neither could be read.
        var split = Map.Low && FactsScroll.IsVisible;
        if (split != DetailParts.ColumnDefinitions.Count > 1)
        {
            DetailParts.ColumnDefinitions = new(split ? "*,*" : "*");
            Grid.SetRowSpan(FactsScroll, split ? 2 : 1);
            Grid.SetRowSpan(FilesPart, split ? 2 : 1);
            Grid.SetRow(FilesPart, split ? 2 : 3);
            Grid.SetColumn(FilesPart, split ? 1 : 0);
            FilesPart.Margin = new(0, split ? 14 : 10, 0, 0);
        }
        // A little less than there is: to the last point, rounding would send the second column below.
        var width = Detail.Bounds.Width / (split ? 2 : 1) - 42;
        var beside = width >= 480;
        RecognisedSide.Width = AssignedSide.Width = Math.Max(0, beside ? (width - 28) / 2 : width);
        RecognisedSide.Margin = beside ? new Thickness(0, 0, 28, 0) : new Thickness(0, 0, 0, 14);
        // The files keep a good part of the height, whatever there is to say above them.
        FactsScroll.MaxHeight = split ? double.PositiveInfinity : Math.Max(120, Detail.Bounds.Height * 0.5);
    }

    /// <summary>The frame brings a title of its own, which would lie over ours, and a full-screen button between it and the others.</summary>
    private void TidyFrame()
    {
        foreach (var part in (this.GetVisualAncestors().LastOrDefault() ?? this).GetVisualDescendants().OfType<Control>().Where(part => part.Name is "PART_TitleTextPanel" or "PART_FullScreenButton").ToList()) part.IsVisible = false;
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

    private object? _shownAnalysis, _shownTarget, _shownResults;
    private int _shownExcluded = -1;

    private void Show_()
    {
        var empty = _session.IsEmpty;
        if (empty) (Sky.IsVisible, Sky.Opacity) = (true, 1);
        else if (StartPage.IsVisible) Map.Pole = Sky.Pole;
        StartPage.IsVisible = AppName.IsVisible = empty;
        if (empty) ReadyForDrop(false);
        NewButton.IsVisible = ViewButton.IsVisible = FoldersButton.IsVisible = !empty;
        ProjectPage.IsVisible = SaveBar.IsVisible = !empty;
        LibraryButton.Content = _session.State.MasterLibraries.Count == 0 ? T("Collega la libreria Master", "Link the master library") : T("Libreria Master", "Master library");
        if (empty) { (_shownAnalysis, _shownExcluded, _open, _offered) = (null, -1, null, null); Map.Clear(); Map.IsVisible = false; ShowStart(); return; }
        _shownProjects = null;
        ShowProject();
        // Nothing came of the reading: the sky gives the window back, with what went wrong.
        if (!_session.IsReading && Map.IsWaiting) Map.Clear();
        ShowFields();
        ShowFooter();
        // Files read without a sky, or already: nothing is left of the start page.
        if (!Map.InSky) Sky.IsVisible = false;
    }

    private void ShowProject()
    {
        var kept = _session.KeptLights.Count;
        var choices = _session.TargetChoices;
        if (!choices.SequenceEqual(_choices)) TargetList.ItemsSource = choices.Count > 1 ? choices : null;
        _choices = choices;
        ProjectTitle.Text = _session.Name.Length > 0 ? _session.Name : _session.IsReading ? T("Leggo i file…", "Reading the files…") : _session.Lights.Count > 0 ? T("Progetto senza nome", "Unnamed project") : T("Nessun Light", "No Lights");
        Summary.Text = SummaryOf();
        FitHeading();

        // Rebuilt only when what they show changed, so an open menu or the scroll position survive progress reports.
        var excluded = _session.Lights.Count - kept;
        var results = _session.State.CreatePixInsightOutputFolder ? _session.State.PixInsightOutputFolderName : "";
        if (ReferenceEquals(_shownAnalysis, _session.Analysis) && excluded == _shownExcluded && Equals(_shownTarget, _session.Target?.Key) && Equals(results, _shownResults)) return;
        (_shownAnalysis, _shownExcluded, _shownTarget, _shownResults) = (_session.Analysis, excluded, _session.Target?.Key, results);
        ShowFolders();
    }

    private string SummaryOf() => SummaryOf(_session.KeptLights.Sum(item => item.Light.ExposureSeconds.Value ?? 0), _session.KeptLights.Count, _session.KeptLights.Select(item => item.Light.SessionId.Value).Distinct().Count());
    private static string SummaryOf(double seconds, int frames, int nights) => frames == 0 ? "" : $"{UiFormat.Duration(seconds)}, {UiFormat.Count(frames, T("posa", "frame"), T("pose", "frames"))}, {UiFormat.Count(nights, T("notte", "night"), T("notti", "nights"))}";

    // ---- Name, place, results ----

    private void ShowFields()
    {
        var copying = _copying is not null;
        // As tall as the fields it takes the place of: the map above must not move.
        if (copying && Fields.IsVisible) CopyArea.MinHeight = Fields.Bounds.Height;
        Fields.IsVisible = !copying;
        CopyArea.IsVisible = copying;
        // What is being typed is never replaced under the cursor.
        if (!NameBox.IsFocused) NameBox.Text = _session.Name;
        if (!PlaceBox.IsFocused) PlaceBox.Text = _session.BaseFolder ?? "";
        if (!ResultsBox.IsFocused) ResultsBox.Text = _session.State.PixInsightOutputFolderName;
        ResultsCheck.IsChecked = _session.State.CreatePixInsightOutputFolder;
        // A finished project keeps its name and place: they stay readable, and the button opens the folder instead.
        NameBox.IsReadOnly = PlaceBox.IsReadOnly = !_session.CanMove;
        PlaceButton.Content = _session.CanMove ? T("Sfoglia", "Browse") : T("Apri cartella", "Open folder");
        PlaceButton.IsVisible = _session.CanMove || _session.TargetFolder is not null;
        ResultsCheck.IsEnabled = _session.CreatedRoot is null;
        ResultsBox.IsEnabled = ResultsCheck.IsEnabled && _session.State.CreatePixInsightOutputFolder;
        ToolTip.SetTip(PlaceBox, _session.TargetFolder);
        ToolTip.SetTip(PlaceHint, _session.TargetFolder);
        PlaceHint.Text = _session.BaseFolder is null ? T("Scegli dove salvare il progetto", "Choose where to save the project") : string.Join(", ", new[] { _session.TargetFolder, FreeLine() }.Where(part => !string.IsNullOrEmpty(part)));
        ApartButton.IsVisible = _session.Joined && _session.CreatedRoot is null;
        // In a low window only what can be acted on keeps its line.
        NameNote.Classes.Set("note", !ApartButton.IsVisible);
        SayName();
    }

    /// <summary>What is known about the name, under it: in a few words where the field is narrow, or they would run into the next one.</summary>
    private void SayName()
    {
        var left = NameBox.Bounds.Width - Wide(ApartButton.Content as string, 12.5, FontWeight.SemiBold) - 16;
        // The button already says "add to the project": with no room for words the link is enough.
        var joined = new[] { T("Esiste già: le pose si aggiungono.", "It exists: the frames join it."), T("Esiste già.", "It exists.") }.FirstOrDefault(words => Wide(words, 12.5, FontWeight.Normal) <= left) ?? "";
        NameHint.Text = _session.CreatedRoot is not null ? "" : _session.Joined ? joined
            : _session.Existing is not null ? T("Progetto già creato", "Already made") : _session.NamedBySky ? T("Dalle coordinate", "From the coordinates") : "";
    }

    private string FreeLine()
    {
        if (_session.BaseFolder is not { } target) return "";
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(target)!);
            return drive.IsReady ? T($"{UiFormat.Size(drive.AvailableFreeSpace)} liberi", $"{UiFormat.Size(drive.AvailableFreeSpace)} free") : T("il disco non è collegato", "the drive is not connected");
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
    private void Field_TextChanged(object? sender, TextChangedEventArgs e)
    {
        if (sender is not TextBox { IsFocused: true } box) return;
        MainButton.IsEnabled = Ready;
        if (box == NameBox && !string.IsNullOrWhiteSpace(box.Text)) { ProjectTitle.Text = box.Text.Trim(); FitHeading(); }
    }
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

    // ---- What happens next ----

    private void ShowFooter()
    {
        var created = _session.CreatedRoot is not null;
        Panes.IsEnabled = Detail.IsEnabled = TargetList.IsEnabled = TargetsButton.IsEnabled = TopLeft.IsEnabled = TopRight.IsEnabled = _copying is null;
        ShowQuestion();
        SecondButton.IsVisible = created || _copying is not null;
        SecondButton.Content = _copying is not null ? T("Interrompi", "Stop") : Next is { } next ? T($"Passa a {next.Name}", $"Go on to {next.Name}") : T("Apri cartella", "Open folder");
        FooterText.Foreground = Brush(_session.NoticeIsProblem ? "Problem" : _session.Open > 0 && _session.Notice.Length == 0 ? "Ask" : "Ink");
        MainNote.IsVisible = false;
        if (_copying is not null)
        {
            MainButton.IsEnabled = true;
            MainText.Text = _copy!.IsPaused ? T("Riprendi", "Resume") : T("Pausa", "Pause");
            Foot("");
            return;
        }
        MainButton.IsEnabled = Ready;
        if (created)
        {
            MainText.Text = T("Apri in PixInsight", "Open in PixInsight");
            Foot(_session.Notice.Length > 0 ? _session.Notice : T("Progetto pronto. I file sono copiati e verificati.", "Project ready. The files are copied and verified."));
            return;
        }
        var amount = _session.IsReading ? null : _session.ToCopy();
        MainText.Text = NeedsPlace ? T("Scegli dove", "Choose where")
            : amount is { Files: 0 } ? T("Prepara per PixInsight", "Prepare for PixInsight")
            : _session.Existing is not null ? T("Aggiungi al progetto", "Add to the project") : T("Crea progetto", "Create project");
        if (amount is { } copy)
        {
            MainNote.IsVisible = true;
            MainNote.Text = copy.Files == 0 ? T("tutti i file ci sono già", "every file is there already") : T($"{copy.Files} file, {UiFormat.Size(copy.Bytes)}", $"{copy.Files} files, {UiFormat.Size(copy.Bytes)}");
        }
        // Another object of files already read takes a moment: a line that comes and goes would only shake the map.
        Foot(_session.IsSwitching ? "" : _session.IsReading ? T($"Leggo i file… {_session.Progress * 100:0}%", $"Reading the files… {_session.Progress * 100:0}%")
            : _session.Notice.Length > 0 ? _session.Notice
            : _session.Open > 0 ? OpenText(_session.Open)
            : _session.Name.Length == 0 && _session.KeptLights.Count > 0 ? T("Dai un nome al progetto per crearlo.", "Give the project a name to create it.")
            : _session.KeptLights.Count == 0 && _session.Lights.Count > 0 ? T("Nessuna notte scelta: metti la spunta a quelle da usare.", "No night chosen: tick the ones to use.") : "");

        void Foot(string text)
        {
            FooterText.Text = text;
            Footer.IsVisible = text.Length > 0;
            FooterButton.IsVisible = text.Length > 0 && Waiting && !_session.IsReading && _session.Notice.Length == 0;
            FooterButton.Content = _session.State.MasterLibraries.Count == 0 && !_rows.Any(row => row.Flat.NeedsYou) ? T("Collegala", "Link it") : T("Mostra", "Show me");
        }
    }

    private void ShowQuestion()
    {
        var doubt = _copying is null && !_session.IsReading && _session.CreatedRoot is null ? _session.Doubts.FirstOrDefault() : null;
        Question.IsVisible = doubt is not null;
        if (doubt is null) return;
        var what = $"{doubt.Frames.Count} {doubt.Kind}";
        var night = UiFormat.Night(doubt.Night);
        QuestionText.Text = T($"{what} del {night} dicono {doubt.Written}, ma stanno nella cartella {doubt.Folder}. Che filtro c’era?", $"{what} of {night} say {doubt.Written}, but are kept in the {doubt.Folder} folder. Which filter was on?");
        (FirstAnswer.Content, FirstAnswer.Tag, SecondAnswer.Content, SecondAnswer.Tag) = (doubt.Folder, doubt.Folder, doubt.Written, doubt.Written);
    }

    // The frames in question light up on the map while the question is being read.
    private void Question_Entered(object? sender, PointerEventArgs e) => Map.PickOut(_session.Doubts.FirstOrDefault()?.Frames.Select(frame => frame.Path));
    private void Question_Exited(object? sender, PointerEventArgs e) => Map.PickOut(null);

    private async void Answer_Click(object? sender, RoutedEventArgs e) => await Safely(async () =>
    {
        if (_session.Doubts.FirstOrDefault() is { } doubt && sender is Button { Tag: string filter }) { Map.PickOut(null); await _session.NameFilterAsync(doubt.Frames, filter); }
    });

    /// <summary>Another object of the same folders still without its project.</summary>
    private TargetChoice? Next => _session.TargetChoices.FirstOrDefault(choice => !choice.Chosen && !choice.Made);

    private bool Waiting => _copying is null && _session.CreatedRoot is null && _session.Open > 0;

    /// <summary>Straight to what waits for an answer, even where it is out of sight; or to the library, when there is none.</summary>
    private async void Footer_Click(object? sender, RoutedEventArgs e) => await Safely(async () =>
    {
        if (!Waiting || _rows.SelectMany(row => row.Open).FirstOrDefault() is not { } cell) return;
        if (_session.State.MasterLibraries.Count == 0 && !_rows.Any(row => row.Flat.NeedsYou)) await AddLibraryAsync();
        else if (_asList) ShowCandidates(FooterButton, cell);
        else Map.Go(shown => shown.Tracks.FirstOrDefault(track => track.Missing));
    });

    private string OpenText(int lights) => _session.State.MasterLibraries.Count == 0
        ? T($"{UiFormat.Count(lights, "posa", "pose")} senza calibrazione completa. I tuoi Master sono in una cartella?", $"{UiFormat.Count(lights, "frame is", "frames are")} not fully calibrated. Are your masters in a folder?")
        : T($"{UiFormat.Count(lights, "posa", "pose")} senza calibrazione completa: clicca dove vedi ambra per scegliere, o per {(lights == 1 ? "lasciarla" : "lasciarle")} fuori.", $"{UiFormat.Count(lights, "frame is", "frames are")} not fully calibrated: click where you see amber to choose, or to leave {(lights == 1 ? "it" : "them")} out.");
    private bool NeedsPlace => _session.BaseFolder is null && _session.KeptLights.Count > 0 && _session.Open == 0;
    private static IBrush Brush(string key) => (IBrush)Application.Current!.FindResource(key)!;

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
    private async void Target_Click(object? sender, RoutedEventArgs e) { if (_copying is null) await Safely(() => _session.ChooseTargetAsync((string)((Button)sender!).Tag!)); }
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
        Map.StartCopy(_session.FilesToCopy());
        Bar.Value = 0;
        CopyText.Text = T("Controllo spazio e file…", "Checking space and files…");
        CopyDetail.Text = "";
        Show_();
        try
        {
            await _session.CreateAsync(new Progress<ExportProgress>(ShowCopied), _copy, _copying.Token);
        }
        finally
        {
            _copying.Dispose();
            _copying = null;
            _copy = null;
            Map.EndCopy(_session.CreatedRoot is not null);
            Show_();
        }
    }

    private void ShowCopied(ExportProgress item)
    {
        Bar.Value = item.TotalBytes == 0 ? 0 : (double)item.BytesCopied / item.TotalBytes;
        if (item.Source is { } source) Map.Done(source);
        if (_copying is null || _copy?.IsPaused == true) return;
        var left = item.EstimatedRemaining is { TotalSeconds: > 5 } time ? T($", ancora {Remaining(time)}", $", {Remaining(time)} left") : "";
        CopyText.Text = T($"Copio e verifico: {item.Completed} file su {item.Total}{left}", $"Copying and verifying: {item.Completed} of {item.Total} files{left}");
        CopyDetail.Text = T($"{UiFormat.Size(item.BytesCopied)} di {UiFormat.Size(item.TotalBytes)}", $"{UiFormat.Size(item.BytesCopied)} of {UiFormat.Size(item.TotalBytes)}");
    }

    /// <summary>The copy as it looks, without copying anything: for the film.</summary>
    internal void Rehearse(ExportProgress? item)
    {
        if (item is null)
        {
            (_copying, _copy) = (null, null);
            Map.EndCopy(true);
            Show_();
            Question.IsVisible = false;
            (MainText.Text, MainNote.IsVisible, FooterText.Text, Footer.IsVisible) = (T("Apri in PixInsight", "Open in PixInsight"), false, T("Progetto pronto. I file sono copiati e verificati.", "Project ready. The files are copied and verified."), true);
            return;
        }
        if (_copying is null) { (_copying, _copy) = (new(), new()); Map.StartCopy(_session.FilesToCopy()); Show_(); }
        ShowCopied(item);
    }

    private static string Remaining(TimeSpan time) => time.TotalSeconds < 60 ? $"{Math.Ceiling(time.TotalSeconds / 5) * 5:0} s" : UiFormat.Duration(time.TotalSeconds);

    private async void Second_Click(object? sender, RoutedEventArgs e) => await Safely(async () =>
    {
        if (_copying is not null) _copying.Cancel();
        else if (Next is { } next) await _session.ChooseTargetAsync(next.Key);
        else if (_session.CreatedRoot is { } root) OpenPath(root);
    });

    // ---- Drag and drop, keys ----

    private bool OverLibrary(DragEventArgs e) => LibraryButton.Bounds.Inflate(12).Contains(e.GetPosition(TopRight));

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var welcome = _copying is null && e.DataTransfer.Contains(DataFormat.File);
        e.DragEffects = welcome ? DragDropEffects.Copy : DragDropEffects.None;
        if (_session.IsEmpty) { ReadyForDrop(welcome, OverLibrary(e)); return; }
        DropHint.IsVisible = welcome;
        DropText.Text = OverLibrary(e) ? T("Usa come libreria Master", "Use as master library") : T("Aggiungi al progetto", "Add to the project");
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        DropHint.IsVisible = false;
        if (_session.IsEmpty) ReadyForDrop(false);
        if (_copying is not null) return;
        var target = OverLibrary(e) ? DropTarget.MasterLibrary : DropTarget.Captures;
        var paths = e.DataTransfer.TryGetFiles()?.Select(item => item.TryGetLocalPath()).OfType<string>().ToList() ?? [];
        Activate();
        await Safely(() => _session.AddAsync(paths, target));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        var control = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        switch (e.Key)
        {
            // As a click on the sky does.
            case Key.Escape or Key.Space or Key.Enter when !control && !_asList && Map.IsMoving && FocusManager?.GetFocusedElement() is not TextBox: Map.Skip(); break;
            case Key.N when control: New_Click(null, new()); break;
            case Key.O when control: Open_Click(null, new()); break;
            case Key.Enter when control: Main_Click(null, new()); break;
            case Key.Escape when _open is not null: Overview_Click(null, new()); break;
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
