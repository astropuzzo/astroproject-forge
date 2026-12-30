using AstroForge.App.Services;
using AstroForge.Core.Demo;
using AstroForge.Core.Export;
using AstroForge.Core.IO;
using AstroForge.Core.Models;
using AstroForge.CrossPlatform.Project;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AstroForge.CrossPlatform;

/// <summary>
/// Goes through the app the way a person does, on synthetic images. <c>--smoke-test</c> only checks (CI runs it on every system);
/// <c>--capture folder [--language it] [--size 1120x720] [--open path]</c> also saves a picture of each moment.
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
            if (After("--size")?.Split('x') is [var width, var height]) (window.Width, window.Height) = (double.Parse(width), double.Parse(height));
            var session = window.Session;

            async Task Settle() { for (var pass = 0; pass < 6; pass++) { await Task.Delay(30); Dispatcher.UIThread.RunJobs(); } }
            async Task Shot(string name, Control? of = null)
            {
                await Settle();
                if (folder is null) return;
                Directory.CreateDirectory(folder);
                var target = of ?? window;
                using var bitmap = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(target.Bounds.Width), (int)Math.Ceiling(target.Bounds.Height)));
                bitmap.Render(target);
#pragma warning disable CS0618 // PNG at the default level is all a picture for review needs.
                bitmap.Save(Path.Combine(folder, name + ".png"));
#pragma warning restore CS0618
            }
            async Task Menu(string name, Func<Button> find)
            {
                await Settle();
                var button = find();
                button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                await Shot(name + "-behind");
                var presenter = Popup();
                Check(presenter is not null, $"{name}: il menu non si apre");
                if (folder is not null) { File.Delete(Path.Combine(folder, name + "-behind.png")); await Shot(name, presenter); }
                Close();
            }
            async Task Dialog(string name, Window dialog)
            {
                var closed = dialog.ShowDialog(window);
                await Shot(name, dialog);
                dialog.Close();
                await closed;
            }

            await Shot("1-start");
            if (After("--open") is { } real)
            {
                await session.AddAsync(real.Split('|'));
                await Settle();
                await Task.Delay(int.Parse(After("--wait") ?? "6000"));
                await Shot("real");
                if (session.Lights.Count > 0) await Dialog("real-data", new DataWindow(session.Lights.Select(item => item.Light).ToList(), session.Name));
                if (session.Gear.Count > 0) await Dialog("real-gear", new GearWindow(session.Gear[0]));
                await Dialog("real-settings", new SettingsWindow(session, window.Updates));
                Console.WriteLine($"{session.Lights.Count} Light, {session.Open} aperti, destinazione {session.TargetFolder}, notice '{session.Notice}'");
                foreach (var row in NightRow.Build(session)) Console.WriteLine($"  {row.Night} | {row.Filter} ({row.FilterDetail}) | {row.Count} | {row.Total} | {row.Flat.Text} | {row.Dark.Text} | {row.Bias.Text} | nuova={row.IsNew}");
                return 0;
            }

            await DemoDatasetGenerator.GenerateAsync(root);
            await Settle();
            var asiair = Path.Combine(root, "ASIAIR");
            var nina = Path.Combine(root, "NINA");
            var library = Path.Combine(root, "Libreria Master");
            session.State.BaseFolder = Path.Combine(root, "Progetti");

            await session.AddAsync([asiair]);
            await Shot("2-no-library");
            var rows = NightRow.Build(session);
            Check(rows.Count == 2 && rows.All(row => row.Flat.Settled && row.Dark.NeedsYou && row.Bias.NeedsYou) && !session.CanCreate, "senza libreria devono mancare Dark e Bias");
            await Menu("2-missing-dark", () => Buttons(window, "ask")[0]);

            // Dropped like any other folder: it holds only Masters, so it becomes the library.
            await session.AddAsync([library]);
            Check(session.State.MasterLibraries.Count == 1 && session.Sources.Count == 1 && session.LibraryMasters == 2, "la cartella di soli Master deve diventare la libreria");
            Check(session.CanCreate && session.Name == "Cygnus Loop" && session.ToCopy() is { Files: 16 }, $"pronto da creare: {session.Name}, {session.ToCopy()}");
            await Shot("3-ready");

            session.Include([session.Lights[0].Light], false);
            Check(session.ToCopy() is { Files: 15 } && NightRow.Build(session).Any(row => row.Count.StartsWith("3/4")), "una posa lasciata fuori non si copia");
            session.Include([session.Lights[0].Light], true);

            // Name, place and results folder are the person's: typed in the window, they decide where the project goes.
            T Find<T>(string name) where T : Control => window.FindControl<T>(name)!;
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

            var copying = window.RunMainAsync();
            Check(Find<Button>("SecondButton").IsEffectivelyEnabled && Find<Button>("MainButton").IsEffectivelyEnabled && !nameBox.IsEffectivelyEnabled, "durante la copia Pausa e Interrompi devono rispondere");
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

            var unknown = NightRow.Build(session).Single(row => row.FilterUnknown);
            await Menu("6-filter", () => Buttons(window, "ask")[0]);
            await session.SetFilterAsync(unknown.Lights[0], DemoDatasetGenerator.CustomFilterCatalogId);
            Check(NightRow.Build(session).All(row => !row.FilterUnknown), "il filtro scelto deve essere ricordato");
            var corrected = NightRow.Build(session)[0].Lights;
            await session.CorrectAsync(corrected, value => (value.HasGain, value.Gain) = (true, 777));
            Check(session.Open > 0 && session.Lights.Any(item => item.Light.Gain.Value == 777), "un gain corretto deve contare negli abbinamenti");
            await session.CorrectAsync(corrected, value => (value.HasGain, value.Gain) = (false, null));
            Check(session.Open == 0, "tornare ai dati dei file deve ripristinare gli abbinamenti");
            await Dialog("6-data", new DataWindow(corrected, "Prova"));
            var dark = NightRow.Build(session)[0];
            await Menu("6-dark", () => window.GetVisualDescendants().OfType<Button>().First(button => button.Tag is CalibrationCell { Kind: FrameKind.Dark }));
            await session.ChooseAsync(FrameKind.Dark, dark.Lights, dark.CandidatesFor(FrameKind.Dark).First(item => item.Fits).Frame);
            Check(session.Open == 0, "una scelta manuale valida deve restare valida");
            await Dialog("6-gear", new GearWindow(session.Gear[0]));
            await Dialog("6-settings", new SettingsWindow(session, window.Updates));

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

    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    private static List<Button> Buttons(Window window, string style) => window.GetVisualDescendants().OfType<Button>().Where(button => button.Classes.Contains(style) && button.IsEffectivelyVisible).ToList();

    private static Control? Popup() => MainWindow.LastFlyout is { IsOpen: true, Content: Control content } ? content.FindAncestorOfType<FlyoutPresenter>() ?? content : null;
    private static void Close() => MainWindow.LastFlyout?.Hide();
}
