# AstroProject Forge

[Download](https://github.com/astropuzzo/astroproject-forge/releases/latest) · [Guida](GUIDA_RAPIDA.md) · [Segnala un problema](https://github.com/astropuzzo/astroproject-forge/issues/new?template=bug_report.yml)

AstroProject Forge organizza acquisizioni FITS/XISF multisessione per PixInsight WeightedBatchPreprocessing. Ricostruisce le notti oltre la mezzanotte, separa filtri e sessioni ottiche, abbina Flat/Dark/Bias e genera la struttura e le Grouping Keywords richieste dal progetto.

![Una notte, la sua calibrazione e la foto](images/project-it.png)

## Come funziona

1. **Trascina la cartella della notte** sulla finestra. Light e Flat insieme vanno bene. Una cartella che contiene solo Master Dark e Bias diventa la tua libreria Master e resta memorizzata.
2. **Controlla il progetto.** In alto trovi il **nome**, dove **salvarlo** e la cartella dei **risultati** di WBPP. Sotto, una riga per notte: apri un’etichetta ambra per vedere che cosa manca o per scegliere. Togli la spunta a una notte per lasciarla fuori.
3. **Guarda le pose.** Clicca o trascina sulla striscia, oppure usa le frecce. `Canc` scarta una posa; se alcune sono più sfocate delle altre, un pulsante le scarta tutte.
4. **Crea progetto**, poi **Apri in PixInsight**. WBPP si apre compilato e non parte da solo: controlla **Calibration**, poi premi **Run**.

Un’altra notte sullo stesso soggetto? Trascina la sua cartella: l’app trova il progetto e aggiunge solo i file nuovi. Per tenerla separata scegli **Creane uno nuovo**, oppure cambia il nome o la destinazione.

![Una notte nuova si aggiunge al progetto](images/new-night-it.png)

I pacchetti Windows, Linux e macOS sono disponibili nella pagina [Releases](https://github.com/astropuzzo/astroproject-forge/releases/latest). Non è necessario installare .NET separatamente.

Copyright © 2026 Gianmarco Spagnoli. Software gratuito per uso personale e non commerciale.
