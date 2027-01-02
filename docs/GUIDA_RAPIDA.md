# Guida rapida

AstroProject Forge prepara un progetto per PixInsight WeightedBatchPreprocessing senza modificare i file originali.

1. **Trascina la cartella della notte** sulla finestra. Light e Flat insieme vanno bene, e anche più soggetti. Una cartella che contiene solo Master Dark e Bias diventa la tua libreria Master e resta memorizzata.
2. **Guarda le notti.** Ogni anello è una notte. Passaci sopra per leggere quando hai ripreso e che cosa la calibra; cliccala per vedere i suoi file e lasciarne fuori qualcuno. In ambra c’è ciò che aspetta una risposta: clicca lì per vedere che cosa manca o per scegliere.
3. **Controlla il nome**, dove **salvare** il progetto e la cartella dei **risultati** di WBPP, in basso.
4. **Crea progetto**, poi **Apri in PixInsight**. WBPP si apre compilato e non parte da solo: controlla **Calibration**, poi premi **Run**.

Un’altra notte sullo stesso soggetto? Trascina la sua cartella: l’app trova il progetto e aggiunge solo i file nuovi. Per tenerla separata scegli **Creane uno nuovo**, oppure cambia il nome o la destinazione.

Nella cartella ci sono più soggetti? In alto trovi un pulsante per ognuno, oppure **Altri N soggetti** quando sono molti: l’elenco mostra le ore di ciascuno per filtro. Sono progetti separati; **Tutti insieme** ne fa uno solo.

Clicca il campo inquadrato, in alto a sinistra, per correggere camera, telescopio, riduttore o pixel. Clicca il nome di un filtro per dire quale filtro è davvero. In una notte aperta ogni voce si può cambiare: filtro, gain, offset, temperatura e notte. **Elenco** mostra lo stesso progetto come cartelle, sessioni e file; **Cartelle** dice da dove arrivano i file, e ne aggiunge o ne toglie. In **Impostazioni** trovi la lingua, le animazioni, l’ora in cui cambia la notte, i valori da usare quando un file non li dice, lo spazio da lasciare libero sul disco e gli aggiornamenti, che si scaricano da soli e si installano quando lo chiedi tu.

Nel progetto trovi anche l’icona `.xpsm` e lo script `.js`, per aprire WBPP a mano. L’apertura diretta richiede PixInsight 1.9.4 o successivo nel percorso d’installazione standard.

## La notte

Gli scatti dopo mezzanotte restano con la sera precedente: con il valore consigliato, `12`, quelli del 24 giugno alle 22:30 e del 25 giugno alle 03:10 sono la stessa notte. L’ora si cambia in **Impostazioni**.

## Quando manca una calibrazione

Clicca il posto in ambra, oppure **Mostra** in basso. L’app dice che cosa serve, elenca i file più vicini che hai e in che cosa sono diversi, per esempio “gain 0, serve 100”. Da lì puoi:

- scegliere, se più di uno va bene;
- usare dei Flat segnati con un altro filtro, o senza filtro, quando hai solo dimenticato di cambiare il nome;
- **Correggi**, se il dato nel file è sbagliato o assente: il file non viene toccato;
- lasciare fuori la posa, per esempio quella fatta con il sensore ancora caldo.

**Libreria Master**, in alto, mostra i Dark che hai per esposizione e temperatura: cerchiati quelli che il progetto usa, tratteggiati quelli da riprendere.

## Quando un file e la sua cartella non vanno d’accordo

Con i filtri cambiati a mano capita che il file dica HOO e tu lo abbia messo nella cartella SIOIII. L’app lo chiede in basso, con le due risposte pronte, e mentre leggi la domanda accende le pose di cui parla.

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
