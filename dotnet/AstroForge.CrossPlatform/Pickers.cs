using AstroForge.App.Services;
using AstroForge.Core.Equipment;
using AstroForge.Core.Filters;
using AstroForge.Core.Models;
using AstroForge.CrossPlatform.Project;
using AstroForge.CrossPlatform.Views;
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

/// <summary>A small window over the main one, as tall as what it holds. On a lower screen it scrolls, so that its buttons can always be reached.</summary>
internal abstract class Sheet : Window
{
    private const double TitleBar = 40;

    protected Sheet()
    {
        (Width, SizeToContent, CanResize, WindowStartupLocation, ShowInTaskbar) = (460, SizeToContent.Height, false, WindowStartupLocation.CenterOwner, false);
        if (Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime { MainWindow: { } main } && MainWindow.RoomOn(main) is { } room) MaxHeight = Math.Max(240, room.Height - TitleBar);
    }

    protected void Lay(StackPanel questions, Control buttons)
    {
        questions.Margin = new(24, 24, 24, 0);
        buttons.Margin = new(24, 18, 24, 24);
        DockPanel.SetDock(buttons, Dock.Bottom);
        Content = new DockPanel { Children = { buttons, new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = questions } } };
    }
}

/// <summary>What the headers got wrong about the camera and the telescope.</summary>
internal sealed class GearWindow : Sheet
{
    public GearWindow(InstrumentProfile gear)
    {
        Title = T("Camera e telescopio", "Camera and telescope");
        var catalog = EquipmentCatalog.Default;
        var set = gear.Override;
        var camera = Box(catalog.Cameras.Select(item => item.Name), gear.Camera.DisplayName);
        var telescope = Box(catalog.TelescopesByUse.Select(item => item.Name), gear.Telescope.Telescope?.Name ?? gear.Telescope.RawName);
        var focal = Numeric(gear.NativeFocalMm, 1, 20000, "0");
        var reducer = Numeric(gear.ReducerFactor ?? 1, 0.1, 5, "0.##");
        var pixel = Numeric(gear.PixelUm, 0.5, 50, "0.##");
        var aperture = Numeric(gear.Telescope.Telescope?.ApertureMm, 5, 3000, "0");
        var kind = new ComboBox { ItemsSource = new[] { T("Colore", "Colour"), "Mono" }, SelectedIndex = gear.Camera.IsColor == false ? 1 : gear.Camera.IsColor == true ? 0 : -1 };
        var kindBefore = kind.SelectedIndex;
        telescope.SelectionChanged += (_, _) => { if (catalog.Telescopes.FirstOrDefault(item => item.Name == telescope.SelectedItem as string) is { } known) { focal.Value = (decimal)known.FocalMm; aperture.Value = (decimal?)known.ApertureMm; } };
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
            var apertureChanged = (double?)aperture.Value != Rounded(knownScope?.ApertureMm ?? gear.Telescope.Telescope?.ApertureMm, 2);
            Close((set ?? new EquipmentOverride()) with
            {
                CameraId = cameraChanged ? knownCamera?.Id : set?.CameraId,
                CameraName = cameraChanged ? knownCamera is null ? cameraName : null : set?.CameraName,
                CameraType = kind.SelectedIndex != kindBefore ? kind.SelectedIndex == 0 ? CameraSensorType.Color : CameraSensorType.Mono : cameraChanged ? null : set?.CameraType,
                TelescopeId = scopeChanged ? knownScope is not null && (double?)focal.Value == knownScope.FocalMm ? knownScope.Id : null : set?.TelescopeId,
                TelescopeName = scopeChanged ? knownScope is not null && (double?)focal.Value == knownScope.FocalMm ? null : scopeName : set?.TelescopeName,
                FocalMm = scopeChanged ? knownScope is not null && (double?)focal.Value == knownScope.FocalMm ? null : (double?)focal.Value : set?.FocalMm,
                ApertureMm = apertureChanged ? (double?)aperture.Value : scopeChanged ? null : set?.ApertureMm,
                ReducerFactor = (double?)reducer.Value == Rounded(gear.ReducerFactor ?? 1, 2) ? set?.ReducerFactor : (double?)reducer.Value,
                PixelUm = (double?)pixel.Value == Rounded(gear.PixelUm, 2) ? set?.PixelUm : (double?)pixel.Value,
                SaidAtFocalMm = gear.HeaderFocalMm,
                SaidOfTelescope = gear.HeaderTelescope
            });
        };
        Lay(new StackPanel
        {
            Spacing = 14,
            Children =
            {
                new Grid { ColumnDefinitions = new("*,12,110"), Children = { Pickers.Field(T("Camera", "Camera"), camera), At(2, Pickers.Field(T("Sensore", "Sensor"), kind)) } },
                Pickers.Field(T("Telescopio o obiettivo", "Telescope or lens"), telescope),
                new Grid { ColumnDefinitions = new("*,12,*,12,*,12,*"), Children = { Pickers.Field(T("Focale, mm", "Focal, mm"), focal), At(6, Pickers.Field(T("Apertura, mm", "Aperture, mm"), aperture)), At(2, Pickers.Field(T("Riduttore, ×", "Reducer, ×"), reducer)), At(4, Pickers.Field("Pixel, µm", pixel)) } },
                new TextBlock { Classes = { "quiet", "small" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Text = T("Resta salvato per questa camera. I file non vengono modificati.", "Saved for this camera. The files are not changed.") }
            }
        }, new Grid { ColumnDefinitions = new("Auto,*,Auto,8,Auto"), Children = { reset, At(2, cancel), At(4, save) } });
    }

    private static double? Rounded(double? value, int digits) => value is { } number ? Math.Round(number, digits) : null;
    private static TControl At<TControl>(int column, TControl control) where TControl : Control { Grid.SetColumn(control, column); return control; }
    private static AutoCompleteBox Box(IEnumerable<string> names, string text) => new() { ItemsSource = names.Distinct().ToList(), Text = text, FilterMode = AutoCompleteFilterMode.ContainsOrdinal, MinimumPrefixLength = 2, MaxDropDownHeight = 260 };
    private static NumericUpDown Numeric(double? value, double minimum, double maximum, string format) =>
        new() { Value = value is { } number ? (decimal)Math.Round(number, 2) : null, Minimum = (decimal)minimum, Maximum = (decimal)maximum, FormatString = format, ShowButtonSpinner = false, NumberFormat = Culture.NumberFormat, MinWidth = 0 };
}

/// <summary>What the files got wrong about themselves. A field left alone changes nothing.</summary>
internal sealed class DataWindow : Sheet
{
    public DataWindow(IReadOnlyList<FrameMetadata> frames, string title)
    {
        Title = T("Correggi dati", "Correct data");
        var gain = Number(frames.Select(frame => frame.Gain.Value), 0, 100000);
        var offset = Number(frames.Select(frame => frame.Offset.Value), 0, 100000);
        var temperature = Number(frames.Select(frame => frame.EffectiveTemperatureC), -100, 60);
        var filter = Words(frames.Select(frame => frame.FilterName.Value));
        var night = Words(frames.Select(frame => frame.SessionId.Value));
        var (gainBefore, offsetBefore, temperatureBefore, filterBefore, nightBefore) = (gain.Value, offset.Value, temperature.Value, filter.Text ?? "", night.Text ?? "");
        var problem = new TextBlock { Foreground = (Avalonia.Media.IBrush)Avalonia.Application.Current!.FindResource("Problem")!, TextWrapping = Avalonia.Media.TextWrapping.Wrap, IsVisible = false };

        var save = new Button { Classes = { "main" }, Content = T("Salva", "Save"), IsDefault = true };
        var cancel = new Button { Content = T("Annulla", "Cancel"), IsCancel = true, MinHeight = 44 };
        var corrected = frames.Any(frame => frame.Gain.HasOverride || frame.Offset.HasOverride || frame.SetTemperatureC.HasOverride || frame.FilterName.HasOverride || frame.SessionId.HasOverride);
        var reset = new Button { Classes = { "plain" }, Content = T("Usa i dati dei file", "Use what the files say"), IsVisible = corrected };
        cancel.Click += (_, _) => Close(null);
        reset.Click += (_, _) => Close((Action<FrameOverrides>)(value =>
        {
            value.HasGain = value.HasOffset = value.HasTemperature = value.HasFilter = value.HasSession = false;
            value.Gain = value.Offset = value.Temperature = null;
            value.Filter = value.Session = null;
        }));
        save.Click += (_, _) =>
        {
            var (newFilter, newNight) = ((filter.Text ?? "").Trim(), (night.Text ?? "").Trim());
            if (newNight != nightBefore && !DateOnly.TryParseExact(newNight, "yyyy-MM-dd", out _))
            {
                problem.Text = T("Scrivi la notte come anno-mese-giorno, per esempio 2026-12-15.", "Write the night as year-month-day, for example 2026-12-15.");
                problem.IsVisible = true;
                return;
            }
            var (newGain, newOffset, newTemperature) = ((double?)gain.Value, (double?)offset.Value, (double?)temperature.Value);
            var (setGain, setOffset, setTemperature) = (gain.Value != gainBefore, offset.Value != offsetBefore, temperature.Value != temperatureBefore);
            Close((Action<FrameOverrides>)(value =>
            {
                if (setGain) (value.HasGain, value.Gain) = (newGain is not null, newGain);
                if (setOffset) (value.HasOffset, value.Offset) = (newOffset is not null, newOffset);
                if (setTemperature) (value.HasTemperature, value.Temperature) = (newTemperature is not null, newTemperature);
                if (newFilter != filterBefore) (value.HasFilter, value.Filter) = (newFilter.Length > 0, newFilter.Length > 0 ? newFilter : null);
                if (newNight != nightBefore) (value.HasSession, value.Session) = (true, newNight);
            }));
        };
        Lay(new StackPanel
        {
            Spacing = 14,
            Children =
            {
                new TextBlock { Text = title, FontWeight = Avalonia.Media.FontWeight.SemiBold, FontSize = 16, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new Grid { ColumnDefinitions = new("*,12,*,12,*"), Children = { Pickers.Field("Gain", gain), At(2, Pickers.Field("Offset", offset)), At(4, Pickers.Field(T("Temperatura, °C", "Temperature, °C"), temperature)) } },
                new Grid { ColumnDefinitions = new("*,12,*"), Children = { Pickers.Field(T("Filtro", "Filter"), filter), At(2, Pickers.Field(T("Notte", "Night"), night)) } },
                new TextBlock { Classes = { "quiet", "small" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Text = T($"Vale per {UiFormat.Count(frames.Count, "file", "file")}. I file non vengono modificati.", $"Applies to {UiFormat.Count(frames.Count, "file", "files")}. The files are not changed.") },
                problem
            }
        }, new Grid { ColumnDefinitions = new("Auto,*,Auto,8,Auto"), Children = { reset, At(2, cancel), At(4, save) } });
    }

    private static TControl At<TControl>(int column, TControl control) where TControl : Control { Grid.SetColumn(control, column); return control; }
    private static string Mixed => T("diversi", "mixed");
    private static NumericUpDown Number(IEnumerable<double?> values, int minimum, int maximum)
    {
        var distinct = values.Select(value => value is { } number ? Math.Round(number, 2) : (double?)null).Distinct().ToList();
        return new() { Value = distinct.Count == 1 ? (decimal?)distinct[0] : null, PlaceholderText = distinct.Count > 1 ? Mixed : "", Minimum = minimum, Maximum = maximum, FormatString = "0.##", ShowButtonSpinner = false, NumberFormat = Culture.NumberFormat, MinWidth = 0 };
    }
    private static TextBox Words(IEnumerable<string?> values)
    {
        var distinct = values.Distinct().ToList();
        return new() { Text = distinct.Count == 1 ? distinct[0] ?? "" : "", PlaceholderText = distinct.Count > 1 ? Mixed : "" };
    }
}

internal sealed class SettingsWindow : Sheet
{
    public SettingsWindow(ProjectSession session, Updater updates)
    {
        var state = session.State;
        Title = T("Impostazioni", "Settings");
        var language = new ComboBox { ItemsSource = new[] { "Italiano", "English" }, SelectedIndex = English ? 1 : 0 };
        var hour = Value(state.SessionBoundaryHour, 0, 23, "0");
        var gain = Value(state.ProjectDefaultGain, -1000, 100000, "0.##");
        var offset = Value(state.ProjectDefaultOffset, -1000, 100000, "0.##");
        var temperature = Value(state.ProjectDefaultTemperatureC, -100, 60, "0.##");
        var margin = Value(state.ExportMarginPercent, 0, 100, "0");
        var reserve = Value(state.ExportMinimumReserveGiB, 0, 1000, "0.#");
        var again = new Button { Classes = { "plain" }, Content = T("Rileggi i file da capo", "Read the files again"), IsEnabled = !session.IsEmpty };
        again.Click += (_, _) => { Close(); _ = session.ReadFromScratchAsync(); };
        var automatic = new CheckBox { IsChecked = state.CheckForUpdates, Content = T("Cerca aggiornamenti all’avvio", "Look for updates at start") };
        var fetching = new CheckBox { IsChecked = state.DownloadUpdates, Content = T("Scaricali in automatico", "Download them automatically") };
        var beta = new CheckBox { IsChecked = state.UpdateChannel == "Beta", Content = T("Anche le versioni di prova (beta)", "Test versions too (beta)") };
        var moving = new CheckBox { IsChecked = !Motion.Reduced, IsEnabled = !Motion.OffInSystem, Content = Motion.OffInSystem ? T("Animazioni (spente in Windows)", "Animations (off in Windows)") : T("Animazioni", "Animations") };
        var status = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap, FontWeight = Avalonia.Media.FontWeight.Medium };
        var update = new Button();
        var notes = new Button { Classes = { "plain" }, Content = T("Novità", "What is new") };
        notes.Click += (_, _) => { if (updates.NotesUrl is { } url) MainWindow.OpenPath(url); };
        var looked = false;
        void ShowUpdate()
        {
            var version = $"AstroProject Forge {ReleaseIdentity.Version}";
            status.Text = updates.Problem.Length > 0 ? updates.Problem : updates.IsReady ? T($"La {updates.Available} è scaricata e verificata.", $"{updates.Available} is downloaded and verified.")
                : updates.Available is { } found ? T($"{version}. È uscita la {found}.", $"{version}. {found} is out.") : looked ? T($"{version}, la più recente.", $"{version}, the latest.") : version;
            (update.Content, update.IsEnabled, notes.IsVisible) = (UpdateText(updates), !updates.IsFetching, updates.NotesUrl is not null);
        }
        update.Click += async (_, _) =>
        {
            if (updates.IsReady) { if (await updates.InstallAsync() is { Length: > 0 } said) status.Text = said; return; }
            if (updates.Available is not null) { await updates.FetchAsync(); return; }
            // What is ticked here counts already, before the window closes.
            (state.DownloadUpdates, state.UpdateChannel) = (fetching.IsChecked == true, beta.IsChecked == true ? "Beta" : "Stable");
            update.IsEnabled = false;
            looked = await updates.LookAsync();
            ShowUpdate();
        };
        ShowUpdate();
        updates.Changed += ShowUpdate;
        Closed += (_, _) => updates.Changed -= ShowUpdate;
        var report = new Button { Classes = { "plain" }, Content = T("Segnala un problema", "Report a problem") };
        report.Click += (_, _) => MainWindow.OpenPath("https://github.com/astropuzzo/astroproject-forge/issues/new/choose");
        var logs = new Button { Classes = { "plain" }, Content = T("Apri il registro", "Open the log") };
        logs.Click += (_, _) => { var folder = AstroForge.Core.IO.AppDataPaths.Combine("Logs"); Directory.CreateDirectory(folder); MainWindow.OpenPath(folder); };
        var done = new Button { Classes = { "main" }, Content = T("Fatto", "Done"), HorizontalAlignment = HorizontalAlignment.Right, IsDefault = true, IsCancel = true };
        done.Click += (_, _) => Close();
        Closing += (_, _) =>
        {
            state.UiLanguage = language.SelectedIndex == 0 ? "Italiano" : "English";
            state.CheckForUpdates = automatic.IsChecked == true;
            (state.DownloadUpdates, var channel) = (fetching.IsChecked == true, beta.IsChecked == true ? "Beta" : "Stable");
            if (channel != state.UpdateChannel) { state.UpdateChannel = channel; if (state.CheckForUpdates) _ = updates.LookAsync(); }
            if (moving.IsEnabled) Motion.Off = state.ReducedMotion = moving.IsChecked == false;
            var before = (state.SessionBoundaryHour, state.ProjectDefaultGain, state.ProjectDefaultOffset, state.ProjectDefaultTemperatureC);
            state.ProjectDefaultTemperatureC = (double?)temperature.Value;
            state.ExportMarginPercent = (double)(margin.Value ?? 10);
            state.ExportMinimumReserveGiB = (double)(reserve.Value ?? 1);
            state.SessionBoundaryHour = (int)(hour.Value ?? 12);
            state.ProjectDefaultGain = (double?)gain.Value;
            state.ProjectDefaultOffset = (double?)offset.Value;
            session.Save();
            if (before != (state.SessionBoundaryHour, state.ProjectDefaultGain, state.ProjectDefaultOffset, state.ProjectDefaultTemperatureC)) _ = session.ReadAsync();
        };
        var pair = Columns(Pickers.Field("Gain", gain), Pickers.Field("Offset", offset), Pickers.Field(T("Temperatura, °C", "Temperature, °C"), temperature));
        Lay(new StackPanel
        {
            Spacing = 18,
            Children =
            {
                Columns(Pickers.Field(T("Lingua", "Language"), language), Pickers.Field(T("La notte cambia alle ore", "A new night starts at"), hour)),
                moving,
                new StackPanel { Spacing = 6, Children = { new TextBlock { Classes = { "quiet", "small" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Text = T("Se un file non lo dice (capita ai Master), usa questi:", "When a file does not say (masters often do not), use these:") }, pair } },
                new StackPanel { Spacing = 6, Children = { new TextBlock { Classes = { "quiet", "small" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Text = T("Spazio da lasciare libero sul disco: vale il maggiore dei due.", "Space to leave free on the drive: the larger of the two counts.") }, Columns(Pickers.Field(T("Margine, % della copia", "Margin, % of the copy"), margin), Pickers.Field(T("Minimo, GB", "At least, GB"), reserve)) } },
                new StackPanel { Spacing = 6, Children = { new TextBlock { Classes = { "quiet", "small" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Text = T("Aggiornamenti: l’installazione parte solo quando la chiedi tu.", "Updates: nothing is installed until you ask.") }, status, automatic, fetching, beta, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { update, notes } } } },
                new StackPanel { Orientation = Orientation.Horizontal, Children = { again, report, logs } }
            }
        }, done);
    }

    /// <summary>What the update button does now.</summary>
    internal static string UpdateText(Updater updates) => updates.Available is not { } version ? T("Cerca ora", "Look now")
        : updates.IsReady ? T($"Installa la {version}", $"Install {version}") : updates.IsFetching ? T($"Scarico la {version}, {updates.Progress:0}%", $"Downloading {version}, {updates.Progress:0}%") : T($"Scarica la {version}", $"Download {version}");

    private static Grid Columns(params Control[] controls)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        foreach (var control in controls)
        {
            Grid.SetColumn(control, grid.ColumnDefinitions.Count);
            control.VerticalAlignment = VerticalAlignment.Bottom;
            grid.ColumnDefinitions.Add(new(GridLength.Star));
            grid.Children.Add(control);
        }
        return grid;
    }

    private static NumericUpDown Value(double? value, int minimum, int maximum, string format) =>
        new() { Value = (decimal?)value, Minimum = minimum, Maximum = maximum, FormatString = format, ShowButtonSpinner = false, NumberFormat = Culture.NumberFormat, MinWidth = 0 };
}
