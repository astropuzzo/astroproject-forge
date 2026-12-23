using AstroForge.App.Services;
using AstroForge.Core.Equipment;
using AstroForge.Core.Filters;
using AstroForge.CrossPlatform.Project;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using static AstroForge.CrossPlatform.Text;

namespace AstroForge.CrossPlatform;

internal static class Pickers
{
    /// <summary>The filter catalogue behind a search box. The colour of the glass and the shop it came from are not asked.</summary>
    public static StackPanel Filters(NightRow row, Func<string?, Task> choose, ProjectSession session)
    {
        var search = new TextBox { PlaceholderText = T("Cerca marca o nome", "Search brand or name") };
        AutomationProperties.SetName(search, search.PlaceholderText);
        var results = new ListBox { MaxHeight = 250, MinHeight = 60, Background = null };
        var none = new TextBlock { Classes = { "quiet" }, Text = T("Nessun filtro con questo nome.", "No filter with this name."), IsVisible = false };
        void Search()
        {
            var words = (search.Text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var found = FilterCatalog.Default.Filters.Where(filter => words.All(word => $"{filter.DisplayName} {filter.Series} {string.Join(' ', filter.Aliases)}".Contains(word, StringComparison.CurrentCultureIgnoreCase)))
                .OrderBy(filter => filter.DisplayName, StringComparer.CurrentCultureIgnoreCase).Take(60).ToList();
            results.ItemsSource = found.Select(filter => new ListBoxItem { Content = filter.DisplayName, Tag = filter.Id, Padding = new(8, 6) }).ToList();
            none.IsVisible = found.Count == 0;
        }
        search.TextChanged += (_, _) => Search();
        results.Tapped += async (_, _) => { if (results.SelectedItem is ListBoxItem { Tag: string id }) await choose(id); };
        results.KeyDown += async (_, e) => { if (e.Key == Avalonia.Input.Key.Enter && results.SelectedItem is ListBoxItem { Tag: string id }) { e.Handled = true; await choose(id); } };
        Search();
        var panel = new StackPanel { Spacing = 8, Children = { search, none, results } };
        if (session.FilterOf(row.Lights[0]).Source == FilterMatchSource.UserProfile)
        {
            var back = new Button { Classes = { "plain" }, Content = T("Torna al riconoscimento automatico", "Back to automatic recognition") };
            back.Click += async (_, _) => await choose(null);
            panel.Children.Add(back);
        }
        panel.Children.Add(new TextBlock { Classes = { "quiet", "small" }, Text = T("Vale per questa camera in ogni progetto.", "Applies to this camera in every project.") });
        return panel;
    }

    public static StackPanel Field(string label, Control control)
    {
        AutomationProperties.SetName(control, label);
        control.HorizontalAlignment = HorizontalAlignment.Stretch;
        return new StackPanel { Spacing = 4, Children = { new TextBlock { Text = label }, control } };
    }
}

/// <summary>What the headers got wrong about the camera and the telescope.</summary>
internal sealed class GearWindow : Window
{
    public GearWindow(InstrumentProfile gear)
    {
        Title = T("Camera e telescopio", "Camera and telescope");
        Width = 460; SizeToContent = SizeToContent.Height; CanResize = false; WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        var catalog = EquipmentCatalog.Default;
        var set = gear.Override;
        var camera = Box(catalog.Cameras.Select(item => item.Name), gear.Camera.DisplayName);
        var telescope = Box(catalog.TelescopesByUse.Select(item => item.Name), gear.Telescope.Telescope?.Name ?? gear.Telescope.RawName);
        var focal = Numeric(gear.NativeFocalMm, 1, 20000, "0");
        var reducer = Numeric(gear.ReducerFactor ?? 1, 0.1, 5, "0.##");
        var pixel = Numeric(gear.PixelUm, 0.5, 50, "0.##");
        telescope.SelectionChanged += (_, _) => { if (catalog.Telescopes.FirstOrDefault(item => item.Name == telescope.SelectedItem as string) is { } known) focal.Value = (decimal)known.FocalMm; };
        camera.SelectionChanged += (_, _) => { if (catalog.Cameras.FirstOrDefault(item => item.Name == camera.SelectedItem as string)?.PixelUm is { } size) pixel.Value = (decimal)size; };

        var save = new Button { Classes = { "main" }, Content = T("Salva", "Save"), IsDefault = true };
        var cancel = new Button { Content = T("Annulla", "Cancel"), IsCancel = true, MinHeight = 44 };
        var reset = new Button { Classes = { "plain" }, Content = T("Usa i dati dei file", "Use what the files say"), IsVisible = set is not null };
        cancel.Click += (_, _) => Close(null);
        reset.Click += (_, _) => Close(new EquipmentOverride());
        save.Click += (_, _) =>
        {
            var cameraName = (camera.Text ?? "").Trim();
            var knownCamera = catalog.Cameras.FirstOrDefault(item => string.Equals(item.Name, cameraName, StringComparison.OrdinalIgnoreCase));
            // Only what differs from what was shown is stored: opening and saving must not freeze the detected values.
            var cameraChanged = cameraName.Length > 0 && cameraName != gear.Camera.DisplayName;
            var scopeName = (telescope.Text ?? "").Trim();
            var knownScope = catalog.Telescopes.FirstOrDefault(item => string.Equals(item.Name, scopeName, StringComparison.OrdinalIgnoreCase));
            var scopeChanged = scopeName != (gear.Telescope.Telescope?.Name ?? gear.Telescope.RawName) || (double?)focal.Value != Rounded(gear.NativeFocalMm, 0);
            Close((set ?? new EquipmentOverride()) with
            {
                CameraId = cameraChanged ? knownCamera?.Id : set?.CameraId,
                CameraName = cameraChanged ? knownCamera is null ? cameraName : null : set?.CameraName,
                CameraType = cameraChanged ? null : set?.CameraType,
                TelescopeId = scopeChanged ? knownScope is not null && (double?)focal.Value == knownScope.FocalMm ? knownScope.Id : null : set?.TelescopeId,
                TelescopeName = scopeChanged ? knownScope is not null && (double?)focal.Value == knownScope.FocalMm ? null : scopeName : set?.TelescopeName,
                FocalMm = scopeChanged ? knownScope is not null && (double?)focal.Value == knownScope.FocalMm ? null : (double?)focal.Value : set?.FocalMm,
                ApertureMm = scopeChanged ? null : set?.ApertureMm,
                ReducerFactor = (double?)reducer.Value == Rounded(gear.ReducerFactor ?? 1, 2) ? set?.ReducerFactor : (double?)reducer.Value,
                PixelUm = (double?)pixel.Value == Rounded(gear.PixelUm, 2) ? set?.PixelUm : (double?)pixel.Value
            });
        };
        Content = new StackPanel
        {
            Margin = new(24), Spacing = 14,
            Children =
            {
                Pickers.Field(T("Camera", "Camera"), camera),
                Pickers.Field(T("Telescopio o obiettivo", "Telescope or lens"), telescope),
                new Grid { ColumnDefinitions = new("*,12,*,12,*"), Children = { Pickers.Field(T("Focale, mm", "Focal length, mm"), focal), At(2, Pickers.Field(T("Riduttore, ×", "Reducer, ×"), reducer)), At(4, Pickers.Field("Pixel, µm", pixel)) } },
                new TextBlock { Classes = { "quiet", "small" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Text = T("Resta salvato per questa camera. I file non vengono modificati.", "Saved for this camera. The files are not changed.") },
                new Grid { ColumnDefinitions = new("Auto,*,Auto,8,Auto"), Children = { reset, At(2, cancel), At(4, save) } }
            }
        };
    }

    private static double? Rounded(double? value, int digits) => value is { } number ? Math.Round(number, digits) : null;
    private static TControl At<TControl>(int column, TControl control) where TControl : Control { Grid.SetColumn(control, column); return control; }
    private static AutoCompleteBox Box(IEnumerable<string> names, string text) => new() { ItemsSource = names.Distinct().ToList(), Text = text, FilterMode = AutoCompleteFilterMode.ContainsOrdinal, MinimumPrefixLength = 2, MaxDropDownHeight = 260 };
    private static NumericUpDown Numeric(double? value, double minimum, double maximum, string format) =>
        new() { Value = value is { } number ? (decimal)Math.Round(number, 2) : null, Minimum = (decimal)minimum, Maximum = (decimal)maximum, FormatString = format, ShowButtonSpinner = false, NumberFormat = Culture.NumberFormat, MinWidth = 0 };
}

internal sealed class SettingsWindow : Window
{
    public SettingsWindow(ProjectSession session, Updater updates)
    {
        var state = session.State;
        Title = T("Impostazioni", "Settings");
        Width = 460; SizeToContent = SizeToContent.Height; CanResize = false; WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        var language = new ComboBox { ItemsSource = new[] { "Italiano", "English" }, SelectedIndex = English ? 1 : 0 };
        var hour = Value(state.SessionBoundaryHour, 0, 23, "0");
        var gain = Value(state.ProjectDefaultGain, -1000, 100000, "0.##");
        var offset = Value(state.ProjectDefaultOffset, -1000, 100000, "0.##");
        var automatic = new CheckBox { IsChecked = state.CheckForUpdates, Content = T("Cerca aggiornamenti all’avvio", "Look for updates at start") };
        var status = new TextBlock { Classes = { "quiet" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Text = $"AstroProject Forge {ReleaseIdentity.Version}" };
        var update = new Button { Content = updates.Available is { } version ? T($"Installa {version}", $"Install {version}") : T("Cerca ora", "Look now") };
        update.Click += async (_, _) =>
        {
            update.IsEnabled = false;
            status.Text = await updates.RunAsync(new Progress<double>(value => status.Text = $"Download {value:0}%"));
            update.Content = updates.Available is { } found ? T($"Installa {found}", $"Install {found}") : T("Cerca ora", "Look now");
            update.IsEnabled = true;
        };
        var report = new Button { Classes = { "plain" }, Content = T("Segnala un problema", "Report a problem") };
        report.Click += (_, _) => MainWindow.OpenPath("https://github.com/astropuzzo/astroproject-forge/issues/new/choose");
        var logs = new Button { Classes = { "plain" }, Content = T("Apri la cartella del registro", "Open the log folder") };
        logs.Click += (_, _) => { var folder = AstroForge.Core.IO.AppDataPaths.Combine("Logs"); Directory.CreateDirectory(folder); MainWindow.OpenPath(folder); };
        var done = new Button { Classes = { "main" }, Content = T("Fatto", "Done"), HorizontalAlignment = HorizontalAlignment.Right, IsDefault = true, IsCancel = true };
        done.Click += (_, _) => Close();
        Closing += (_, _) =>
        {
            state.UiLanguage = language.SelectedIndex == 0 ? "Italiano" : "English";
            state.CheckForUpdates = automatic.IsChecked == true;
            var before = (state.SessionBoundaryHour, state.ProjectDefaultGain, state.ProjectDefaultOffset);
            state.SessionBoundaryHour = (int)(hour.Value ?? 12);
            state.ProjectDefaultGain = (double?)gain.Value;
            state.ProjectDefaultOffset = (double?)offset.Value;
            session.Save();
            if (before != (state.SessionBoundaryHour, state.ProjectDefaultGain, state.ProjectDefaultOffset)) _ = session.ReadAsync();
        };
        var pair = new Grid { ColumnDefinitions = new("*,12,*"), Children = { Pickers.Field("Gain", gain), Pickers.Field("Offset", offset) } };
        Grid.SetColumn(pair.Children[1], 2);
        Content = new StackPanel
        {
            Margin = new(24), Spacing = 18,
            Children =
            {
                Pickers.Field(T("Lingua", "Language"), language),
                Pickers.Field(T("La notte cambia alle ore", "A new night starts at"), hour),
                new StackPanel { Spacing = 6, Children = { new TextBlock { Classes = { "quiet", "small" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Text = T("Se un file non dice gain o offset (capita ai Master), usa questi:", "When a file does not say its gain or offset (masters often do not), use these:") }, pair } },
                new StackPanel { Spacing = 6, Children = { status, automatic, update } },
                new StackPanel { Orientation = Orientation.Horizontal, Children = { report, logs } },
                done
            }
        };
    }

    private static NumericUpDown Value(double? value, int minimum, int maximum, string format) =>
        new() { Value = (decimal?)value, Minimum = minimum, Maximum = maximum, FormatString = format, ShowButtonSpinner = false, NumberFormat = Culture.NumberFormat };
}
