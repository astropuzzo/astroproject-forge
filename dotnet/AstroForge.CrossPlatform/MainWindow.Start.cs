using AstroForge.App.Services;
using AstroForge.Core.Export;
using AstroForge.Core.IO;
using AstroForge.CrossPlatform.Project;
using AstroForge.CrossPlatform.Views;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using static AstroForge.CrossPlatform.Text;

namespace AstroForge.CrossPlatform;

/// <summary>A project already made, as the start page lists it.</summary>
/// <param name="Evening">The evening of the last night: frames after midnight belong to the day before.</param>
public sealed record StartProject(int Rank, ProjectCard Card, IReadOnlyList<IBrush>? Colours, DateTime? Evening)
{
    public string Name => Card.Name;
    public string Facts => Card.Lights == 0 ? Card.Root : string.Join(", ", Card.Filters.Select(filter => $"{filter.Filter} {UiFormat.Duration(filter.Seconds)}"));
    public string Total => Card.Seconds > 0 ? UiFormat.Duration(Card.Seconds) : "";
    public string When => Card.Lights == 0 ? "" : UiFormat.Count(Card.Nights, T("notte", "night"), T("notti", "nights")) + (Evening is { } last ? T($", l’ultima il {UiFormat.Day(last)}", $", the last on {UiFormat.Day(last)}") : "");
}

/// <summary>The start page: a place for the night's folder, and the projects found where projects are kept.</summary>
public sealed partial class MainWindow
{
    private string? _shownProjects;
    private IReadOnlyList<SkyProject> _skyProjects = [];

    private void PrepareStart()
    {
        StartPage.LayoutUpdated += (_, _) => PlaceSky();
        Sky.Pointed += rank => { if (StartList.ItemCount > 0) StartList.SelectedIndex = rank; Sky.Lit = rank; };
        Sky.Picked += async rank => { if (StartList.Items[rank] is StartProject project) await Safely(() => OpenProjectAsync(project)); };
    }

    private void PlaceSky()
    {
        if (!StartPage.IsEffectivelyVisible || Sky.Bounds.Width < 1 || DropZone.TranslatePoint(new(DropZone.Bounds.Width / 2, DropZone.Bounds.Height / 2), Sky) is not { } pole || StartPane.TranslatePoint(default, Sky) is not { } corner) return;
        StartPane.Width = Math.Clamp(Sky.Bounds.Width * 0.36, 400, 620);
        StartPane.MaxHeight = Math.Max(200, StartPage.Bounds.Height - 8);
        Sky.Show(_skyProjects, pole, new(corner, StartPane.Bounds.Size), SkyHint.IsEffectivelyVisible && SkyHint.TranslatePoint(default, Sky) is { } hint ? new(hint, SkyHint.Bounds.Size) : default);
    }

    /// <summary>A folder is over the page: the sky turns, and the words say what letting go will do.</summary>
    internal void ReadyForDrop(bool over, bool library = false)
    {
        Sky.Turning = over;
        // Turning, the trails would go through these words.
        SkyHint.Opacity = over ? 0 : 1;
        DropTitle.Text = !over ? T("Trascina qui\nla cartella delle riprese", "Drop your\ncapture folder here") : library ? T("Usa come libreria Master", "Use as master library") : T("Lasciala andare", "Let it go");
    }

    private async void ShowStart()
    {
        StartNotice.IsVisible = _session.Notice.Length > 0;
        StartNotice.Text = _session.Notice;
        StartNotice.Foreground = Brush(_session.NoticeIsProblem ? "Problem" : "Ink");
        var key = $"{_session.State.BaseFolder}|{string.Join('|', _session.State.RecentProjects)}";
        if (key == _shownProjects) return;
        _shownProjects = key;
        var cards = await _session.ProjectsAsync();
        if (_shownProjects != key) return;
        StartList.ItemsSource = cards.Select((card, rank) => new StartProject(rank, card, card.Filters.Count == 0 ? null
            : card.Filters.SelectMany(filter => ColoursOf(NightRow.SwatchOf(_session.FilterNamed(filter.Filter)))).Distinct().Take(4).Select(colour => (IBrush)new Avalonia.Media.Immutable.ImmutableSolidColorBrush(colour)).ToList(),
            card.LastCapture?.DateTime.AddHours(-_session.State.SessionBoundaryHour))).ToList();
        StartList.IsVisible = SkyHint.IsVisible = cards.Count > 0;
        StartEmpty.IsVisible = cards.Count == 0;
        _skyProjects = cards.Select(card => new SkyProject(card.Filters.Select(filter => (ColoursOf(NightRow.SwatchOf(_session.FilterNamed(filter.Filter))), filter.Seconds)).ToList())).ToList();
        PlaceSky();
    }

    private async void Start_Open(object? sender, RoutedEventArgs e) { if (StartList.SelectedItem is StartProject project) await Safely(() => OpenProjectAsync(project)); }
    private Task OpenProjectAsync(StartProject project)
    {
        return _session.OpenAsync(project.Card.Root);
    }
    private void Start_Selected(object? sender, SelectionChangedEventArgs e) => Sky.Lit = StartList.SelectedIndex;
    private void Start_Entered(object? sender, PointerEventArgs e) { if (sender is Control { DataContext: StartProject project }) Sky.Lit = project.Rank; }
    private void Start_Exited(object? sender, PointerEventArgs e) => Sky.Lit = -1;
    private void Start_KeyDown(object? sender, KeyEventArgs e) { if (e.Key == Key.Enter) { Start_Open(null, new()); e.Handled = true; } }
}
