using AstroForge.App.Services;
using AstroForge.Core.Demo;
using AstroForge.Core.Export;
using AstroForge.Core.IO;
using AstroForge.Core.Models;
using AstroForge.CrossPlatform.Project;
using AstroForge.CrossPlatform.Views;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AstroForge.CrossPlatform;

/// <summary>
/// Goes through the app the way a person does, on synthetic images. <c>--smoke-test</c> only checks (CI runs it on every system);
/// <c>--capture folder [--language it] [--size 1120x720] [--open path [--target name] [--then path]]</c> also saves a picture of each moment.
/// </summary>
internal static class SelfCheck
{
    public const string SmokeArgument = "--smoke-test", CaptureArgument = "--capture";

    public static async Task<int> RunAsync(MainWindow window, string[] args)
    {
        string? After(string name) => Array.IndexOf(args, name) is >= 0 and var at && at + 1 < args.Length ? args[at + 1] : null;
        var folder = After(CaptureArgument);
        var root = Directory.CreateTempSubdirectory("AstroProjectForge-demo-").FullName;
        try
        {
            if (After("--language") is { } language && language.StartsWith("it", StringComparison.OrdinalIgnoreCase) == Text.English)
            {
                window.Session.State.UiLanguage = Text.English ? "Italiano" : "English";
                var next = new MainWindow(window.Session);
                next.Show();
                window = next;
            }
            // The page takes the size asked for even where the screen is smaller, as on a server or with the screen off.
            var page = (Panel)window.Content!;
            if (After("--size")?.Split('x') is [var width, var height]) (window.Width, window.Height, page.Width, page.Height) = (double.Parse(width), double.Parse(height), double.Parse(width), double.Parse(height));
            // Lists make only the rows that are on the screen: a page larger than that is shown smaller, never cut.
            if (MainWindow.RoomOn(window) is { } room && (page.Width > room.Width || page.Height > room.Height)) { window.Content = null; window.Content = new Viewbox { Child = page }; }
            var session = window.Session;

            async Task Settle() { for (var pass = 0; pass < 6; pass++) { await Task.Delay(30); Dispatcher.UIThread.RunJobs(); } }
            async Task Shot(string name, Control? of = null)
            {
                await Settle();
                if (folder is null) return;
                Directory.CreateDirectory(folder);
                var target = of ?? page;
                using var bitmap = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(target.Bounds.Width), (int)Math.Ceiling(target.Bounds.Height)));
                bitmap.Render(target);
#pragma warning disable CS0618 // PNG at the default level is all a picture for review needs.
                bitmap.Save(Path.Combine(folder, name + ".png"));
#pragma warning restore CS0618
            }
            // From the lowest window to a large one: everything on the page, whole, and nothing over anything else.
            void CheckSizes(string when)
            {
                var (width, height) = (page.Width, page.Height);
                foreach (var size in from wide in new[] { 880d, 1000, 1280, 1700 } from tall in new[] { 420d, 456, 599, 600, 672, 950 } select new Size(wide, tall))
                {
                    (page.Width, page.Height) = (size.Width, size.Height);
                    for (var pass = 0; pass < 3; pass++) { Dispatcher.UIThread.RunJobs(); page.UpdateLayout(); }
                    var parts = new[] { "NewButton", "ViewButton", "FoldersButton", "LibraryButton", "ProjectTitle", "Summary", "TargetList", "TargetsButton", "MapArea", "FolderPane", "Overview", "Detail", "Question", "FooterText", "FooterButton", "NameHint", "ApartButton", "PlaceHint", "NameBox", "PlaceBox", "PlaceButton", "ResultsCheck", "ResultsBox", "MainButton" }
                        .Select(name => window.FindControl<Control>(name)!).Where(part => part.IsEffectivelyVisible && part.Bounds.Width > 0).Select(part => (part.Name, Place: new Rect(part.TranslatePoint(default, page)!.Value, part.Bounds.Size))).ToList();
                    foreach (var part in parts) Check(new Rect(size).Inflate(0.5).Contains(part.Place), $"{when}, {size}: {part.Name} esce dalla finestra, {part.Place}");
                    foreach (var (one, other) in from one in parts from other in parts where string.CompareOrdinal(one.Name, other.Name) < 0 && (one.Name, other.Name) is not ("Detail", "MapArea") select (one, other))
                        Check(one.Place.Deflate(0.5).Intersect(other.Place.Deflate(0.5)) is { Width: <= 0 } or { Height: <= 0 }, $"{when}, {size}: {one.Name} e {other.Name} si sovrappongono, {one.Place} {other.Place}");
                    Check(!window.FindControl<Control>("MapArea")!.IsEffectivelyVisible || parts.Single(part => part.Name == "MapArea").Place.Height > 150, $"{when}, {size}: alla mappa resta troppo poco");
                }
                (page.Width, page.Height) = (width, height);
                for (var pass = 0; pass < 3; pass++) { Dispatcher.UIThread.RunJobs(); page.UpdateLayout(); }
            }
            async Task Menu(string name, Action open)
            {
                await Settle();
                open();
                await Shot(name + "-behind");
                var presenter = Popup();
                Check(presenter is not null, $"{name}: il menu non si apre");
                if (folder is not null) { File.Delete(Path.Combine(folder, name + "-behind.png")); await Shot(name, presenter); }
                Close();
            }
            async Task Dialog(string name, Window dialog)
            {
                // The dialog as it would be on a screen as low as the page asked for.
                dialog.MaxHeight = Math.Min(dialog.MaxHeight, page.Bounds.Height - 40);
                var closed = dialog.ShowDialog(window);
                await Shot(name, dialog);
                dialog.Close();
                await closed;
            }

            if (After("--film") is { } film && After("--open") is { } reel) { await Film.ShootAsync(window, reel, film, After("--frame"), After("--part")); return 0; }
            if (After("--pace") is { } track) { await PaceAsync(window, track); return 0; }
            Motion.Off = true;
            await Settle();
            await Shot("1-start");
            if (After("--open") is { } real)
            {
                await session.AddAsync(real.Split('|'));
                await Settle();
                if (After("--target") is { } which && session.TargetChoices.FirstOrDefault(choice => choice.Name == which) is { } asked) { await session.ChooseTargetAsync(asked.Key); await Settle(); }
                await Task.Delay(int.Parse(After("--wait") ?? "0"));
                await Shot("real");
                var shownMap = window.FindControl<ProjectMap>("Map")!;
                shownMap.Deaf = true;
                shownMap.Point(shownMap.Find(shown => shown.Sessions.MaxBy(item => item.Files.Count)));
                await Settle();
                await Shot("pointed");
                foreach (var (name, pick) in new (string, Func<MapData, object?>)[] { ("dark", shown => shown.Tracks.LastOrDefault(track => track.Kind == MapTrackKind.Dark)), ("flat", shown => shown.Tracks.FirstOrDefault(track => track.Kind == MapTrackKind.Flat)), ("filter", shown => shown.Lanes[0]), ("gear", shown => shown.Rig) })
                {
                    if (shownMap.Data is not { } shownNow || pick(shownNow) is null) continue;
                    shownMap.Point(shownMap.Find(pick));
                    await Settle();
                    await Shot("pointed-" + name);
                }
                shownMap.Point(null);
                if (After("--then") is { } later)
                {
                    // For the pictures of a project that grows: it is really made, where the settings say, and then the other folder is added.
                    await window.RunMainAsync();
                    await Shot("made");
                    session.Clear();
                    await session.AddAsync(later.Split('|'));
                    await Shot("joined");
                    Console.WriteLine($"{session.Name}: {session.Lights.Count} Light, {session.NewLights} nuovi, notice '{session.Notice}'");
                    return 0;
                }
                if (shownMap.Data?.Tracks.FirstOrDefault(track => track.Missing) is not null) await Menu("real-missing", () => Press(window.FindControl<Button>("FooterButton")!));
                if (window.FindControl<Button>("TargetsButton")!.IsEffectivelyVisible) await Menu("real-targets", () => Press(window.FindControl<Button>("TargetsButton")!));
                await Menu("real-folders", () => Press(window.FindControl<Button>("FoldersButton")!));
                if (session.State.MasterLibraries.Count > 0) await Menu("real-library", () => Press(window.FindControl<Button>("LibraryButton")!));
                if (NightRow.Build(session).FirstOrDefault() is { } night) { window.OpenNight(night.Key); await Shot("real-night"); window.OpenNight(null); }
                window.ShowAsList(true);
                await Shot("real-list");
                if (NightRow.Build(session).FirstOrDefault() is { } listed) { window.OpenNight(listed.Key); await Shot("real-list-night"); window.OpenNight(null); }
                window.ShowAsList(false);
                if (session.Lights.Count > 0) await Dialog("real-data", new DataWindow(session.Lights.Select(item => item.Light).ToList(), session.Name));
                if (session.Gear.Count > 0) await Dialog("real-gear", new GearWindow(session.Gear[0]));
                await Dialog("real-settings", new SettingsWindow(session, window.Updates));
                Console.WriteLine($"{session.Lights.Count} Light, {session.Open} aperti, destinazione {session.TargetFolder}, notice '{session.Notice}'");
                if (session.TargetChoices.Count > 1) Console.WriteLine("  Soggetti: " + string.Join("; ", session.TargetChoices.Select(choice => $"{choice.Name} {choice.Lights} pose {choice.Hours}")));
                void List() { foreach (var row in NightRow.Build(session)) Console.WriteLine($"  {row.Night} | {row.Filter} ({row.FilterDetail}) | {row.Count} | {row.Total} | {row.Flat.Text}: {row.Flat.Why} | {row.Dark.Text} | {row.Bias.Text} | nuova={row.IsNew}"); }
                List();
                // What the folders say, believed: how the sessions change when every question gets its first answer.
                while (args.Contains("--answer") && session.Doubts.FirstOrDefault() is { } doubt)
                {
                    Console.WriteLine($"{doubt.Frames.Count} {doubt.Kind} del {doubt.Night}: {doubt.Written} -> {doubt.Folder}");
                    Press(window.FindControl<Button>("FirstAnswer")!);
                    await Settle();
                    while (session.IsReading) await Task.Delay(20);
                    await Settle();
                    List();
                    await Shot("answered");
                }
                return 0;
            }

            CheckPlans();
            await DemoDatasetGenerator.GenerateAsync(root);
            await Settle();
            var asiair = Path.Combine(root, "ASIAIR");
            var nina = Path.Combine(root, "NINA");
            var library = Path.Combine(root, "Libreria Master");
            // Frames that say Hα, sorted by hand under OIII.
            var sorted = Directory.CreateDirectory(Path.Combine(root, "A mano", "FILTER_OIII")).FullName;
            foreach (var file in Directory.EnumerateFiles(asiair, "*_Ha_*", SearchOption.AllDirectories)) File.Copy(file, Path.Combine(sorted, Path.GetFileName(file)));
            session.State.BaseFolder = Path.Combine(root, "Progetti");
            T Find<T>(string name) where T : Control => window.FindControl<T>(name)!;
            var map = Find<ProjectMap>("Map");
            map.Deaf = true;
            void OnMap(Func<MapData, object?> find) { map.Point(map.Find(find)); map.Click(); }

            // The first time everything moves: the sky turns while the files are read, then each goes to its night.
            (Motion.Off, map.Manual) = (false, true);
            await session.AddAsync([asiair]);
            await Settle();
            Check(map.InSky && map.Around == 0 && Find<Grid>("ProjectPage").Opacity == 0, "durante la lettura il cielo prende tutta la finestra");
            for (var step = 1; step <= 450; step++)
            {
                map.Advance(step / 50d);
                if (step == 90) await Shot("2-sky");
                if (step == 150) await Shot("2-flight");
            }
            Check(!map.InSky && !map.IsMoving && !Find<StartSky>("Sky").IsVisible && Find<Grid>("ProjectPage").Opacity == 1, "le pose devono arrivare una notte alla volta e poi fermarsi");
            (Motion.Off, map.Manual) = (true, false);
            map.Selected = null;
            await Shot("2-no-library");
            var rows = NightRow.Build(session);
            Check(rows.Count == 2 && rows.All(row => row.Flat.Settled && row.Dark.NeedsYou && row.Bias.NeedsYou) && !session.CanCreate, "senza libreria devono mancare Dark e Bias");
            Check(map.Data is { Lanes.Count: 2, Sessions.Count: 2 } drawn && drawn.Tracks.Count(track => track.Missing) == 2 && drawn.Tracks.Count(track => track.Kind == MapTrackKind.Flat && !track.Missing) == 2, "sulla mappa: due filtri con i loro Flat, e i posti vuoti di Dark e Bias");
            Check(Find<Button>("FooterButton").IsEffectivelyVisible && Find<Button>("FooterButton").Content as string == Text.T("Collegala", "Link it"), "senza libreria il pulsante la fa collegare");
            await Menu("2-missing-dark", () => OnMap(shown => shown.Tracks.First(track => track is { Missing: true, Kind: MapTrackKind.Dark })));

            // Dropped like any other folder: it holds only Masters, so it becomes the library.
            await session.AddAsync([library]);
            Check(session.State.MasterLibraries.Count == 1 && session.Sources.Count == 1 && session.LibraryMasters == 2, "la cartella di soli Master deve diventare la libreria");
            Check(session.CanCreate && session.Name == "Cygnus Loop" && session.ToCopy() is { Files: 16 }, $"pronto da creare: {session.Name}, {session.ToCopy()}");
            await Settle();
            Check(map.Data!.Tracks.All(track => !track.Missing), "con la libreria non manca più nulla sulla mappa");
            await Shot("3-ready");
            await Menu("3-library", () => Press(Find<Button>("LibraryButton")));

            // A night opens beside the map, with the pointer and with the keyboard; the tick and the space bar leave it out.
            var detail = Find<Border>("Detail");
            window.OpenNight(null);
            OnMap(shown => shown.Sessions[0]);
            await Settle();
            Check(detail.IsVisible && map.Selected is not null, "un clic su una notte la apre di fianco");
            await Shot("3-night");
            OnMap(shown => shown.Sessions[0]);
            await Settle();
            Check(!detail.IsVisible, "un altro clic la chiude");
            map.Focus();
            void Key(Avalonia.Input.Key key) => map.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = key });
            map.Point(null);
            Key(Avalonia.Input.Key.Right);
            Key(Avalonia.Input.Key.Enter);
            await Settle();
            Check(detail.IsVisible, "le frecce e Invio aprono una notte");
            Key(Avalonia.Input.Key.Space);
            await Settle();
            Check(session.KeptLights.Count == 4 && map.Data!.Sessions.Count(item => item.Out.Count == item.Files.Count) == 1, "la barra spaziatrice lascia fuori la notte");
            await Shot("3-left-out");
            Key(Avalonia.Input.Key.Space);
            Key(Avalonia.Input.Key.Escape);
            await Settle();
            Check(session.KeptLights.Count == 8, "e la rimette");
            window.OpenNight(null);

            window.ShowAsList(true);
            await Shot("3-list");
            Check(Find<Grid>("Panes").IsEffectivelyVisible && !map.IsVisible, "l’elenco prende il posto della mappa");
            var list = Find<ListBox>("Sessions");
            Check(list.ItemCount == 2 && Enumerable.Range(0, 2).All(index => list.ContainerFromIndex(index) is { Bounds.Height: > 0 }), "nell’elenco ogni sessione ha la sua riga");
            window.ShowAsList(false);

            // One frame that waits for a Dark is asked about alone, and is no reason to shoot one: the rest of its night has it. Nor is half a degree.
            var warm = session.Lights[0].Light;
            await session.CorrectAsync([warm], value => (value.HasTemperature, value.Temperature) = (true, 31));
            var mixed = NightRow.Build(session).Single(row => row.Dark.NeedsYou);
            Check(mixed.Asking(FrameKind.Dark) is [var alone] && alone.Path == warm.Path && mixed.Asking(FrameKind.Bias).Count == mixed.Lights.Count, "una scelta vale per le pose che la aspettano");
            Check(DarkShelf.Of(await session.LibraryAsync(), session.KeptLights).All(shelf => shelf.Missing.Count == 0), "una posa calda in una notte col suo Dark non chiede Dark nuovi");
            await session.CorrectAsync([warm], value => (value.HasTemperature, value.Temperature) = (false, null));
            var degrees = session.Lights[0].Light.EffectiveTemperatureC;
            await session.CorrectAsync(session.Lights.Select(item => item.Light).ToList(), value => (value.HasTemperature, value.Temperature) = (true, degrees + 0.6));
            Check(session.Open == 0 && DarkShelf.Of(await session.LibraryAsync(), session.KeptLights).All(shelf => shelf.Missing.Count == 0), "mezzo grado di differenza non è un Dark da riprendere");
            await session.CorrectAsync(session.Lights.Select(item => item.Light).ToList(), value => (value.HasTemperature, value.Temperature) = (false, null));

            session.Include([session.Lights[0].Light], false);
            Check(session.ToCopy() is { Files: 15 } && NightRow.Build(session).Any(row => row.Count.StartsWith("3/4")), "una posa lasciata fuori non si copia");
            session.Include([session.Lights[0].Light], true);

            // Name, place and results folder are the person's: typed in the window, they decide where the project goes.
            var (nameBox, placeBox, results) = (Find<TextBox>("NameBox"), Find<TextBox>("PlaceBox"), Find<TextBox>("ResultsBox"));
            await Settle();
            Check(nameBox is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } && placeBox is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true } && !nameBox.IsReadOnly && !placeBox.IsReadOnly && results.IsEffectivelyEnabled, "nome, destinazione e risultati devono essere modificabili");
            async Task Type(TextBox box, string text)
            {
                box.Focus();
                box.Text = text;
                box.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter });
                Find<Button>("MainButton").Focus();
                await Settle();
                while (session.IsReading) await Task.Delay(20);
                await Settle();
            }
            var elsewhere = Path.Combine(root, "Altro disco");
            await Type(placeBox, elsewhere);
            await Type(nameBox, "Velo prova");
            await Type(results, "Risultati WBPP");
            Check(session.TargetFolder == Path.Combine(elsewhere, "Velo_prova"), $"nome e destinazione scritti non valgono: {session.TargetFolder}");
            await Type(placeBox, "non un percorso");
            Check(session.NoticeIsProblem && session.TargetFolder == Path.Combine(elsewhere, "Velo_prova"), "un percorso sbagliato si spiega e non cambia nulla");

            OnMap(shown => shown.Sessions[0]);
            await Settle();
            window.OpenNight(null);
            var copying = window.RunMainAsync();
            // The bar changes height as the copy starts, and the map with it: the nights must stay out of reach all the same.
            map.Inset = new(map.Inset.Left, map.Inset.Top, map.Inset.Right, map.Inset.Bottom + 20);
            OnMap(shown => shown.Sessions[0]);
            Check(!detail.IsVisible && !detail.IsEnabled, "durante la copia la mappa non si apre e non cambia nulla");
            Check(Find<Button>("SecondButton").IsEffectivelyEnabled && Find<Button>("MainButton").IsEffectivelyEnabled && !nameBox.IsEffectivelyVisible && Find<ProgressBar>("Bar").IsEffectivelyVisible, "durante la copia Pausa e Interrompi devono rispondere");
            await window.RunMainAsync();
            await window.RunMainAsync();
            await copying;
            Check(session.CreatedRoot is { } withResults && Directory.Exists(Path.Combine(withResults, "Risultati_WBPP")), $"cartella dei risultati mancante: {session.Notice}");
            Check(session.CreatedRoot is { } made && ExistingProject.IsProject(made) && Directory.EnumerateFiles(made, "*.xpsm").Any(), $"progetto non creato: {session.Notice}");
            await Shot("4-created");
            var projectRoot = session.CreatedRoot!;

            // Another evening: the first drive and the library are gone, and the new night finds its project by its target.
            session.Clear();
            Directory.Delete(asiair, true);
            Directory.Delete(library, true);
            await Shot("5-start-again");
            await session.AddAsync([nina]);
            Check(session.Existing is null && session.TargetFolder == Path.Combine(elsewhere, "Cygnus_Loop"), "un nome diverso è un progetto diverso");
            await Type(nameBox, "Velo prova");
            Check(session.Joined && !nameBox.IsReadOnly && !placeBox.IsReadOnly, "il nome di un progetto esistente lo ritrova, e si può ancora cambiare");
            await Type(nameBox, "Velo altro");
            Check(session.Existing is null && session.Lights.Count == 8 && session.TargetFolder == Path.Combine(elsewhere, "Velo_altro"), $"cambiare nome deve staccarsi dal progetto trovato: {session.TargetFolder}, {session.Lights.Count}");
            await Type(nameBox, "Velo prova");
            Check(session.Existing?.Root == projectRoot && session.Lights.Count == 16 && session.NewLights == 8, $"la notte nuova deve entrare nel progetto: {session.Existing?.Root}, {session.NewLights}");
            Check(session.Open == 0, "le copie nel progetto devono calibrare la notte nuova");
            await Shot("6-second-night");
            CheckSizes("una notte che si aggiunge");

            var unknown = NightRow.Build(session).Single(row => row.FilterUnknown);
            await Menu("6-filter", () => OnMap(shown => shown.Lanes.First(lane => lane.Filter == unknown.Filter)));
            await session.SetFilterAsync(unknown.Lights[0], DemoDatasetGenerator.CustomFilterCatalogId);
            Check(NightRow.Build(session).All(row => !row.FilterUnknown), "il filtro scelto deve essere ricordato");
            var corrected = NightRow.Build(session)[0].Lights;
            await session.CorrectAsync(corrected, value => (value.HasGain, value.Gain) = (true, 777));
            Check(session.Open > 0 && session.Lights.Any(item => item.Light.Gain.Value == 777), "un gain corretto deve contare negli abbinamenti");
            await session.CorrectAsync(corrected, value => (value.HasGain, value.Gain) = (false, null));
            Check(session.Open == 0, "tornare ai dati dei file deve ripristinare gli abbinamenti");
            await Dialog("6-data", new DataWindow(corrected, "Prova"));
            var dark = NightRow.Build(session)[0];
            await Menu("6-dark", () => OnMap(shown => shown.Tracks.First(track => track.Kind == MapTrackKind.Dark)));
            await session.ChooseAsync(FrameKind.Dark, dark.Lights, dark.CandidatesFor(FrameKind.Dark).First(item => item.Fits).Frame);
            Check(session.Open == 0, "una scelta manuale valida deve restare valida");
            await Dialog("6-gear", new GearWindow(session.Gear[0]));
            await Dialog("6-settings", new SettingsWindow(session, window.Updates));
            await CheckUpdatesAsync(session, Dialog);
            var install = Find<Button>("UpdateButton");
            (install.IsVisible, install.Content) = (true, Text.T("Installa la 99.0.0", "Install 99.0.0"));
            await Settle();
            await Shot("6-update-button");
            Check(Find<StackPanel>("TopRight").Bounds.X >= Find<StackPanel>("TopLeft").Bounds.Right, "il pulsante dell’aggiornamento deve stare nella barra in alto");
            install.IsVisible = false;

            await window.RunMainAsync();
            Check(session.CreatedRoot == projectRoot && Directory.EnumerateFiles(Path.Combine(projectRoot, "Light"), "*", SearchOption.AllDirectories).Count() == 16, $"aggiornamento non riuscito: {session.Notice}");
            await Shot("7-updated");

            await session.OpenAsync(projectRoot);
            Check(session.Lights.Count == 16 && session.NewLights == 0 && session.ToCopy() is { Files: 0 }, "un progetto riaperto è completo e non ha nulla da copiare");
            await session.AddAsync([nina]);
            await session.KeepApartAsync();
            Check(session.Existing is null && session.TargetFolder != projectRoot, "“separato” non deve toccare il progetto esistente");
            await session.OpenAsync(Path.Combine(root, "manca"));
            Check(session.NoticeIsProblem && session.IsEmpty, "un progetto che non c’è si spiega e basta");
            await Shot("8-problem");

            // The file says one filter and the folder another: the app asks, and one click settles it.
            session.Clear();
            await session.AddAsync([Path.Combine(root, "A mano")]);
            await Settle();
            Check(session.Doubts.Count == 2 && Find<StackPanel>("Question").IsEffectivelyVisible, $"due domande attese, per i Light e per i Flat: {session.Doubts.Count}");
            await Shot("9-question");
            for (var answers = 0; answers < 2; answers++)
            {
                Press(Find<Button>("FirstAnswer"));
                await Settle();
                while (session.IsReading) await Task.Delay(20);
                await Settle();
            }
            Check(session.Doubts.Count == 0 && NightRow.Build(session).All(row => row.Filter == "OIII" && row.Flat.Settled), "la risposta vale per le pose e per i loro Flat");

            // Flats with no filter in the file, next to the Lights they were shot for: one click says which.
            var nameless = Directory.CreateDirectory(Path.Combine(root, "Senza nome")).FullName;
            foreach (var file in Directory.EnumerateFiles(sorted))
            {
                var bytes = await File.ReadAllBytesAsync(file);
                if (Path.GetFileName(file).StartsWith("Flat", StringComparison.OrdinalIgnoreCase)) bytes[bytes.AsSpan().IndexOf("FILTER  ="u8)] = (byte)'X';
                await File.WriteAllBytesAsync(Path.Combine(nameless, Path.GetFileName(file).Replace("_Ha_", "_")), bytes);
            }
            session.Clear();
            await session.AddAsync([nameless]);
            var unnamed = NightRow.Build(session).Single();
            var offered = unnamed.CandidatesFor(FrameKind.Flat);
            Check(unnamed.Flat.NeedsYou && offered is [{ OtherName: true, Fits: false }], "i Flat senza filtro si offrono, non si indovinano");
            await session.NameFilterAsync(unnamed.FramesOf(FrameKind.Flat, offered[0].Frame), unnamed.Lights[0].FilterName.Value!);
            Check(NightRow.Build(session).Single().Flat.Settled, "e con un clic calibrano la notte");

            // Two targets in one folder: choosing the other brings its nights in, and takes the first ones away.
            foreach (var file in Directory.EnumerateFiles(nina, "*", SearchOption.AllDirectories).Where(file => file.Contains("LIGHT")).ToList())
            {
                var bytes = await File.ReadAllBytesAsync(file);
                var at = bytes.AsSpan().IndexOf("'Cygnus Loop'"u8);
                Check(at > 0, "i Light di prova devono dire il soggetto");
                "'Crescent Ne'"u8.CopyTo(bytes.AsSpan(at));
                // The same coordinates would make it the same object under another name.
                foreach (var key in new[] { "RA      =", "DEC     =", "OBJCTRA =", "OBJCTDEC=" }) if (bytes.AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(key)) is > 0 and var place) bytes[place] = (byte)'X';
                await File.WriteAllBytesAsync(Path.Combine(root, "A mano", "altro-" + Path.GetFileName(file)), bytes);
            }
            session.Clear();
            session.State.Overrides.Clear();
            (Motion.Off, map.Manual) = (false, true);
            await session.AddAsync([Path.Combine(root, "A mano")]);
            await Settle();
            void Play(double seconds) { for (var until = map.Clock + seconds; map.Clock < until;) map.Advance(map.Clock + 1 / 50d); }
            void Escape() => window.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Escape });
            Play(6);
            var settled = map.Data!;
            map.Watch();
            map.Show(settled);
            Play(0.4);
            Check(map.InSky, "i file letti girano ancora");
            Escape();
            Play(0.1);
            Check(!map.InSky && map.IsMoving, "Esc fa partire le notti subito, come un clic");
            Escape();
            Play(0.1);
            Check(!map.IsMoving && map.Data is not null, "e un altro Esc le porta al loro posto");
            Play(3);
            Check(session.TargetChoices.Count == 3, $"due soggetti e “Tutti insieme”: {session.TargetChoices.Count}");
            var questions = session.Doubts.Count;
            // The name and the nights change together: never the old nights under the new name.
            var (title, first, other) = (Find<TextBlock>("ProjectTitle"), session.TargetChoices.First(choice => choice.Chosen), session.TargetChoices.First(choice => !choice.Chosen));
            bool Shown(TargetChoice choice) => map.Data!.Sessions.Sum(item => item.Files.Count) == choice.Lights && title.Text == choice.Name;
            Check(Shown(first) && first.Lights != other.Lights, $"i due soggetti di prova devono distinguersi: {first.Lights}, {other.Lights}");
            var mismatched = 0;
            map.Moved += Watch;
            session.Changed += Agree;
            void Watch() { if (map.Data is not null && !Shown(first) && !Shown(other)) mismatched++; }
            void Agree() { if (session.Target is not { } target || !session.Lights.All(item => target.Lights.Contains(item.Light))) mismatched++; }
            var choosing = session.ChooseTargetAsync(other.Key);
            while (!choosing.IsCompleted) { await Task.Delay(1); Dispatcher.UIThread.RunJobs(); Play(0.02); }
            await choosing;
            await Settle();
            map.Moved -= Watch;
            session.Changed -= Agree;
            Check(mismatched == 0 && Shown(other), $"nome e notti cambiano insieme: {mismatched}");
            Play(0.3);
            Check(map.IsMoving && !map.InSky, "le notti dell’altro soggetto devono arrivare una per volta");
            Play(6);
            Check(!map.IsMoving, "e fermarsi");
            Check((questions, session.Doubts.Count) is (0, 2) or (2, 0), $"le domande sui filtri riguardano solo il soggetto che si guarda: {questions}, {session.Doubts.Count}");

            // The list is on screen while another folder is read: back on the map everything is there.
            window.ShowAsList(true);
            session.Clear();
            await session.AddAsync([Path.Combine(root, "A mano")]);
            await Settle();
            Check(!map.InSky && Find<TextBlock>("Summary").Text is { Length: > 0 }, "nell’elenco nessun cielo aspetta nascosto");
            window.ShowAsList(false);
            await Settle();
            Check(!map.IsMoving && map.Around == 1 && Find<Grid>("ProjectPage").Opacity == 1 && map.Data is not null, "tornando alla mappa la finestra non è vuota");

            // An archive: every target has its place, in a list when they are too many for the line.
            (Motion.Off, map.Manual) = (true, false);
            CheckSizes("due soggetti");
            var light = Directory.EnumerateFiles(Path.Combine(root, "A mano"), "altro-*").First();
            for (var number = 1; number < 10; number++)
            {
                var bytes = await File.ReadAllBytesAsync(light);
                System.Text.Encoding.ASCII.GetBytes($"'Oggetto {number:00} '"[..13]).CopyTo(bytes.AsSpan(bytes.AsSpan().IndexOf("'Crescent Ne'"u8)));
                await File.WriteAllBytesAsync(Path.Combine(root, "A mano", $"oggetto-{number}.fits"), bytes);
            }
            await session.ReadAsync();
            await Settle();
            Check(session.Targets.Count == 11 && Find<Button>("TargetsButton").IsEffectivelyVisible && !Find<ItemsControl>("TargetList").IsEffectivelyVisible, $"undici soggetti in un elenco: {session.Targets.Count}");
            await Shot("10-archive");
            CheckSizes("undici soggetti");
            window.ShowAsList(true);
            await Settle();
            CheckSizes("elenco");
            window.ShowAsList(false);
            window.OpenNight(NightRow.Build(session)[0].Key);
            await Settle();
            CheckSizes("notte aperta");
            window.OpenNight(null);
            await Menu("10-targets", () => Press(Find<Button>("TargetsButton")));
            Press(Find<Button>("TargetsButton"));
            await Settle();
            var last = session.TargetChoices.Last(choice => choice.Name.StartsWith("Oggetto"));
            Press(Popup()!.GetVisualDescendants().OfType<Button>().Single(button => Avalonia.Automation.AutomationProperties.GetName(button)?.StartsWith(last.Name) == true));
            await Settle();
            while (session.IsReading) await Task.Delay(20);
            await Settle();
            Check(Find<TextBlock>("ProjectTitle").Text == last.Name && session.Lights.Count == 1, "scegliendo un soggetto dall’elenco si apre il suo progetto");

            // A folder with nothing to organise: the sky lets go, and the page says why.
            (Motion.Off, map.Manual) = (false, true);
            session.Clear();
            var nothing = Directory.CreateDirectory(Path.Combine(root, "vuota")).FullName;
            await session.AddAsync([nothing]);
            await Settle();
            Check(!map.InSky && session.NoticeIsProblem && Find<Grid>("ProjectPage").Opacity == 1, "senza immagini il cielo si spegne e il motivo si legge");
            (Motion.Off, map.Manual) = (true, false);

            Console.WriteLine("SELF CHECK PASSED");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"SELF CHECK FAILED: {exception}");
            return 1;
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    /// <summary>How many pictures a second the map really draws on this screen, from the drop to the last file in its place.</summary>
    private static async Task PaceAsync(MainWindow window, string folder)
    {
        var map = window.FindControl<ProjectMap>("Map")!;
        var times = new List<double>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await Task.Delay(500);
        map.Moved += () => times.Add(clock.Elapsed.TotalMilliseconds);
        await window.Session.AddAsync([folder]);
        await Task.Delay(7500);
        Console.WriteLine("salti: " + string.Join(", ", times.Zip(times.Skip(1), (one, next) => (At: one - times[0], Long: next - one)).Where(step => step.Long > 30).Select(step => $"{step.At / 1000:0.00} s per {step.Long:0} ms")));
        var steps = times.Zip(times.Skip(1), (one, next) => next - one).Where(step => step < 400).Order().ToList();
        Console.WriteLine($"{window.Session.Lights.Count} Light, {times.Count} immagini in {(times[^1] - times[0]) / 1000:0.0} s, scala {window.RenderScaling}, {window.Bounds.Width:0}x{window.Bounds.Height:0}: mediana {steps[steps.Count / 2]:0.0} ms, 95% {steps[(int)(steps.Count * 0.95)]:0.0} ms, peggiore {steps[^1]:0.0} ms");
    }

    /// <summary>A made-up release: found, downloaded by itself or only when asked, recognised the next time, and thrown away when damaged.</summary>
    private static async Task CheckUpdatesAsync(ProjectSession session, Func<string, Window, Task> dialog)
    {
        var (payload, downloads) = (new byte[300_000], 0);
        new Random(3).NextBytes(payload);
        const string file = "AstroProjectForge-99.0.0-win-x64-setup.exe", site = "https://github.com/astropuzzo/astroproject-forge/releases/";
        var manifest = System.Text.Json.JsonSerializer.Serialize(new { schema = 1, product = "AstroProject Forge", channel = "Stable", version = "99.0.0", publishedAtUtc = DateTimeOffset.UnixEpoch, releaseNotesUrl = site + "tag/v99.0.0", signed = false,
            installer = new { url = site + "download/v99.0.0/" + file, sha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(payload)), sizeBytes = payload.Length, fileName = file } });
        Updater Fresh() => new(session, new(new HttpClient(new Server(address =>
        {
            if (address.EndsWith("stable.json", StringComparison.Ordinal)) return new StringContent(manifest, System.Text.Encoding.UTF8, "application/json");
            if (!address.EndsWith(file, StringComparison.Ordinal)) return null;
            downloads++;
            return new ByteArrayContent(payload);
        })), platform: Core.Releases.ReleasePlatform.WindowsX64));
        var path = Core.IO.AppDataPaths.Combine("Updates", file);
        if (File.Exists(path)) File.Delete(path);
        var before = session.State.DownloadUpdates;
        session.State.DownloadUpdates = false;
        var asked = Fresh();
        Check(await asked.LookAsync() && asked is { Available: "99.0.0", IsReady: false } && downloads == 0, "senza il permesso l’aggiornamento si annuncia e non si scarica");
        session.State.DownloadUpdates = true;
        var alone = Fresh();
        Check(await alone.LookAsync() && alone.IsReady && downloads == 1 && File.ReadAllBytes(path).AsSpan().SequenceEqual(payload), $"con il permesso si scarica da solo, intero: {alone.Problem}");
        await dialog("6-update", new SettingsWindow(session, alone));
        var again = Fresh();
        Check(await again.LookAsync() && again.IsReady && downloads == 1, "già scaricato, non si scarica due volte");
        File.WriteAllBytes(path, [1, 2, 3]);
        Check((await again.InstallAsync()).Length > 0 && !again.IsReady, "un file rovinato non si installa");
        Check(await again.FetchAsync() && again.IsReady && downloads == 2, "e si può scaricare di nuovo");
        session.State.DownloadUpdates = before;
        File.Delete(path);
    }

    private sealed class Server(Func<string, HttpContent?> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(answer(request.RequestUri!.AbsoluteUri) is { } content ? new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = content } : new(System.Net.HttpStatusCode.NotFound));
    }

    /// <summary>Hundreds of made-up projects in windows of any size: every frame at its hour on its own ring, and nothing over anything else, or outside.</summary>
    private static void CheckPlans()
    {
        var random = new Random(4);
        for (var trial = 0; trial < 400; trial++)
        {
            var (nights, lanes) = (trial % 4 == 0 ? random.Next(40, 130) : random.Next(1, 40), random.Next(1, 9));
            var sessions = Enumerable.Range(0, nights).Select(night =>
            {
                var (exposure, began, files) = (new[] { 10d, 60, 300, 1200 }[random.Next(4)], 17 + random.NextDouble() * 8, random.Next(1, 120));
                return new MapSession($"{night}", night, random.Next(lanes), exposure, Enumerable.Range(0, files).Select(file => $"{night}-{file}").ToList(), new HashSet<string>(), Enumerable.Range(0, files).Select(file => random.Next(9) == 0 ? (double?)null : began + file * exposure / 3600).ToList(), ["x"], night);
            }).ToList();
            var tracks = Enumerable.Range(0, random.Next(1, 9)).Select(set => new MapTrack((MapTrackKind)random.Next(3), random.Next(lanes), [random.Next(nights)], ["300 s"], random.Next(4) == 0, ["x"], set)).ToList();
            var data = new MapData(Enumerable.Range(0, nights).Select(night => new MapNight($"{night}", $"{night}", "set", 0.5, true, false, [])).ToList(), Enumerable.Range(0, lanes).Select(lane => new MapLane($"{lane}", "", new Avalonia.Media.Color[1], [], lane)).ToList(), sessions, tracks, null);
            var tall = random.Next(230, 1300);
            var size = new Size(random.Next(tall < 430 ? 620 : 400, 2500), tall);
            var plan = new DialPlan(data, size);
            var where = $"prova {trial}: {nights} notti, {lanes} filtri, {size}";
            Check(plan.Outer >= 70 && plan.Centre.X - plan.Outer >= 0 && plan.Centre.X + plan.Outer <= size.Width && plan.Centre.Y - plan.Outer >= 0 && plan.Centre.Y + DialPlan.Dates <= size.Height + 0.5, $"{where}: gli anelli escono dalla pagina");
            Check(Enumerable.Range(0, nights).All(night => plan.Radius(night) - plan.Thick / 2 >= plan.Inner - 0.01 && plan.Radius(night) + plan.Thick / 2 <= plan.Outer + plan.Thick / 2) && (plan.Pitch < 1.5 || plan.Thick < plan.Pitch), $"{where}: due notti si toccano");
            for (var session = 0; session < sessions.Count; session++)
                for (var file = 0; file < sessions[session].Files.Count; file++)
                    Check(plan.Hours(session, file) is var shot && plan.Angle(shot.From) >= Math.PI - 0.001 && plan.Angle(shot.To) <= Math.Tau + 0.001 && (sessions[session].Hours[file] is not { } hour || shot.From == hour), $"{where}: una posa non è alla sua ora");
            Check(plan.Lanes.Values.All(box => box.X >= 0 && box.Right <= size.Width && !box.Intersects(new Rect(plan.Centre.X - 60, plan.Centre.Y - 60, 120, 60))), $"{where}: un filtro copre il centro");
            var boxes = plan.Columns.SelectMany((_, column) => Enumerable.Range(0, plan.Lines).Select(line => plan.Line(column, line))).Concat(plan.Columns.Select(column => new Rect(column.X, column.Y, column.Width, 20))).ToList();
            Check(boxes.All(box => box.Bottom <= size.Height + 1 && box.Right <= size.Width + 1) && boxes.All(one => boxes.All(other => one == other || one.Deflate(0.5).Intersect(other.Deflate(0.5)) is { Width: <= 0 } or { Height: <= 0 })), $"{where}: due calibrazioni si sovrappongono");
        }
    }

    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static void Press(Button button) => button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

    private static Control? Popup() => MainWindow.LastFlyout is { IsOpen: true, Content: Control content } ? content.FindAncestorOfType<FlyoutPresenter>() ?? content : null;
    private static void Close() => MainWindow.LastFlyout?.Hide();
}
