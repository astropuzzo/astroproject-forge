# Cross-platform parity gate

This document is a release gate, not a wishlist. Windows, Linux and macOS artifacts must not be
published until every **P0 parity** row passes on the native operating system. The Avalonia
application (`dotnet/AstroForge.CrossPlatform`, executable `AstroProjectForge`) is the only
UI on every platform, Windows included.
Every platform uses the same Core assembly, parsers, matching engine, persistence and
export engine.

Status values: `implemented` means the code is present and builds; `native QA` means it
still requires an interaction test on the named OS; `blocked` prevents publication.

| Capability | Avalonia code | Windows QA | Linux QA | macOS QA | Release class |
|---|---:|---:|---:|---:|---:|
| Generic FITS/XISF files and recursive folders | implemented | native QA | native QA | native QA | P0 |
| Multiple calibration libraries, priority and offline state | implemented | native QA | native QA | native QA | P0 |
| Header-first metadata and project fallback values | implemented | native QA | native QA | native QA | P0 |
| Astronomical-night boundary across midnight | shared Core | automated | automated | automated | P0 |
| Dark/Bias matching and guided review assignments | implemented | native QA | native QA | native QA | P0 |
| Adaptive WBPP grouping-keyword recipe | implemented | native QA | native QA | native QA | P0 |
| Verified project export, preflight, pause/resume/cancel | implemented | native QA | native QA | native QA | P0 |
| Camera-first Master Library organization | shared Core | automated | automated | automated | P0 |
| One window: drop, check, create, open in PixInsight | implemented | native QA | native QA | native QA | P0 |
| Name, destination and results folder editable before the copy | implemented | automated | automated | automated | P0 |
| Project continued from its own copies | shared Core | automated | automated | automated | P0 |
| Project map: sky while reading, nights, calibration under them, keyboard, no motion on request | implemented | automated | automated | automated | P0 |
| A 1.x `.astroforge` file opens its folders | implemented | native QA | n/a | n/a | P0 |
| Settings persistence and log | implemented | native QA | native QA | native QA | P0 |
| Camera, optics, reducer and filters read from headers and always correctable by the user | shared Core | automated | automated | automated | P0 |
| Signed platform-aware application updates | implemented | native QA | blocked | blocked | commercial |
| Responsive window at 1000–2560 px and HiDPI | implemented | native QA | native QA | native QA | P0 |
| Keyboard navigation and screen-reader names | implemented | native QA | native QA | native QA | P0 |
| English UI/localization | implemented | native QA | native QA | native QA | P0 |
| Windows x64 self-contained single-file build and Inno Setup installer | implemented | native QA | n/a | n/a | P0 |
| Upgrade over a WPF-era install (`AstroForge.App.exe` removed, shortcuts repointed) | implemented | native QA | n/a | n/a | P0 |
| Linux self-contained x64/ARM64 package | implemented | n/a | native QA | n/a | P0 |
| macOS Intel/Apple Silicon `.app` bundle | implemented | n/a | n/a | native QA | P0 |
| macOS signing, hardened runtime and notarization | prepared only | n/a | n/a | blocked | commercial |
| Linux desktop entry, icon and AppImage/deb packaging | pending | n/a | blocked | n/a | commercial |

## Required native scenarios

Each architecture must run these tests against disposable fixtures and at least one real,
redacted project:

1. Drop a folder, drop a second one, close, reopen and continue the project.
2. Confirm nights across midnight and a manual choice of Flat, Dark and Bias.
3. Open the window at 100%, 150% and 200% scaling; verify no clipped action.
4. Change name and destination, also when the frames join an existing project.
5. Create a project, pause, stop, start again and compare all SHA-256 hashes.
6. Open the project folder in Explorer, Finder or the Linux file manager.
7. Launch the packaged artifact from a clean standard-user account with no .NET SDK.

## Publication rule

CI compilation is necessary but not sufficient. A GitHub release is allowed only after the
four cross-platform architecture jobs and the Windows QA job pass and the three native QA
columns contain no `blocked` P0 row.
# Stato aggiornamenti

Windows scarica e avvia il setup con avanzamento visibile. macOS e Linux selezionano
automaticamente il pacchetto corretto dalla release GitHub, ne verificano lo SHA-256,
mostrano il download e aprono l’installer di sistema. La sostituzione dell’app richiede
la conferma prevista dal sistema operativo; non viene simulata come installazione silenziosa.
