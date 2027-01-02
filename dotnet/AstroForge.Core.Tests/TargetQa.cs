using AstroForge.Core.Analysis;
using AstroForge.Core.Equipment;
using AstroForge.Core.Filters;
using AstroForge.Core.Models;
using AstroForge.Core.Parsing;
using AstroForge.Core.Scanning;
using AstroForge.Core.Sessions;
using AstroForge.Core.Targets;

/// <summary>
/// What real folders hold: two or three objects in one night, nights nobody named, the copies PixInsight left from the last time,
/// and a camera used now behind a reducer and now without.
/// </summary>
internal static class TargetQa
{
    private static readonly SessionSettings Settings = new(TimeZoneInfo.Utc, new TimeOnly(12, 0));

    public static async Task RunAsync()
    {
        foreach (var (left, right) in new[] { ("m51", "M 51"), ("Messier 51", "M_51"), ("sh2-129", "Sh2 129"), ("Sharpless 2-129", "SH2_129"), ("ngc4631", "NGC 4631"), ("Soul Nebula", "IC 1848"), ("Nebulosa Anima", "ic1848"),
            ("Nebulosa crescent", "NGC 6888"), ("Sh 2-88", "Sh2 88"), ("M 81-82", "M_81-82"), ("M 31 Panel 2", "M31"), ("M 31_1-2", "M 31"), ("Andromeda P3", "M 31"), ("Sh2_232", "Sh2 232"), ("Velo Orientale", "Eastern Veil Nebula") })
            Assert(TargetName.Key(left) == TargetName.Key(right) && TargetName.Key(left).Length > 0, $"“{left}” e “{right}” sono lo stesso oggetto: {TargetName.Key(left)} / {TargetName.Key(right)}");
        foreach (var (left, right) in new[] { ("M 51", "M 101"), ("NGC 281", "IC 281"), ("M 1", "M 11"), ("Medusa", "IC 443"), ("M 81", "M 82"), ("M 81-82", "M 65-66"), ("Sh 2-88", "Sh 2-54"), ("M 81-82", "M 81"), ("IC 59-63", "IC 5963") })
            Assert(TargetName.Key(left) != TargetName.Key(right), $"“{left}” e “{right}” sono oggetti diversi.");
        Assert(TargetName.Display("m51") == "M 51" && TargetName.Display("sh2-129") == "Sh2 129" && TargetName.Display("Soul Nebula") == "Soul Nebula" && TargetName.Display("M 31 Panel 2") == "M 31" && TargetName.Display("M 65-66") == "M 65-66" && TargetName.Display("M 31_1-2") == "M 31", "Nome mostrato errato.");
        Assert(TargetName.Key("FlatWizard") == "" && TargetName.Key(null) == "" && TargetName.Key(" ") == "", "Un segnaposto non è un nome.");

        Assert(TargetCatalog.All.Count > 250 && TargetCatalog.All.Select(target => target.Designation).Distinct().Count() == TargetCatalog.All.Count
            && TargetCatalog.All.All(target => target.RaDeg is >= 0 and < 360 && target.DecDeg is >= -90 and <= 90 && target.SizeArcmin > 0), "Catalogo degli oggetti non valido.");
        foreach (var (ra, dec, expected) in new[] { (80.66, 33.40, "IC 410"), (202.47, 47.2, "M 51"), (10.68, 41.2, "M 31"), (83.8, -5.4, "M 42"), (314.0, 31.7, "NGC 6992") })
            Assert(TargetCatalog.At(ra, dec)?.Designation == expected, $"A {ra} {dec} c’è {expected}, non {TargetCatalog.At(ra, dec)?.Designation}.");
        Assert(TargetCatalog.At(150, 80) is null, "Dove non c’è nulla non si inventa un nome.");

        // One folder, three objects, as on a spring night: each is a project.
        var night = new List<FrameMetadata>();
        for (var index = 0; index < 6; index++) night.Add(Light("m51", "13 29 52", "+47 11 40", index));
        for (var index = 0; index < 4; index++) night.Add(Light("M 101", "14 03 12", "+54 20 56", 10 + index));
        for (var index = 0; index < 2; index++) night.Add(Light("NGC 4631", "12 42 08", "+32 32 29", 20 + index));
        var groups = TargetGroups.Split(night);
        Assert(groups.Select(group => $"{group.Name} {group.Lights.Count}").SequenceEqual(["M 51 6", "M 101 4", "NGC 4631 2"]), $"Tre oggetti attesi: {string.Join(", ", groups.Select(group => $"{group.Name} {group.Lights.Count}"))}");

        // Spelled in two ways, left without a name, renamed with the same framing, or cut in the panels of a mosaic: one object.
        groups = TargetGroups.Split([Light("M 51", "13 29 52", "+47 11 40", 1), Light("m51", "13 29 50", "+47 12 00", 2), Light(null, "13 29 55", "+47 11 00", 3), Light("Vortice mia", "13 29 51", "+47 11 50", 4)]);
        Assert(groups.Count == 1 && groups[0].Lights.Count == 4 && groups[0].Name == "M 51", $"Un solo oggetto atteso: {groups.Count}, {groups[0].Name}.");
        groups = TargetGroups.Split([Light("M 31 Panel 1", "00 40 00", "+40 30 00", 1), Light("M 31 Panel 2", "00 45 30", "+42 00 00", 2)]);
        Assert(groups.Count == 1 && groups[0].Name == "M 31", "I pannelli di un mosaico sono un progetto.");

        // WBPP registers the panels of a mosaic apart, and two spellings of one object together.
        Assert(TargetGroups.Fields([Light("M 31 Panel 1", "00 40 00", "+40 30 00", 1), Light("M 31 Panel 2", "00 45 30", "+42 00 00", 2)]).Count == 2, "I pannelli di un mosaico vanno registrati separati.");
        Assert(TargetGroups.Fields([Light("M 51", "13 29 52", "+47 11 40", 1), Light("m51", "13 29 50", "+47 12 00", 2)]).Count == 1, "Due grafie dello stesso oggetto non vanno separate in WBPP.");

        groups = TargetGroups.Split([Light(null, "05 22 39", "+33 24 14", 1), Light(null, "05 22 40", "+33 24 00", 2)]);
        Assert(groups.Count == 1 && groups[0] is { Name: "IC 410", NamedBySky: true }, $"Una notte senza nome si riconosce da dove puntava il telescopio: {groups[0].Name}.");
        // Two nameless framings of an object wider than the field: one project to choose, two fields for WBPP.
        FrameMetadata[] wide = [Light(null, "20 58 00", "+44 50 00", 1), Light(null, "21 01 00", "+43 30 00", 2)];
        groups = TargetGroups.Split(wide);
        Assert(groups.Count == 1 && groups[0] is { Name: "NGC 7000", Lights.Count: 2 }, $"Due inquadrature dello stesso oggetto sono un progetto: {string.Join(", ", groups.Select(group => $"{group.Name} {group.Lights.Count}"))}.");
        Assert(TargetGroups.Fields(wide).Select(field => field.Name).Distinct().Count() == 2, "Per WBPP restano due campi, con due nomi.");
        groups = TargetGroups.Split([Light(null, null, null, 1), Light(null, null, null, 2)]);
        Assert(groups.Count == 1 && groups[0].Name == "", "Senza nome e senza coordinate resta un gruppo da nominare.");
        groups = TargetGroups.Split([Light("M 51", "13 29 52", "+47 11 40", 1), Light(null, null, null, 2)]);
        Assert(groups.Count == 1, "Un Light che non dice nulla sta con l’unico oggetto che c’è.");
        groups = TargetGroups.Split([Light("M 51", "13 29 52", "+47 11 40", 1), Light("M 101", "14 03 12", "+54 20 56", 2), Light(null, null, null, 3)]);
        Assert(groups.Count == 3, "Con due oggetti, un Light che non dice nulla si chiede.");

        // Rome: full Moon up at dusk and down at dawn, last quarter up around midnight.
        var full = Moon.Up(new DateOnly(2026, 3, 3), 41.9, 12.5, TimeSpan.FromHours(1), 18, 30);
        var last = Moon.Up(new DateOnly(2026, 3, 11), 41.9, 12.5, TimeSpan.FromHours(1), 18, 30);
        Assert(full is [{ From: < 18.6, To: > 29.5 }] && last is [{ From: > 24.5 and < 27.5, To: 30 }], $"Luna sopra l’orizzonte: {string.Join(" ", full)} / {string.Join(" ", last)}");
        await ProcessedAsync();
        Trains();
        FiltersFromFolders();
        FlatsOfTheirNight();
        Console.WriteLine("PASS: oggetti separati e nominati, file già lavorati lasciati fuori, focale dai file verificati.");
    }

    /// <summary>A folder with last month's WBPP output in it holds every frame four times; it is one night.</summary>
    private static async Task ProcessedAsync()
    {
        var root = Directory.CreateTempSubdirectory("AstroForge-processed-").FullName;
        try
        {
            (string, object)[] Headers(string type) => [("IMAGETYP", type), ("FILTER", "HOO"), ("EXPTIME", 300.0), ("GAIN", 100), ("DATE-OBS", "2026-07-23T21:55:37"), ("OBJECT", "M 51")];
            TestImages.Fits(Path.Combine(root, "LIGHT", "a.fits"), 8, 6, (_, _) => 100, Headers("LIGHT"));
            TestImages.Fits(Path.Combine(root, "LIGHT", "b.fits"), 8, 6, (_, _) => 100, Headers("LIGHT"));
            TestImages.Fits(Path.Combine(root, "registered", "mia.fits"), 8, 6, (_, _) => 100, Headers("LIGHT"));
            var samples = new byte[8 * 6 * 4];
            (string, string)[] keywords = [("IMAGETYP", "'LIGHT'"), ("EXPTIME", "300"), ("FILTER", "'HOO'")];
            foreach (var (folder, name) in new[] { ("calibrated", "a_c.xisf"), ("debayered", "a_c_d.xisf"), ("registered", "a_c_d_r.xisf") })
                TestImages.Xisf(Path.Combine(root, "PI", folder, "Light_BIN-1", name), 8, 6, 1, "Float32", samples, keywords, ["PCL:Signature:Calibration"]);
            TestImages.Xisf(Path.Combine(root, "PI", "master", "masterLight_FILTER-HOO.xisf"), 8, 6, 1, "Float32", samples, [("IMAGETYP", "'Master Light'"), ("FILTER", "'HOO'")], ["PCL:Signature:Integration"]);
            TestImages.Xisf(Path.Combine(root, "PI", "master", "masterFlat_FILTER-HOO.xisf"), 8, 6, 1, "Float32", samples, [("IMAGETYP", "'Master Flat'"), ("FILTER", "'HOO'")], ["PCL:Signature:Calibration"]);
            // Moved out of WBPP's folders and renamed, it still carries the signature.
            TestImages.Xisf(Path.Combine(root, "LIGHT", "spostato.xisf"), 8, 6, 1, "Float32", samples, keywords, ["PCL:AlignmentMatrix"]);
            TestImages.Xisf(Path.Combine(root, "LIGHT", "grezzo_C.xisf"), 8, 6, 1, "Float32", samples, keywords, ["Instrument:Camera:Name"]);

            var scanner = new ProjectScanner();
            var frames = await scanner.ScanAsync([root], Settings);
            var lights = frames.Where(frame => frame is { Kind: FrameKind.Light, IsMaster: false }).Select(frame => frame.FileName).Order().ToList();
            Assert(lights.SequenceEqual(["a.fits", "b.fits", "grezzo_C.xisf", "mia.fits"]), $"Le copie lavorate da PixInsight non sono pose: {string.Join(", ", lights)}");
            Assert(scanner.LastProcessedFiles == 1 && scanner.LastSkippedSteps, $"I file esclusi si contano: {scanner.LastProcessedFiles}.");
            Assert((await scanner.ScanAsync([root], Settings, keepProcessed: true)).Count(frame => frame is { Kind: FrameKind.Light, IsMaster: false }) == 5, "Le copie di un progetto già fatto si leggono tutte.");
            Assert(frames.Count(frame => frame is { Kind: FrameKind.Light, IsMaster: true }) == 1 && frames.Count(frame => frame is { Kind: FrameKind.Flat, IsMaster: true }) == 1, "I Master di WBPP restano utilizzabili.");
        }
        finally { Directory.Delete(root, true); }
    }

    private static readonly string Root = Path.Combine(Path.GetTempPath(), "AstroForge-sorted");

    private static FrameMetadata At(string path, FrameKind kind, string? filter, string when, double rotation = 0, bool master = false, bool processed = false)
    {
        var headers = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["IMAGETYP"] = master ? $"Master {kind}" : kind.ToString(), ["INSTRUME"] = "ZWO ASI2600MC Pro", ["FOCALLEN"] = 800.0, ["NAXIS1"] = 6248, ["NAXIS2"] = 4176, ["XBINNING"] = 1, ["YBINNING"] = 1, ["GAIN"] = 100, ["OFFSET"] = 51,
            ["EXPTIME"] = kind == FrameKind.Light ? 600.0 : 2.5, ["SET-TEMP"] = -10.0, ["BAYERPAT"] = "RGGB", ["DATE-OBS"] = when, ["ROTATOR"] = rotation, ["SWCREATE"] = "N.I.N.A. 3.2"
        };
        if (filter is not null) headers["FILTER"] = filter;
        var frame = FrameClassifier.Classify(Path.Combine(Root, path.Replace('\\', Path.DirectorySeparatorChar)), headers, Settings);
        frame.IsProcessed = processed;
        return frame;
    }

    /// <summary>Nights shot with no wheel connected: the files say nothing, the folder the person put them in does.</summary>
    private static void FiltersFromFolders()
    {
        string? Read(string path, params FrameMetadata[] others)
        {
            var frame = At(path, FrameKind.Light, null, "2026-07-23T22:00:00");
            FolderFilterResolver.Apply([frame, .. others]);
            return frame.FilterName.Value;
        }
        foreach (var (path, expected) in new[] { (@"FILTER_HOO\DAY_1\LIGHT\a.fits", "HOO"), (@"2026-03-29\FLAT\HOO\a.fits", "HOO"), (@"Ha\Light\a.fits", "Ha"), (@"Filtro OIII\a.fits", "OIII"), (@"Filtro 3\LIGHT\a.fits", "Filtro 3"), (@"SIOIII\HOO\a.fits", "HOO") })
            Assert(Read(path) == expected, $"{path}: filtro {Read(path) ?? "nessuno"}, atteso {expected}.");
        foreach (var (path, expected) in new[] { (@"L-eXtreme\a.fits", "L-eXtreme"), (@"Optolong L-Pro\LIGHT\a.fits", "Optolong L-Pro"), (@"OIII 6.5nm\a.fits", "OIII 6.5nm"), (@"Blue\a.fits", "Blue") })
            Assert(Read(path) == expected, $"{path}: filtro {Read(path) ?? "nessuno"}, atteso {expected}.");
        Assert(Read(@"B\a.fits", At(@"R\a.fits", FrameKind.Light, null, "2026-07-23T22:00:00"), At(@"G\a.fits", FrameKind.Light, null, "2026-07-23T22:00:00")) == "B", "Accanto a R e G, B è il blu.");
        foreach (var path in new[] { @"2026-07-23\LIGHT\a.fits", @"M 51 2026\DAY_1\a.fits", @"LIGHTS\600s\a.fits", @"immagini\SOUL\a.fits", @"Deep Sky\a.fits", @"Moon\a.fits", @"Nebula\LIGHT\a.fits", @"S2\a.fits", @"N2\LIGHT\a.fits", @"D2\a.fits",
            @"All Projects\a.fits", @"Personal Projects\M 51\a.fits", @"L\a.fits", @"B\a.fits" })
            Assert(Read(path) is null, $"{path}: qui non c’è nessun filtro, non “{Read(path)}”.");
        Assert(Read(@"FILTER_SIIOIII\LIGHT\a.fits", At(@"x\b.fits", FrameKind.Light, "SIOIII", "2026-07-23T22:00:00")) == "SIOIII", "La cartella segue il nome che usano gli altri file.");
        var written = At(@"FILTER_HOO\a.fits", FrameKind.Light, "SIOIII", "2026-07-23T22:00:00");
        FolderFilterResolver.Apply([written]);
        Assert(written.FilterName.Value == "SIOIII", "Il filtro scritto nel file vale più della cartella.");

        // 32 Flats say HOO and 32 more, shot without a filter, lie next to them: the folder's name is not theirs.
        var (named, bare) = (At(@"2026-03-29\FLAT\HOO\a.fits", FrameKind.Flat, "HOO", "2026-03-29T21:16:00"), At(@"2026-03-29\FLAT\HOO\b.fits", FrameKind.Flat, null, "2026-03-30T06:01:00"));
        FolderFilterResolver.Apply([named, bare]);
        Assert(bare.FilterName.Value is null, "Flat senza filtro accanto a Flat HOO non sono altri Flat HOO.");

        // Flats that say HOO, sorted by hand under FILTER_SIOIII: a question, with both answers in it.
        var doubts = FolderFilterResolver.Doubts([At(@"FILTER_SIOIII\DAY_2\FLAT\HOO\f.fits", FrameKind.Flat, "HOO", "2025-09-15T17:35:00"), At(@"FILTER_SIOIII\DAY_2\LIGHT\SIOIII\l.fits", FrameKind.Light, "SIOIII", "2025-09-06T00:25:00"),
            At(@"2026-04-24\FLAT\HOO\f.fits", FrameKind.Flat, "QUAD", "2026-04-24T17:35:00")]);
        Assert(doubts is [{ Kind: FrameKind.Flat, Written: "HOO", Folder: "SIOIII", Frames.Count: 1 }], $"Un solo dubbio atteso: {string.Join(" ", doubts.Select(doubt => $"{doubt.Written}/{doubt.Folder}"))}.");
    }

    /// <summary>
    /// Real folders: Flats shot with the rotator disconnected (N.I.N.A. writes exactly 0), an older set that happens to agree on the angle, and the
    /// master Flat of last month's run. Each night gets the Flats that were shot for it.
    /// </summary>
    private static void FlatsOfTheirNight()
    {
        string Chosen(FrameMetadata light, params FrameMetadata[] flats)
        {
            var result = ProjectAnalyzer.Analyze([light, .. flats]).Lights[0];
            return result.Flat.Selected is { } selected ? selected.Frame.FileName : result.Flat.Status.ToString();
        }
        var light = At(@"DAY_3\2025-11-05\LIGHT\HOO\l.fits", FrameKind.Light, "HOO", "2025-11-05T22:00:00", 17.5);
        var old = At(@"DAY_2\2025-10-28\FLAT\HOO\old.fits", FrameKind.Flat, "HOO", "2025-10-29T06:36:00", 17.4);
        var own = At(@"DAY_3\2025-11-05\FLAT\HOO\own.fits", FrameKind.Flat, "HOO", "2025-11-05T17:43:00", 0);
        Assert(Chosen(light, old, own) == "own.fits", $"I Flat della stessa notte valgono più di quelli di una settimana prima: {Chosen(light, old, own)}.");
        var earlier = At(@"DAY_3\2025-11-05\LIGHT\HOO\e.fits", FrameKind.Light, "HOO", "2025-11-03T23:00:00", 17.6);
        Assert(Chosen(earlier, old, own) == "own.fits", "Le notti tenute nella stessa cartella usano gli stessi Flat.");
        // With every Flat in one folder the calendar decides, as before.
        Assert(Chosen(At(@"LIGHT\l.fits", FrameKind.Light, "HOO", "2025-11-05T22:00:00", 17.5), At(@"FLAT\old.fits", FrameKind.Flat, "HOO", "2025-10-29T06:36:00", 17.4), At(@"FLAT\own.fits", FrameKind.Flat, "HOO", "2025-11-05T17:43:00", 0)) == "own.fits", "Senza cartelle distinte decide la data.");
        // An angle that was really measured still speaks: a camera turned by 40° had other dust shadows.
        Assert(Chosen(light, old, At(@"DAY_3\2025-11-05\FLAT\HOO\turned.fits", FrameKind.Flat, "HOO", "2025-11-07T17:43:00", 57)) == "old.fits", "Un angolo misurato e diverso conta ancora.");
        // The same with two older sets that tie: the calendar chooses between those two, not the turned one that had lost.
        Assert(Chosen(light, old, At(@"DAY_1\2025-10-20\FLAT\HOO\older.fits", FrameKind.Flat, "HOO", "2025-10-20T06:36:00", 0), At(@"FLAT\turned.fits", FrameKind.Flat, "HOO", "2025-11-07T17:43:00", 57)) == "old.fits", "La data decide solo fra i set a pari merito.");
        // The rotator was off for the Lights too: an old set with an angle does not know more about them than their own Flats.
        Assert(Chosen(At(@"DAY_3\2025-11-05\LIGHT\HOO\z.fits", FrameKind.Light, "HOO", "2025-11-05T22:00:00", 0), At(@"DAY_2\2025-10-28\FLAT\HOO\old57.fits", FrameKind.Flat, "HOO", "2025-10-29T06:36:00", 57), own) == "own.fits", "Con il rotatore spento valgono i Flat della stessa notte.");
        var master = At(@"PI\master\masterFlat.xisf", FrameKind.Flat, "HOO", "2025-11-05T17:43:00", 17.5, master: true, processed: true);
        Assert(Chosen(light, master, own) == "own.fits", "I Flat grezzi valgono più del Master di una vecchia elaborazione.");
        Assert(Chosen(light, master) == "masterFlat.xisf", "Se i grezzi non ci sono più, il vecchio Master serve.");
        // PixInsight drops the camera's angle from a master: that must not make it better than the very Flats it was made from.
        var (day, turned) = (At(@"DAY_1\FLAT\HOO\day.fits", FrameKind.Flat, "HOO", "2025-10-20T06:36:00", 40), At(@"PI\master\masterFlat_day.xisf", FrameKind.Flat, "HOO", "2025-10-20T06:36:00", 0, master: true, processed: true));
        Assert(Chosen(light, day, turned) == "day.fits", "Un Master non vale più dei suoi stessi Flat.");
        // Only the master is left of the Flats shot the morning after: it is nearer than raw ones of the week before.
        Assert(Chosen(light, old, At(@"DAY_3\2025-11-05\master\masterFlat.xisf", FrameKind.Flat, "HOO", "2025-11-06T17:43:00", 0, master: true, processed: true)) == "masterFlat.xisf", "Un Master più vicino vale più di Flat grezzi lontani.");
        Assert(Chosen(At(@"LIGHT\m.fits", FrameKind.Light, "HOO", "2025-11-05T22:00:00", 17.5), At(@"FLAT\near.fits", FrameKind.Flat, "HOO", "2025-11-06T17:36:00", 17.5), At(@"FLAT\masterFlat_old.fits", FrameKind.Flat, "HOO", "2025-08-20T17:36:00", 17.5, master: true)) == "near.fits", "Un Master di mesi prima non vale più dei Flat del giorno dopo.");
        // A degree off is how a rotator stops, not another set-up.
        Assert(Chosen(light, old, At(@"DAY_3\2025-11-05\FLAT\HOO\close.fits", FrameKind.Flat, "HOO", "2025-11-05T17:43:00", 16.3)) == "close.fits", "Un grado di differenza conta meno della notte.");
    }

    /// <summary>A telescope confirmed once at 800 mm, and nights shot with a 0.75 reducer: the files know better than a saved "no reducer".</summary>
    private static void Trains()
    {
        var saved = new EquipmentOverride { TelescopeId = "lacerta-fotonewton-200-800-edition-2021", ReducerFactor = 1, PixelUm = 3.76 };
        InstrumentProfile At(double focal, EquipmentOverride said, string telescope = "Lacerta newt") =>
            InstrumentProfile.Build([Light("X", "05 22 39", "+33 24 14", 1, focal, telescope)], equipmentProfiles: _ => said)!;
        Assert(At(800, saved) is { FocalMm: 800, ReducerFactor: null }, "A 800 mm il profilo salvato vale com’è.");
        var reduced = At(600, saved);
        Assert(reduced is { FocalMm: 600, ReducerFactor: 0.75 } && reduced.Telescope.Telescope?.Id == saved.TelescopeId && Math.Abs(reduced.ImageScale!.Value - 1.293) < 0.005, $"Con file a 600 mm la focale è 600: {reduced.FocalMm}, {reduced.ImageScale}.");
        Assert(At(348, saved) is { FocalMm: 348, Telescope.Telescope: null }, "348 mm non sono quel telescopio con un riduttore: è un altro.");
        Assert(At(600, saved, "Askar FRA600") is { FocalMm: 600, Telescope.Telescope.Id: "fra600" }, "Un telescopio riconosciuto dal suo nome non si confonde con quello salvato.");
        var corrected = saved with { ReducerFactor = 0.75, SaidAtFocalMm = 800, SaidOfTelescope = "Lacerta newt" };
        Assert(At(800, corrected) is { FocalMm: 600 }, "Una correzione fatta su questi file vale più di quello che dicono.");
        Assert(At(800, saved with { ReducerFactor = 0.75 }) is { FocalMm: 600 }, "Un riduttore dichiarato prima di questa versione resta valido.");
    }

    private static FrameMetadata Light(string? name, string? ra, string? dec, int index, double focal = 800, string telescope = "Newton")
    {
        var headers = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        {
            ["IMAGETYP"] = "LIGHT", ["INSTRUME"] = "ZWO ASI2600MC Pro", ["TELESCOP"] = telescope, ["FOCALLEN"] = focal, ["XPIXSZ"] = 3.76, ["NAXIS1"] = 6248, ["NAXIS2"] = 4176, ["XBINNING"] = 1,
            ["EXPTIME"] = 300.0, ["FILTER"] = "HOO", ["DATE-OBS"] = $"2026-03-20T22:{index % 60:00}:00"
        };
        if (name is not null) headers["OBJECT"] = name;
        if (ra is not null) { headers["OBJCTRA"] = ra; headers["OBJCTDEC"] = dec; }
        return FrameClassifier.Classify(Path.Combine(Path.GetTempPath(), $"target_{index:0000}.fits"), headers, Settings);
    }

    private static void Assert(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}
