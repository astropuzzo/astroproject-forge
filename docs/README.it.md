# AstroProject Forge

[Download](https://github.com/astropuzzo/astroproject-forge/releases/latest) · [Guida](GUIDA_RAPIDA.md) · [Segnala un problema](https://github.com/astropuzzo/astroproject-forge/issues/new?template=bug_report.yml)

AstroProject Forge organizza acquisizioni FITS/XISF multisessione per PixInsight WeightedBatchPreprocessing. Ricostruisce le notti oltre la mezzanotte, separa filtri e sessioni ottiche, abbina Flat/Dark/Bias e genera la struttura e le Grouping Keywords richieste dal progetto.

![Ogni notte è un anello: le ore di ripresa, i filtri e ciò che le calibra](images/project-it.png)

## Come funziona

1. **Trascina la cartella della notte** sulla finestra. Light e Flat insieme vanno bene, e anche più soggetti. Una cartella che contiene solo Master Dark e Bias diventa la tua libreria Master e resta memorizzata.
2. **Guarda le notti.** Ogni anello è una notte. Passaci sopra per leggere quando hai ripreso e che cosa la calibra; cliccala per vedere i suoi file e lasciarne fuori qualcuno. In ambra c’è ciò che aspetta una risposta: clicca lì per vedere che cosa manca o per scegliere.
3. **Controlla il nome**, dove **salvare** il progetto e la cartella dei **risultati** di WBPP, in basso.
4. **Crea progetto**, poi **Apri in PixInsight**. WBPP si apre compilato e non parte da solo: controlla **Calibration**, poi premi **Run**.

Un’altra notte sullo stesso soggetto? Trascina la sua cartella: l’app trova il progetto e aggiunge solo i file nuovi. Per tenerla separata scegli **Creane uno nuovo**, oppure cambia il nome o la destinazione.

![Una notte nuova si aggiunge al progetto](images/new-night-it.png)

I pacchetti Windows, Linux e macOS sono disponibili nella pagina [Releases](https://github.com/astropuzzo/astroproject-forge/releases/latest). Non è necessario installare .NET separatamente.

Copyright © 2026 Gianmarco Spagnoli. Software gratuito per uso personale e non commerciale.
