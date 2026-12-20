# Changelog

Tutte le modifiche notevoli a questo progetto sono documentate in questo file.

## [0.1.0] - 2026-06-21

Prima versione pubblica di SuperGrouper.

### Aggiunto

- Riquadri desktop persistenti con integrazione nativa (Progman/WorkerW) e
  modalità di fallback; assenti da taskbar e Alt+Tab; funzionanti con Win+D.
- Riquadri **virtuali** (solo riferimenti, mai duplicazione/spostamento file) e
  **associati a directory** (contenuto reale locale/rete/UNC/cloud con
  aggiornamento automatico via FileSystemWatcher, periodico e manuale).
- Creazione, rinomina, eliminazione, duplicazione, spostamento, ridimensionamento
  e blocco dei riquadri; barra titolo, menu contestuale, scrollbar, snap opzionale.
- Drag & drop di file, cartelle, collegamenti e URL; apertura con il comportamento
  standard di Windows; navigazione in avanti/indietro/su e "Apri in Explorer".
- Cancellazione delle icone dentro i riquadri (tasto destro o tasto Canc): nei
  riquadri virtuali rimuove solo il riferimento, nei riquadri da directory sposta
  l'elemento nel Cestino. Sempre con conferma; nessuna cancellazione definitiva.
- Viste a icone (piccole/medie/grandi) e elenco; ordinamento per nome, tipo, data,
  dimensione e manuale; ricerca filtrante.
- Personalizzazione per riquadro (colori, trasparenza, icone, caratteri, angoli,
  bordi, nomi) e temi chiaro/scuro/auto.
- Riquadri richiudibili (compatti) con espansione a clic o hover e ritardi
  configurabili.
- Supporto multi-monitor con DPI per monitor, ripristino posizione e protezione
  fuori schermo.
- Icona di sistema (tray) con menu completo.
- Icona dell'applicazione (EXE) e dei riquadri chiusi: baule chiuso
  (campioncino Twemoji 🧰, CC-BY 4.0); il tray usa la stessa icona.
  Un riquadro chiuso si trasforma nell'icona del baule: un clic la riapre,
  trascinando lo si sposta. Sotto l'icona compare il nome del riquadro,
  per riconoscere il contenuto a colpo d'occhio.
- Riordino manuale delle icone dentro il riquadro con drag & drop
  (trascinando un'icona su un'altra il riquadro virtuale passa
  all'ordinamento manuale).
- Due hotkey globali personalizzabili (mostra/nascondi; porta in primo piano).
- Persistenza JSON versionata con migrazioni, salvataggio atomico, backup
  automatici ed export/import della configurazione.
- Avvio automatico (HKCU Run) e istanza singola per utente.
- Interfaccia in italiano e inglese con sistema di localizzazione centralizzato.
- Test automatici (xunit) per i componenti verificabili senza GUI.
- Log con rotazione automatica; gestione centralizzata delle eccezioni.

### Corretto

- Riquadri visibili sul desktop: aggancio via z-order sopra la finestra host
  invece di `SetParent` (le finestre trasparenti non vengono composte come
  figlie di Progman/WorkerW). Win+D li nasconde temporaneamente; il ripristino
  avviene con "Mostra tutti i riquadri" o con l'apposita hotkey.
- Messaggio "riquadro vuoto" sovrapposto nei riquadri virtuali (binding a una
  proprietà assente nel view model).
- Pulsante OK della finestra di personalizzazione che non rispondeva
  (eccezione nel parsing del colore di sfondo con canale alfa).
- Opacità dello sfondo ora applicata in anteprima in tempo reale sul riquadro;
  annullando il dialogo i valori originali vengono ripristinati.
- Palette di campioni colore cliccabile sotto ogni campo colore della
  personalizzazione.
- Selezione esclusiva nella modalità di vista e nel campo di ordinamento
  (una sola voce attiva per volta nel menu contestuale).
- Un riquadro salvato chiuso ora parte correttamente come icona del baule:
  in precedenza il contenuto restava visibile dentro l'icona (la freccia
  della scrollbar appariva come riquadro bianco) e bloccava i clic per la
  riapertura.
- Le dimensioni salvate di un riquadro non vengono più sovrascritte con
  quelle dell'icona chiusa (56 px) durante il salvataggio del layout; il
  salvataggio non si ri-innesca più da solo.
- L'icona del baule chiuso ora scompare davvero quando il riquadro è
  aperto: il converter di visibilità restituisva un bool per una
  proprietà di tipo Visibility, il binding falliva e l'icona restava
  sopra il contenuto, bloccando anche i clic sul pulsante di chiusura.

### Sicurezza

- L'eliminazione di un riquadro o di un riferimento non tocca mai i file originali.
- Nessuna cancellazione definitiva dei file in questa versione.
- Nessuna telemetria, nessuna connessione automatica, nessun download non autorizzato.

### Esclusi da questa versione (pianificati per versioni future)

- Regole automatiche di organizzazione, schede multiple, riquadri dinamici,
  profili multipli, avvio di gruppi di app, protezione con autenticazione,
  sincronizzazione tra PC, auto-aggiornamento, gestione enterprise, plugin.