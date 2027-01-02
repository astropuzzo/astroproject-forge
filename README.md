# AstroProject Forge

**Prepare multi-night astrophotography data for PixInsight WBPP.**

**Prepara acquisizioni astrofotografiche multisessione per PixInsight WBPP.**

[Download the latest version](https://github.com/astropuzzo/astroproject-forge/releases/latest) · [Quick start](docs/QUICK_START.md) · [Guida rapida](docs/GUIDA_RAPIDA.md) · [Report a problem](https://github.com/astropuzzo/astroproject-forge/issues/new?template=bug_report.yml)

![A folder is dropped, its files turn like stars while they are read, then settle into one ring for each night](docs/images/project.webp)

Every picture on this page shows made-up data.

## English

AstroProject Forge turns the folders of your nights into a project ready for PixInsight WeightedBatchPreprocessing. It reads the headers, puts frames taken after midnight with the evening they belong to, matches Flats, Darks and Bias, and copies everything into one ordered folder.

### Main features

- drop a folder of FITS or XISF files from N.I.N.A., ASIAIR or any software that writes usable headers: Lights, Flats, Darks and Bias are told apart and matched;
- every night is a ring around the pole, from dusk on the left to dawn on the right, with each frame at the hour it was shot; one colour for each filter, and a thin line while the Moon was up;
- the Flats, Darks and Bias in use are written below, and each says why it was chosen; what is missing is in amber, and is settled right there;
- several targets in one folder become a project each, and "m51", "M 51" and "Messier 51" are the same target; drop a whole archive and a list shows every target with its hours in each filter;
- when a file names one filter and its folder another, the app asks which was on;
- files PixInsight has already worked on are not counted as frames;
- name, destination and PixInsight results folder in plain sight;
- a new night joins the project of the same target by itself, even when the drive of the earlier nights is unplugged;
- masters or raw subs: a set of raw Darks or Bias is exported whole for WBPP to integrate, and Dark Flats calibrate the Flats;
- one or more master libraries, linked once and used for every project, with a chart of the Darks you have and the ones to shoot;
- camera, telescope, filters, gain, offset, temperature and night can be corrected without touching the files;
- verified copies: originals are never changed, and only new files are copied;
- PixInsight opens with WBPP filled in: files, masters, grouping keywords and output directory;
- it fits small screens too: a laptop with large text, or your computer seen from a tablet;
- Italian and English; Windows, macOS and Linux.

### Quick start

1. **Drop the night's folder** on the window. Lights and Flats together are fine, and so are several targets. A folder that holds only master Darks and Bias becomes your master library and is remembered.
2. **Look at the nights.** Each ring is one night. Point at it to read when it was shot and what calibrates it; click it to see its files and leave some out. Amber marks what needs an answer: click it to see what is missing or to choose.
3. **Check the name**, where to **save** the project and the **results** folder for WBPP, at the bottom.
4. **Create project**, then **Open in PixInsight**. WBPP opens filled in and does not start by itself: check **Calibration**, then press **Run**.

Another night of the same target? Drop its folder: the app finds the project and adds only the new files. To keep it apart, choose **Make a new one**, or change the name or the destination.

![A new night joins the project](docs/images/new-night-en.png)

Click the field at the top left to correct camera, telescope, reducer or pixel size. Click a filter's name to say which filter it really is. In an open night every line can be changed: filter, gain, offset, temperature and night. **List** shows the same project as folders, sessions and files; **Folders** says where the files come from, and adds or removes them. **Settings** holds the language, the animations, the hour a new night starts, the values to use when a file does not give them, the free space to leave on the drive, and the updates, which download by themselves and are installed when you ask.

The project also contains a `.xpsm` process icon and a `.js` launcher, to open WBPP by hand. Direct launch requires PixInsight 1.9.4 or newer in its standard installation location.

### Keyboard

`Ctrl+N` new project, `Ctrl+O` open a project, `Ctrl+Enter` the main button. On the nights: arrows to move, `Enter` to open, `Space` to leave a night out or put it back, `Esc` to close.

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
- ogni notte è un anello attorno al polo, dalla sera a sinistra all’alba a destra, con ogni posa all’ora in cui l’hai scattata; un colore per filtro, e un filo chiaro finché la Luna era alta;
- sotto sono scritti i Flat, i Dark e i Bias usati, e ognuno dice perché è stato scelto; quello che manca è in ambra, e si sistema lì;
- più soggetti nella stessa cartella diventano un progetto ciascuno, e “m51”, “M 51” e “Messier 51” sono lo stesso soggetto; trascini un archivio intero e un elenco mostra ogni soggetto con le sue ore per filtro;
- se un file dice un filtro e la sua cartella un altro, l’app chiede quale c’era;
- i file già lavorati da PixInsight non contano come pose;
- nome, destinazione e cartella dei risultati di PixInsight sempre in vista;
- una notte nuova si aggiunge da sola al progetto dello stesso soggetto, anche se il disco delle notti precedenti è scollegato;
- Master o sub grezzi: un set di Dark o Bias grezzi viene esportato intero perché WBPP lo integri, e i Dark Flat calibrano i Flat;
- una o più librerie Master, collegate una volta e usate per ogni progetto, con lo schema dei Dark che hai e di quelli da riprendere;
- camera, telescopio, filtri, gain, offset, temperatura e notte si correggono senza toccare i file;
- copie verificate: gli originali non cambiano mai, e si copiano solo i file nuovi;
- PixInsight si apre con WBPP già compilato: file, Master, Grouping Keywords e cartella dei risultati;
- si usa anche su uno schermo piccolo: un portatile con il testo ingrandito, o il tuo computer visto da un tablet;
- italiano e inglese; Windows, macOS e Linux.

### Avvio rapido

1. **Trascina la cartella della notte** sulla finestra. Light e Flat insieme vanno bene, e anche più soggetti. Una cartella che contiene solo Master Dark e Bias diventa la tua libreria Master e resta memorizzata.
2. **Guarda le notti.** Ogni anello è una notte. Passaci sopra per leggere quando hai ripreso e che cosa la calibra; cliccala per vedere i suoi file e lasciarne fuori qualcuno. In ambra c’è ciò che aspetta una risposta: clicca lì per vedere che cosa manca o per scegliere.
3. **Controlla il nome**, dove **salvare** il progetto e la cartella dei **risultati** di WBPP, in basso.
4. **Crea progetto**, poi **Apri in PixInsight**. WBPP si apre compilato e non parte da solo: controlla **Calibration**, poi premi **Run**.

Un’altra notte sullo stesso soggetto? Trascina la sua cartella: l’app trova il progetto e aggiunge solo i file nuovi. Per tenerla separata scegli **Creane uno nuovo**, oppure cambia il nome o la destinazione.

![Una notte nuova si aggiunge al progetto](docs/images/new-night-it.png)

Clicca il campo inquadrato, in alto a sinistra, per correggere camera, telescopio, riduttore o pixel. Clicca il nome di un filtro per dire quale filtro è davvero. In una notte aperta ogni voce si può cambiare: filtro, gain, offset, temperatura e notte. **Elenco** mostra lo stesso progetto come cartelle, sessioni e file; **Cartelle** dice da dove arrivano i file, e ne aggiunge o ne toglie. In **Impostazioni** trovi la lingua, le animazioni, l’ora in cui cambia la notte, i valori da usare quando un file non li dice, lo spazio da lasciare libero sul disco e gli aggiornamenti, che si scaricano da soli e si installano quando lo chiedi tu.

Nel progetto trovi anche l’icona `.xpsm` e lo script `.js`, per aprire WBPP a mano. L’apertura diretta richiede PixInsight 1.9.4 o successivo nel percorso d’installazione standard.

### Tastiera

`Ctrl+N` nuovo progetto, `Ctrl+O` apre un progetto, `Ctrl+Invio` il pulsante principale. Sulle notti: frecce per muoversi, `Invio` per aprire, `Spazio` per lasciare fuori una notte o rimetterla, `Esc` per chiudere.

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
