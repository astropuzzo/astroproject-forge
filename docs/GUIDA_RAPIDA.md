# Guida rapida

AstroProject Forge prepara un progetto per PixInsight WeightedBatchPreprocessing senza modificare i file originali.

1. **Trascina la cartella della notte** sulla finestra. Light e Flat insieme vanno bene. Una cartella che contiene solo Master Dark e Bias diventa la tua libreria Master e resta memorizzata.
2. **Controlla il progetto.** In alto trovi il **nome**, dove **salvarlo** e la cartella dei **risultati** di WBPP. Sotto, una riga per notte: apri un’etichetta ambra per vedere che cosa manca o per scegliere. Togli la spunta a una notte per lasciarla fuori.
3. **Guarda le pose.** Clicca o trascina sulla striscia, oppure usa le frecce. `Canc` scarta una posa; se alcune sono più sfocate delle altre, un pulsante le scarta tutte.
4. **Crea progetto**, poi **Apri in PixInsight**. WBPP si apre compilato e non parte da solo: controlla **Calibration**, poi premi **Run**.

Un’altra notte sullo stesso soggetto? Trascina la sua cartella: l’app trova il progetto e aggiunge solo i file nuovi. Per tenerla separata scegli **Creane uno nuovo**, oppure cambia il nome o la destinazione.

Clicca la riga della camera sopra la foto per correggere camera, telescopio, riduttore o pixel. Clicca il nome di un filtro per dire quale filtro è davvero. **Correggi dati** cambia gain, offset, temperatura, filtro e notte della riga selezionata. In **Impostazioni** trovi la lingua, l’ora in cui cambia la notte, i valori da usare quando un file non li dice e lo spazio da lasciare libero sul disco.

Nel progetto trovi anche l’icona `.xpsm` e lo script `.js`, per aprire WBPP a mano. L’apertura diretta richiede PixInsight 1.9.4 o successivo nel percorso d’installazione standard.

## La notte

Gli scatti dopo mezzanotte restano con la sera precedente: con il valore consigliato, `12`, quelli del 24 giugno alle 22:30 e del 25 giugno alle 03:10 sono la stessa notte. L’ora si cambia in **Impostazioni**.

## Quando manca una calibrazione

Apri l’etichetta ambra. L’app elenca i file che hai e dice in che cosa sono diversi, per esempio “gain 0, serve 100”. Se il dato nel file è sbagliato o assente, **Correggi** lo sistema senza toccare il file.

## Prima di premere Run

In WBPP controlla in **Calibration** che ogni gruppo di Light abbia i Flat, il Dark e il Bias giusti.

## Installazione su macOS

Scarica `osx-arm64.dmg` per Apple Silicon oppure `osx-x64.dmg` per Mac Intel. Apri il
DMG e trascina l’app in **Applicazioni**. Le build gratuite non sono notarizzate:
al primo avvio macOS può bloccarle. Vai in **Impostazioni di Sistema → Privacy e
Sicurezza**, trova il messaggio relativo ad AstroProject Forge, seleziona **Apri
comunque** e conferma. Non disattivare Gatekeeper globalmente.

## Serve aiuto?

Per un errore usa **Impostazioni → Segnala un problema**. **Apri il registro** mostra la cartella con il registro dell’app.
