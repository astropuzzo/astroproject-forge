using AstroForge.App.Services;
using AstroForge.Core.Equipment;
using AstroForge.Core.Filters;
using AstroForge.Core.IO;
using AstroForge.Core.Models;
using AstroForge.CrossPlatform.Project;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using static AstroForge.CrossPlatform.Text;

namespace AstroForge.CrossPlatform;

/// <summary>The project as folders, sessions and files: what was recognised, what goes where, and what calibrates it.</summary>
public sealed partial class MainWindow
{

    private FolderNode? _open;
    private IReadOnlyList<NightRow> _rows = [];
    private IReadOnlyList<FolderNode> _folders = [];
    private bool _choosing;

    private void ShowFolders()
    {
        _rows = NightRow.Build(_session);
        var closed = _folders.SelectMany(folder => folder.All).Where(folder => !folder.IsExpanded).Select(folder => folder.Key).ToHashSet();
        _folders = FolderNode.Build(_session, _rows);
        foreach (var folder in _folders.SelectMany(folder => folder.All)) folder.IsExpanded = !closed.Contains(folder.Key);
        _choosing = true;
        Tree.ItemsSource = _folders;
        _open = _open is { } before ? _folders.SelectMany(folder => folder.All).FirstOrDefault(folder => folder.Key == before.Key) : null;
        Tree.SelectedItem = _open;
        _choosing = false;
        ShowPane();
        ShowMap();
    }

    private void Tree_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_choosing) return;
        _open = Tree.SelectedItem as FolderNode;
        ShowPane();
    }

    private void Overview_Click(object? sender, RoutedEventArgs e) => Open_(null);
    private void Open_(FolderNode? folder)
    {
        _open = folder;
        _choosing = true;
        Tree.SelectedItem = folder;
        _choosing = false;
        ShowPane();
    }

    /// <summary>The table of every session, or of a filter's; one folder in full when it is a night or a set of Flats, Darks or Bias.</summary>
    private void ShowPane()
    {
        var filter = _open is { Key: var key } && key.StartsWith("L|", StringComparison.Ordinal) ? _open : null;
        var table = _open is null || _open.Key == "Light" || filter is not null;
        Overview.IsVisible = table;
        Detail.IsVisible = !table;
        Map.Selected = table ? null : _open!.Night?.Key;
        PlaceDetail();
        if (table)
        {
            var rows = filter is null ? _rows : _rows.Where(row => string.Equals(row.Filter, filter.Title, StringComparison.OrdinalIgnoreCase)).ToList();
            OverviewHead.Text = _session.IsReading && rows.Count == 0 ? T("Leggo i file…", "Reading the files…") : filter is null ? T("Sessioni riconosciute", "Sessions recognised") : T($"Sessioni in {filter.Title}", $"Sessions in {filter.Title}");
            Sessions.ItemsSource = rows;
            return;
        }
        ShowFolder(_open!);
    }

    private void ShowFolder(FolderNode folder)
    {
        DetailDot.IsVisible = (folder.Night?.Swatch ?? folder.Colours) is not null;
        DetailDot.Colours = folder.Night?.Swatch ?? folder.Colours;
        DetailHead.Text = folder.Night is { } night ? $"{string.Join(' ', night.Night.Split(' ').Take(2))}, {night.Filter}" : folder.Children.Count > 0 || folder.Key == "Results" ? folder.Title : $"{folder.Key[0] switch { 'F' => "Flat", 'D' => "Dark", _ => "Bias" }}: {folder.Title}";
        DetailCheck.IsVisible = folder.Night is not null;
        DetailCheck.IsChecked = folder.Night?.Included;
        DetailPlace.Text = folder.Folder.Length == 0 ? T("La cartella si decide quando la calibrazione è completa", "The folder is settled once the calibration is complete")
            : Path.Combine(_session.TargetFolder ?? T("progetto", "project"), folder.Folder);
        FactsScroll.IsVisible = folder.Night is not null;
        Recognised.Children.Clear();
        Assigned.Children.Clear();
        if (folder.Night is { } row)
        {
            var gear = NightRow.GearOf(_session, row.Lights[0]);
            Recognised.Children.Add(Fact(T("Filtro", "Filter"), row.FilterFull, null, row.FilterUnknown, row, Filter_Click, T("Cambia filtro", "Change filter")));
            if (gear is not null)
            {
                Recognised.Children.Add(Fact(T("Camera", "Camera"), gear.Camera.DisplayName, null, false, gear, Gear_Click, T("Correggi camera e telescopio", "Correct camera and telescope")));
                Recognised.Children.Add(Fact(T("Ottica", "Optics"), Optics(gear), Field(gear), false, gear, Gear_Click, T("Correggi camera e telescopio", "Correct camera and telescope")));
            }
            Recognised.Children.Add(Fact(T("Ripresa", "Capture"), row.DataText, null, false, row, Data_Click, T("Correggi gain, offset, temperatura, filtro e notte", "Correct gain, offset, temperature, filter and night")));
            foreach (var cell in row.Cells) Assigned.Children.Add(Fact(cell.Name, cell.Value, cell.Why, cell.NeedsYou, cell, Cell_Click, cell.Tip));
        }
        var frames = folder.Frames;
        FilesHead.Text = folder.Key == "Results" ? T("Questa cartella nasce vuota: ci scrive WBPP.", "This folder is made empty: WBPP writes in it.")
            : $"{UiFormat.Count(frames.Count, "file", T("file", "files"))}, {UiFormat.Size(frames.Sum(frame => frame.Length))}";
        SizeHead.IsVisible = ExposureHead.IsVisible = _asList;
        var rows = frames.Select(frame => FileRow.Of(frame, _session, _asList)).ToList();
        TimeHead.Width = rows.Select(file => file.TimeWidth).DefaultIfEmpty(58).Max();
        Files.ItemsSource = rows;
        FitFacts();
    }

    private static string Optics(InstrumentProfile gear)
    {
        var name = gear.Telescope.Telescope?.Name ?? gear.Telescope.RawName;
        var focal = gear.FocalMm is { } length ? $"{UiFormat.Number(length, "0")} mm{(gear.FocalRatio is { } ratio ? $" f/{UiFormat.Number(ratio, "0.#")}" : "")}" : "";
        return string.Join(", ", new[] { name, focal }.Where(part => part.Length > 0)) is { Length: > 0 } text ? text : T("non indicata nei file", "not in the files");
    }

    private static string? Field(InstrumentProfile gear)
    {
        var parts = new List<string>();
        if (gear.ReducerFactor is { } factor) parts.Add(factor < 1 ? T($"riduttore {UiFormat.Number(factor)}×", $"{UiFormat.Number(factor)}× reducer") : T($"moltiplicatore {UiFormat.Number(factor)}×", $"{UiFormat.Number(factor)}× extender"));
        if (gear.ImageScale is { } scale) parts.Add($"{UiFormat.Number(scale, "0.00")}″/px");
        if (gear.FieldOfView is { } field) parts.Add(T($"campo {UiFormat.Number(field.Width, "0.0")}° × {UiFormat.Number(field.Height, "0.0")}°", $"field {UiFormat.Number(field.Width, "0.0")}° × {UiFormat.Number(field.Height, "0.0")}°"));
        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    /// <summary>One line of facts: what it is, what was found, why, and that it can be changed.</summary>
    private static Button Fact(string name, string value, string? why, bool asks, object tag, EventHandler<RoutedEventArgs> click, string tip)
    {
        var text = new StackPanel { Spacing = 1, Children = { new TextBlock { Text = value, FontWeight = FontWeight.Medium, TextWrapping = TextWrapping.Wrap, Foreground = asks ? Brush("Ask") : Brush("Ink") } } };
        if (!string.IsNullOrEmpty(why)) text.Children.Add(Quiet(why));
        // Said over the end of the line while the pointer is there: a place of its own would push the words.
        var change = new Border { Classes = { "change" }, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Child = new TextBlock { Text = asks ? T("Scegli", "Choose") : T("Cambia", "Change"), Classes = { "small" } } };
        if (asks) change.Classes.Add("always");
        var line = new Grid { ColumnDefinitions = new("60,*"), ColumnSpacing = 6, Children = { new TextBlock { Text = name, Classes = { "quiet" } }, text, change } };
        Grid.SetColumn(text, 1);
        Grid.SetColumn(change, 1);
        var button = new Button { Classes = { "fact" }, Content = line, Tag = tag };
        AutomationProperties.SetName(button, $"{name}: {value}");
        ToolTip.SetTip(button, tip);
        button.Click += click;
        return button;
    }

    // ---- Where the files come from ----

    private void Folders_Click(object? sender, RoutedEventArgs e)
    {
        Flyout? flyout = null;
        var origins = new StackPanel { Spacing = 2 };
        foreach (var source in _session.Sources)
        {
            var mine = _session.FramesIn(source);
            origins.Children.Add(Origin(Path.GetFileName(Path.TrimEndingDirectorySeparator(source)) is { Length: > 0 } name ? name : source, source, Inside(mine), T("Togli", "Remove"), async () => { flyout?.Hide(); await _session.RemoveSourceAsync(source); }));
        }
        var add = new Button { Content = T("Aggiungi una cartella", "Add a folder"), Margin = new(0, 10, 0, 0) };
        add.Click += (_, _) => { flyout?.Hide(); AddFolder_Click(add, new()); };
        if (_session.Existing is { } project) origins.Children.Add(Origin(T("Già nel progetto", "Already in the project"), project.Root, Inside(project.Frames), null, null));
        foreach (var library in _session.State.MasterLibraries)
            origins.Children.Add(Origin(T("Libreria Master", "Master library"), library.Path, Directory.Exists(library.Path) ? Inside(_session.FramesIn(library.Path)) : T("non raggiungibile: il disco è collegato?", "not reachable: is the drive connected?"), null, null));
        if (_session.LeftProcessedOut)
            origins.Children.Add(new TextBlock { Classes = { "quiet", "small" }, TextWrapping = TextWrapping.Wrap, Margin = new(0, 6, 10, 0), Text = T("Le copie già lavorate da PixInsight non contano come pose.", "Copies PixInsight has already worked on do not count as frames.") });

        origins.Children.Add(add);
        flyout = Open(FoldersButton, T("Da dove arrivano i file", "Where the files come from"), origins);

        static string Inside(IReadOnlyCollection<FrameMetadata> frames) => string.Join(", ", new[] { FrameKind.Light, FrameKind.Flat, FrameKind.Dark, FrameKind.DarkFlat, FrameKind.Bias }
            .Select(kind => (Kind: kind, Count: frames.Count(frame => frame.Kind == kind && !(kind == FrameKind.Light && frame.IsMaster)))).Where(item => item.Count > 0).Select(item => $"{item.Count} {(item.Kind == FrameKind.DarkFlat ? "Dark Flat" : item.Kind)}")) is { Length: > 0 } text ? text : T("nessuna immagine utile", "no useful images");
    }

    private Grid Origin(string name, string path, string inside, string? action, Func<Task>? act)
    {
        var line = new Grid { ColumnDefinitions = new("*,Auto"), Margin = new(0, 3), Children = { new StackPanel { Spacing = 1, Children = { new TextBlock { Text = name, FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis }, new TextBlock { Text = inside, Classes = { "quiet", "small" }, TextTrimming = TextTrimming.CharacterEllipsis } } } } };
        ToolTip.SetTip(line, path);
        if (action is null || act is null) return line;
        var button = new Button { Classes = { "plain" }, Content = action, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(button, $"{action} {path}");
        button.Click += async (_, _) => { if (_copying is null) await Safely(act); };
        Grid.SetColumn(button, 1);
        line.Children.Add(button);
        return line;
    }

    // ---- Choices ----

    private void Include_Click(object? sender, RoutedEventArgs e) { if (sender is CheckBox { Tag: NightRow row } box) _session.Include(row.Lights, box.IsChecked == true); }
    private void DetailCheck_Click(object? sender, RoutedEventArgs e) { if (_open?.Night is { } row) _session.Include(row.Lights, DetailCheck.IsChecked == true); }
    private void File_Click(object? sender, RoutedEventArgs e) { if (sender is CheckBox { Tag: FileRow file } box) _session.Include([file.Frame], box.IsChecked == true); }

    private void Files_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Delete or Key.Space)) return;
        var chosen = (Files.SelectedItems?.OfType<FileRow>() ?? []).Where(file => file.CanLeave).ToList();
        if (chosen.Count == 0) return;
        _session.Include(chosen.Select(file => file.Frame), !chosen[0].Included);
        e.Handled = true;
    }

    private void Sessions_Tapped(object? sender, TappedEventArgs e)
    {
        // A tap on a box or an amber label is for them, not for the row.
        if (e.Source is Visual source && source.GetSelfAndVisualAncestors().TakeWhile(item => item is not ListBoxItem).Any(item => item is Button or CheckBox)) return;
        OpenSession();
    }
    private void Sessions_KeyDown(object? sender, KeyEventArgs e) { if (e.Key == Key.Enter) { OpenSession(); e.Handled = true; } }
    private void OpenSession()
    {
        if (Sessions.SelectedItem is NightRow row && _folders.SelectMany(folder => folder.All).FirstOrDefault(folder => folder.Key == row.Key) is { } folder) Open_(folder);
    }

    /// <summary>Opens a session by its key, or goes back to all of them.</summary>
    internal void OpenNight(string? key) => Open_(key is null ? null : _folders.SelectMany(folder => folder.All).FirstOrDefault(folder => folder.Key == key));

    private async void Gear_Click(object? sender, RoutedEventArgs e) => await Safely(async () => { if (sender is Button { Tag: InstrumentProfile profile }) await CorrectGearAsync(profile); });
    private async Task CorrectGearAsync(InstrumentProfile profile)
    {
        if (await new GearWindow(profile).ShowDialog<EquipmentOverride?>(this) is { } gear) await _session.SetGearAsync(profile, gear);
    }

    private async void Data_Click(object? sender, RoutedEventArgs e) => await Safely(async () => { if (sender is Button { Tag: NightRow row }) await CorrectAsync(row.Lights, $"{row.Night}, {row.Filter}, {row.Count}"); });
}
