# Manuale utente — SuperGrouper 0.1.0

## Introduzione

SuperGrouper organizza il desktop in **riquadri** persistenti. I riquadri vivono sul
desktop (dietro le finestre, sopra lo sfondo) e non appaiono nella barra delle
applicazioni. Win+D li nasconde temporaneamente: per farli riapparire usare
"Mostra tutti i riquadri" dal tray o la hotkey dedicata.

Esistono due tipologie di riquadro:

- **Riquadro virtuale**: contiene *riferimenti* a file, cartelle, collegamenti e
  URL. I file originali non vengono mai duplicati, spostati o cancellati; la stessa
  risorsa può comparire in più riquadri.
- **Riquadro associato a directory**: mostra il *contenuto reale* di una directory
  (locale, di rete, UNC o cloud). Si aggiorna automaticamente quando cambiano i
  file.

> **Importante**: eliminare un riquadro o un riferimento non elimina mai i file
> originali. In questa versione non è prevista alcuna cancellazione definitiva.

## Creare un riquadro

1. Fare clic con il tasto destro sull'icona di SuperGrouper nella barra di sistema
   (vicino all'orologio).
2. Scegliere **Nuovo riquadro virtuale** oppure **Nuovo riquadro da directory**.
3. Per un riquadro da directory, selezionare la cartella desiderata.

Il nuovo riquadro appare sul desktop.

## Gestire i riquadri

- **Spostare**: trascinare la barra titolo.
- **Ridimensionare**: trascinare l'angolo in basso a destra.
- **Rinomina / Duplica / Elimina / Blocca**: menu contestuale (tasto destro sulla
  barra titolo).
- **Blocca**: impedisce spostamento e ridimensionamento accidentali.

## Aggiungere contenuti a un riquadro virtuale

- Trascinare file, cartelle, collegamenti o URL dal desktop (o da Explorer) dentro
  il riquadro.
- **Riordinare** le icone al loro interno: trascinare un'icona e rilasciarla su
  un'altra la sposta in quella posizione; il riquadro virtuale passa così
  all'ordinamento manuale (la scelta resta salvata).
- Doppio clic su un elemento: lo apre con il comportamento standard di Windows.

## Cancellare le icone dentro un riquadro

Tasto destro su un'icona e scegliere **Elimina** (oppure selezionare l'icona e
premere il tasto **Canc**). In entrambi i casi viene richiesta una conferma:

- nei **riquadri virtuali** viene rimosso solo il riferimento dal riquadro: il
  file originale non viene mai toccato;
- nei **riquadri associati a directory** l'elemento viene spostato nel
  **Cestino** (quindi recuperabile): nella 0.1.0 SuperGrouper non esegue
  cancellazioni definitive di file.

## Riquadri associati a directory

- La barra di navigazione consente di tornare indietro, avanti, nella cartella
  superiore e di aprire la cartella in Explorer.
- Il contenuto si aggiorna da solo; è disponibile anche un aggiornamento manuale
  dal menu contestuale.
- Se la directory è su una rete non raggiungibile, il riquadro segnala che non è
  disponibile e riprova senza bloccarsi.

## Vista e ordinamento

Dal menu contestuale del riquadro è possibile:

- cambiare la **vista**: icone piccole, medie, grandi o elenco. La selezione è
  esclusiva: è attiva una sola dimensione per volta;
- **ordinare** per nome, tipo, data, dimensione o manualmente, in ordine crescente
  o decrescente;
- usare la **ricerca** per filtrare gli elementi visibili.

## Personalizzare un riquadro

Dal menu contestuale → **Personalizza**:

- colori di sfondo, titolo e bordo: oltre al codice esadecimale, sotto ogni campo
  è disponibile una **palette** di campioni cliccabili per scegliere la tonalità
  con il mouse;
- trasparenza dello sfondo, con **anteprima in tempo reale** sul riquadro mentre
  si muove il cursore;
- dimensione delle icone e dei caratteri;
- angoli arrotondati, bordi, mostra/nascondi i nomi dei file.

Le modifiche sono anticipate sul riquadro mentre si lavora nel dialogo; **OK** le
conferma e le salva, **Annulla** (o Esc) le scarta ripristinando i valori precedenti.

## Riquadri richiudibili

Un riquadro può essere compresso e espanso di nuovo:

- **a clic** sulla barra titolo, oppure
- **al passaggio del mouse** (hover), con auto-chiusura all'uscita.

Quando è chiuso, il riquadro si trasforma in un'icona con il **baule chiuso**
(la stessa dell'applicazione): un clic la riapre, trascinando lo si sposta.
Sotto l'icona compare il **nome del riquadro**, per riconoscere il contenuto.

I ritardi di espansione/chiusura sono configurabili.

## Impostazioni generali

Dal menu dell'icona di sistema → **Impostazioni**:

- **Lingua**: italiano, inglese o lingua di sistema.
- **Tema**: chiaro, scuro o automatico.
- **Snap**: aggancio tra riquadri durante lo spostamento.
- **Hotkey**: scorciatoie globali per mostra/nascondi e porta in primo piano.
- **Avvio automatico**: avvia SuperGrouper all'accesso di Windows.
- **Aggiornamento directory**: intervallo dell'aggiornamento periodico.
- **Esporta / Importa configurazione**: salva o ripristina la configurazione.

## Hotkey globali

- **Mostra/nascondi tutti i riquadri** (predefinito `Ctrl+Alt+G`).
- **Porta in primo piano** (predefinito `Ctrl+Alt+F`).

Le combinazioni sono personalizzabili dalle impostazioni; se una combinazione è
non valida o in conflitto, l'app avvisa e permette di modificarla.

## Icona di sistema (tray)

Il menu dell'icona di sistema contiene: crea riquadro (virtuale/directory),
mostra/nascondi tutti, blocca/sblocca tutti, impostazioni, esporta/importa
configurazione, informazioni ed esci. Chiudere la finestra delle impostazioni non
termina l'applicazione.

## Dove sono salvati i dati

`%APPDATA%\SuperGrouper\`:

- `settings.json` — impostazioni generali;
- `layout.json` — elenco e stato dei riquadri;
- `debug.log` — log (con rotazione);
- `backup\` — backup automatici degli ultimi 5 salvataggi.

## Risoluzione dei problemi

- **I riquadri non sono più sul desktop**: riavviare SuperGrouper dall'icona di
  sistema; l'integrazione con il desktop viene ripristinata al riavvio di Explorer.
- **Un riquadro da directory risulta "non disponibile"**: la directory (forse di
  rete) non è raggiungibile; il riquadro riprova automaticamente.
- **Configurazione da ripristinare**: usare **Importa configurazione** dal menu
  dell'icona di sistema, selezionando una cartella di export precedente.