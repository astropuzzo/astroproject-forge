using AstroForge.App.Services;
using AstroForge.Core.Equipment;
using AstroForge.Core.IO;
using AstroForge.Core.Models;
using AstroForge.CrossPlatform.Project;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using static AstroForge.CrossPlatform.Text;

namespace AstroForge.CrossPlatform;

/// <summary>Menus and windows that change what was recognised or assigned.</summary>
public sealed partial class MainWindow
{
    private async void Settings_Click(object? sender, RoutedEventArgs e) => await Safely(async () =>
    {
        var language = _session.State.UiLanguage;
        await new SettingsWindow(_session, Updates).ShowDialog(this);
        if (language == _session.State.UiLanguage) return;
        // Texts are read when a window is built: a new language means a new window on the same project.
        var next = new MainWindow(_session, Updates) { Position = Position, Width = Width, Height = Height, WindowState = WindowState, WindowStartupLocation = WindowStartupLocation.Manual };
        if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop) desktop.MainWindow = next;
        next.Show();
        Close();
    });

    /// <summary>A new version has a button of its own, and only while there is one.</summary>
    private void ShowUpdate()
    {
        UpdateButton.IsVisible = Updates.Available is not null;
        UpdateButton.IsEnabled = !Updates.IsFetching;
        // In a narrow window the name of the project needs the room more than the number does.
        UpdateButton.Content = Updates.IsReady && Root.Bounds.Width < 1000 ? T("Aggiorna", "Update") : SettingsWindow.UpdateText(Updates);
    }

    private async void Update_Click(object? sender, RoutedEventArgs e) => await Safely(async () =>
    {
        if (_copying is not null) return;
        if (Updates.IsReady) { if (await Updates.InstallAsync() is { Length: > 0 } said) _session.Say(said); }
        else if (!await Updates.FetchAsync()) _session.Say(Updates.Problem, true);
    });

    private async Task CorrectAsync(IReadOnlyList<FrameMetadata> frames, string title)
    {
        if (_copying is null && await new DataWindow(frames, title).ShowDialog<Action<FrameOverrides>?>(this) is { } change) await _session.CorrectAsync(frames, change);
    }

    private void Cell_Click(object? sender, RoutedEventArgs e) { if (sender is Button { Tag: CalibrationCell cell } button) ShowCandidates(button, cell); }

    /// <summary>What could calibrate a night, with what fits first.</summary>
    private void ShowCandidates(Control at, CalibrationCell cell)
    {
        var candidates = cell.Row.CandidatesFor(cell.Kind);
        var name = cell.Kind.ToString();
        var list = new StackPanel { Spacing = 2 };
        Flyout? flyout = null;
        if (cell.NeedsYou && cell.Row.Asked(cell.Kind) is { } asked) list.Children.Add(new TextBlock { Text = asked, TextWrapping = TextWrapping.Wrap, FontSize = 13, Margin = new(0, 0, 0, 6) });
        foreach (var candidate in candidates)
        {
            var usable = candidate.Fits || candidate.OtherName;
            var title = new TextBlock { Text = candidate.Title, FontWeight = candidate.Chosen ? FontWeight.SemiBold : usable ? FontWeight.Medium : FontWeight.Normal };
            if (usable) title.Foreground = Brush("Ink");
            var text = new StackPanel { Children = { title, Quiet(candidate.Chosen ? T("in uso · ", "in use · ") + candidate.Detail : candidate.Detail) } };
            var item = new Button { Classes = { "plain" }, Content = text, IsEnabled = usable, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Left };
            item.Click += async (_, _) =>
            {
                flyout?.Hide();
                await Safely(() => candidate.OtherName ? _session.NameFilterAsync(cell.Row.FramesOf(cell.Kind, candidate.Frame), cell.Row.Lights[0].FilterName.Value!) : _session.ChooseAsync(cell.Kind, cell.Row.Asking(cell.Kind), candidate.Frame));
            };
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
        var ways = new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Margin = new(8, 10, 8, 2) };
        if (cell.NeedsYou)
        {
            // Often one frame taken with the sensor still warm: leaving it out is the quick way.
            var open = cell.Row.Asking(cell.Kind);
            var leave = new Button { Content = open.Count == cell.Row.Items.Count ? T("Lascia fuori la notte", "Leave the night out") : open.Count == 1 ? T("Lascia fuori questa posa", "Leave this frame out") : T($"Lascia fuori queste {open.Count} pose", $"Leave these {open.Count} frames out") };
            leave.Click += (_, _) => { flyout?.Hide(); _session.Include(open, false); };
            ways.Children.Add(leave);
        }
        if (cell.NeedsYou && !candidates.Any(candidate => candidate.Fits))
        {
            if (cell.Kind == FrameKind.Bias) list.Children.Add(Quiet(T("Vanno bene anche i Dark Flat.", "Dark Flats work too.")));
            var add = new Button { Content = cell.Kind == FrameKind.Flat ? T("Aggiungi la cartella dei Flat", "Add the Flats folder") : T("Collega una libreria Master", "Link a master library") };
            add.Click += async (_, _) => { flyout?.Hide(); if (cell.Kind == FrameKind.Flat) AddFolder_Click(null, new()); else await AddLibraryAsync(); };
            ways.Children.Add(add);
        }
        if (ways.Children.Count > 0) list.Children.Add(ways);
        flyout = Open(at, candidates.Count == 0 ? T($"Nessun {name} trovato", $"No {name} found")
            : candidates.Any(candidate => candidate.Fits) ? T($"Quale {name} usare", $"Which {name} to use") : T($"Nessun {name} adatto. I più vicini:", $"No {name} fits. The nearest:"), list);
    }

    private void Filter_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: NightRow row } button) ShowFilters(button, row);
    }

    private void ShowFilters(Control at, NightRow row)
    {
        if (row.Lights[0].FilterName.Value is null) return;
        Flyout? flyout = null;
        var picker = Pickers.Filters(row, async id => { flyout?.Hide(); await Safely(() => _session.SetFilterAsync(row.Lights[0], id)); }, _session);
        flyout = Open(at, T($"Che filtro è “{row.Filter}”?", $"Which filter is “{row.Filter}”?"), picker);
        Dispatcher.UIThread.Post(() => (picker.Children[0] as TextBox)?.Focus(), DispatcherPriority.Background);
    }

    /// <summary>Every target found in the folders, with its hours in each filter: for an archive of them, where a row of buttons would leave the window.</summary>
    private void Targets_Click(object? sender, RoutedEventArgs e)
    {
        Flyout? flyout = null;
        var list = new StackPanel { Spacing = 2 };
        foreach (var choice in _choices)
        {
            var lights = _session.Targets.FirstOrDefault(target => target.Key == choice.Key)?.Lights ?? _session.Targets.SelectMany(target => target.Lights).ToList();
            var filters = lights.GroupBy(light => light.FilterName.Value ?? T("senza filtro", "no filter"), StringComparer.OrdinalIgnoreCase)
                .Select(group => (Name: group.Key, Seconds: group.Sum(light => light.ExposureSeconds.Value ?? 0), Light: group.First())).OrderByDescending(filter => filter.Seconds).ToList();
            var colours = filters.SelectMany(filter => NightRow.SwatchOf(_session.FilterOf(filter.Light))).DistinctBy(brush => (brush as ISolidColorBrush)?.Color).Take(4).ToList();
            var nights = lights.Select(light => light.SessionId.Value).Distinct().Count();
            var name = new TextBlock { Text = choice.Name, FontWeight = choice.Chosen ? FontWeight.SemiBold : FontWeight.Medium, Foreground = Brush("Ink"), TextTrimming = TextTrimming.CharacterEllipsis };
            var facts = new StackPanel { Children = { name, Quiet(string.Join(", ", filters.Take(4).Select(filter => $"{filter.Name} {UiFormat.Duration(filter.Seconds)}"))),
                Quiet(string.Join(", ", new[] { choice.Chosen ? T("aperto ora", "open now") : "", choice.Made ? T("progetto creato", "project made") : "", UiFormat.Count(nights, T("notte", "night"), T("notti", "nights")) }.Where(part => part.Length > 0))) } };
            var hours = new TextBlock { Text = choice.Hours, Foreground = Brush("Ink"), VerticalAlignment = VerticalAlignment.Top };
            Grid.SetColumn(facts, 1);
            Grid.SetColumn(hours, 2);
            var item = new Button
            {
                Classes = { "plain" }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, IsEnabled = !choice.Chosen,
                Content = new Grid { ColumnDefinitions = new("Auto,*,Auto"), ColumnSpacing = 12, Children = { new Views.FolderIcon { Colours = colours, VerticalAlignment = VerticalAlignment.Center }, facts, hours } }
            };
            AutomationProperties.SetName(item, $"{choice.Name}, {choice.Hours}");
            item.Click += async (_, _) =>
            {
                flyout?.Hide();
                if (_copying is null) await Safely(() => _session.ChooseTargetAsync(choice.Key));
            };
            list.Children.Add(item);
        }
        flyout = Open(TargetsButton, T($"{_session.Targets.Count} soggetti in queste cartelle", $"{_session.Targets.Count} targets in these folders"), list);
    }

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
        var shelves = new StackPanel { Spacing = 14, Margin = new(0, 10, 0, 0) };
        list.Children.Add(shelves);
        list.Children.Add(add);
        flyout = Open(LibraryButton, T("Dark e Bias usati per ogni progetto", "Darks and Bias used for every project"), list);
        _ = Safely(async () =>
        {
            var masters = await _session.LibraryAsync();
            foreach (var shelf in DarkShelf.Of(masters, _session.KeptLights)) shelves.Children.Add(ShelfOf(shelf));
            var biases = masters.Where(frame => frame.Kind == FrameKind.Bias).Select(frame => NightRow.TitleOf(frame, FrameKind.Bias)).Distinct().ToList();
            if (biases.Count > 0) shelves.Children.Add(new StackPanel { Spacing = 2, Children = { new TextBlock { Text = "Bias", FontWeight = FontWeight.SemiBold }, Quiet(string.Join("; ", biases)) } });
            if (masters.Count == 0) shelves.Children.Add(Quiet(T("Nessun Master in questa cartella.", "No masters in this folder.")));
        });
    }

    /// <summary>A shelf of Darks: exposures across, temperatures down. Ringed the ones this project uses, dashed the ones it waits for.</summary>
    private static StackPanel ShelfOf(DarkShelf shelf)
    {
        var grid = new Grid { ColumnDefinitions = new("58," + string.Join(',', shelf.Exposures.Select(_ => "42"))), RowDefinitions = new("22," + string.Join(',', shelf.Temperatures.Select(_ => "30"))) };
        void Put(Control what, int row, int column) { Grid.SetRow(what, row); Grid.SetColumn(what, column); grid.Children.Add(what); }
        for (var column = 0; column < shelf.Exposures.Count; column++)
            Put(new TextBlock { Text = UiFormat.Number(shelf.Exposures[column]) + (column == 0 ? " s" : ""), Classes = { "quiet", "small" }, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, 0, column + 1);
        for (var row = 0; row < shelf.Temperatures.Count; row++)
        {
            Put(new TextBlock { Text = UiFormat.Celsius(shelf.Temperatures[row]), Classes = { "quiet", "small" }, VerticalAlignment = VerticalAlignment.Center }, row + 1, 0);
            for (var column = 0; column < shelf.Exposures.Count; column++)
            {
                var spot = (shelf.Exposures[column], shelf.Temperatures[row]);
                var (have, need) = (shelf.Have.Contains(spot), shelf.Need.Contains(spot));
                var cell = new Panel { Background = Brushes.Transparent, Children = { new Ellipse { Width = have ? 11 : 4, Height = have ? 11 : 4, Fill = have ? Brush("Ink") : Brush("Line"), IsVisible = have || !need } } };
                if (need) cell.Children.Add(new Ellipse { Width = 20, Height = 20, Stroke = have ? Brush("Ink") : Brush("Ask"), StrokeThickness = 1.5, StrokeDashArray = have ? null : [2.4, 1.8] });
                ToolTip.SetTip(cell, $"{UiFormat.Seconds(spot.Item1)}, {UiFormat.Celsius(spot.Item2)}: " + (have ? need ? T("c’è, e questo progetto lo usa", "there, and this project uses it") : T("c’è", "there") : need ? T("manca a questo progetto", "missing for this project") : T("non c’è", "not there")));
                Put(cell, row + 1, column + 1);
            }
        }
        var stack = new StackPanel { Spacing = 3, Children = { new TextBlock { Text = shelf.Title, FontWeight = FontWeight.SemiBold }, grid } };
        if (shelf.Missing is { Count: > 0 } missing)
            stack.Children.Add(new TextBlock { Foreground = Brush("Ask"), FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Text = T("Da riprendere: ", "To shoot: ") + string.Join("; ", missing.Select(item => $"{UiFormat.Seconds(item.Exposure)}, {UiFormat.Celsius(item.Temperature)}")) });
        return stack;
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
}
