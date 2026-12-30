# AstroProject Forge

**Prepare multi-night astrophotography data for PixInsight WBPP.**

**Prepara acquisizioni astrofotografiche multisessione per PixInsight WBPP.**

[Download the latest version](https://github.com/astropuzzo/astroproject-forge/releases/latest) · [Quick start](docs/QUICK_START.md) · [Guida rapida](docs/GUIDA_RAPIDA.md) · [Report a problem](https://github.com/astropuzzo/astroproject-forge/issues/new?template=bug_report.yml)

![A night, its calibration and the photograph itself](docs/images/project-en.png)

## English

AstroProject Forge turns the folders of your nights into a project ready for PixInsight WeightedBatchPreprocessing. It reads the headers, puts frames taken after midnight with the evening they belong to, matches Flats, Darks and Bias, and copies everything into one ordered folder.

### Main features

- drop a folder of FITS or XISF files from N.I.N.A., ASIAIR or any software that writes usable headers: Lights, Flats, Darks and Bias are told apart and matched;
- one line per night and filter, with its hours and its calibration; what needs an answer is the only thing in amber;
- your own frames on screen, stretched, with a strip that shows how sharp each one is, so the soft ones can be left out;
- name, destination and PixInsight results folder in plain sight;
- a new night joins the project of the same target by itself, even when the drive of the earlier nights is unplugged;
- masters or raw subs: a set of raw Darks or Bias is exported whole for WBPP to integrate, and Dark Flats calibrate the Flats;
- one or more master libraries, linked once and used for every project;
- camera, telescope, filters, gain, offset, temperature and night can be corrected without touching the files;
- verified copies: originals are never changed, and only new files are copied;
- PixInsight opens with WBPP filled in: files, masters, grouping keywords and output directory;
- Italian and English; Windows, macOS and Linux.

### Quick start

1. **Drop the night's folder** on the window. Lights and Flats together are fine. A folder that holds only master Darks and Bias becomes your master library and is remembered.
2. **Check the project.** At the top are its **name**, where to **save** it and the **results** folder for WBPP. Below, one line per night: open an amber label to see what is missing or to choose. Untick a night to leave it out.
3. **Look at the frames.** Click or drag on the strip, or use the arrow keys. `Delete` leaves a frame out; when some are softer than the rest, one button leaves them all out.
4. **Create project**, then **Open in PixInsight**. WBPP opens filled in and does not start by itself: check **Calibration**, then press **Run**.

Another night of the same target? Drop its folder: the app finds the project and adds only the new files. To keep it apart, choose **Make a new one**, or change the name or the destination.

![A new night joins the project](docs/images/new-night-en.png)

Click the camera line over the photograph to correct camera, telescope, reducer or pixel size. Click a filter's name to say which filter it really is. **Correct data** changes gain, offset, temperature, filter and night of the selected line. **Settings** holds the language, the hour a new night starts, the values to use when a file does not give them, and the free space to leave on the drive.

The project also contains a `.xpsm` process icon and a `.js` launcher, to open WBPP by hand. Direct launch requires PixInsight 1.9.4 or newer in its standard installation location.

### Keyboard

`Ctrl+N` new project, `Ctrl+O` open a project, `Ctrl+Enter` the main button, arrows and `Delete` on the frame strip.

The suggested Master Library layout starts with the camera:

```text
MasterLibrary/
└── Camera-ZWO-ASI2600MC/
    └── Gain-100/
        └── Offset-51/
            └── Temp--10C/
                ├── Dark/
                └── Bias/
```

Folder names are not mandatory. Headers remain the primary metadata source.

## Italiano

AstroProject Forge trasforma le cartelle delle tue notti in un progetto pronto per PixInsight WeightedBatchPreprocessing. Legge gli header, rimette gli scatti dopo mezzanotte con la loro sera, abbina Flat, Dark e Bias e copia tutto in una cartella ordinata.

### Funzioni principali

- trascini una cartella di FITS o XISF da N.I.N.A., ASIAIR o qualsiasi software con header utilizzabili: Light, Flat, Dark e Bias vengono riconosciuti e abbinati;
- una riga per notte e filtro, con le sue ore e la sua calibrazione; in ambra c’è solo ciò che aspetta una risposta;
- le tue pose a schermo, stirate, con una striscia che mostra quanto è nitida ognuna, così lasci fuori quelle sfocate;
- nome, destinazione e cartella dei risultati di PixInsight sempre in vista;
- una notte nuova si aggiunge da sola al progetto dello stesso soggetto, anche se il disco delle notti precedenti è scollegato;
- Master o sub grezzi: un set di Dark o Bias grezzi viene esportato intero perché WBPP lo integri, e i Dark Flat calibrano i Flat;
- una o più librerie Master, collegate una volta e usate per ogni progetto;
- camera, telescopio, filtri, gain, offset, temperatura e notte si correggono senza toccare i file;
- copie verificate: gli originali non cambiano mai, e si copiano solo i file nuovi;
- PixInsight si apre con WBPP già compilato: file, Master, Grouping Keywords e cartella dei risultati;
- italiano e inglese; Windows, macOS e Linux.

### Avvio rapido

1. **Trascina la cartella della notte** sulla finestra. Light e Flat insieme vanno bene. Una cartella che contiene solo Master Dark e Bias diventa la tua libreria Master e resta memorizzata.
2. **Controlla il progetto.** In alto trovi il **nome**, dove **salvarlo** e la cartella dei **risultati** di WBPP. Sotto, una riga per notte: apri un’etichetta ambra per vedere che cosa manca o per scegliere. Togli la spunta a una notte per lasciarla fuori.
3. **Guarda le pose.** Clicca o trascina sulla striscia, oppure usa le frecce. `Canc` scarta una posa; se alcune sono più sfocate delle altre, un pulsante le scarta tutte.
4. **Crea progetto**, poi **Apri in PixInsight**. WBPP si apre compilato e non parte da solo: controlla **Calibration**, poi premi **Run**.

Un’altra notte sullo stesso soggetto? Trascina la sua cartella: l’app trova il progetto e aggiunge solo i file nuovi. Per tenerla separata scegli **Creane uno nuovo**, oppure cambia il nome o la destinazione.

![Una notte nuova si aggiunge al progetto](docs/images/new-night-it.png)

Clicca la riga della camera sopra la foto per correggere camera, telescopio, riduttore o pixel. Clicca il nome di un filtro per dire quale filtro è davvero. **Correggi dati** cambia gain, offset, temperatura, filtro e notte della riga selezionata. In **Impostazioni** trovi la lingua, l’ora in cui cambia la notte, i valori da usare quando un file non li dice e lo spazio da lasciare libero sul disco.

Nel progetto trovi anche l’icona `.xpsm` e lo script `.js`, per aprire WBPP a mano. L’apertura diretta richiede PixInsight 1.9.4 o successivo nel percorso d’installazione standard.

### Tastiera

`Ctrl+N` nuovo progetto, `Ctrl+O` apre un progetto, `Ctrl+Invio` il pulsante principale, frecce e `Canc` sulla striscia delle pose.

## Downloads

| Platform | Packages |
| --- | --- |
| Windows 10/11 x64 | Installer `.exe`, portable `.zip` |
| Linux x64 / ARM64 | Package `.deb`, portable `.tar.gz` |
| macOS 13+ Intel / Apple Silicon | Disk image `.dmg`, portable `.zip` |

Packages are self-contained; .NET does not need to be installed separately. PixInsight is only required after export.

### Installing on macOS

1. Download the DMG matching your Mac: `osx-arm64` for Apple Silicon or `osx-x64` for Intel.
2. Open the DMG and drag **AstroProject Forge** to **Applications**.
3. Because the current free builds are not Apple-notarized, the first launch may be blocked. Open **System Settings → Privacy & Security**, find the AstroProject Forge message and select **Open Anyway**. Confirm once.

Do not disable Gatekeeper globally. Future updates are downloaded and hash-checked by the app, but macOS still asks for installation confirmation.

### Installazione su macOS

1. Scarica il DMG corretto: `osx-arm64` per Apple Silicon oppure `osx-x64` per Mac Intel.
2. Apri il DMG e trascina **AstroProject Forge** in **Applicazioni**.
3. Le build gratuite attuali non sono notarizzate da Apple. Se il primo avvio viene bloccato, apri **Impostazioni di Sistema → Privacy e Sicurezza**, individua il messaggio relativo ad AstroProject Forge e seleziona **Apri comunque**. Conferma una sola volta.

Non disattivare globalmente Gatekeeper. Gli aggiornamenti vengono scaricati e verificati dall’app, ma macOS richiede comunque la conferma d’installazione.

## Build

Requires [.NET SDK 10](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
dotnet run --project dotnet/AstroForge.Core.Tests/AstroForge.Core.Tests.csproj -c Release
dotnet build dotnet/AstroForge.CrossPlatform/AstroForge.CrossPlatform.csproj -c Release
```

Windows, macOS and Linux run the same Avalonia app (`AstroProjectForge`) over the same Core and application model. The Windows release is published self-contained and single-file for `win-x64` and packaged with Inno Setup (`qa-gate.ps1`, `build-distribution.ps1`).

## Project

Created by [Gianmarco Spagnoli (@astropuzzo)](https://github.com/astropuzzo).

Copyright © 2026 Gianmarco Spagnoli. Official binaries are free for personal, non-commercial use. See [LICENSE](LICENSE).
