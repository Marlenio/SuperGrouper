# Limitazioni note — SuperGrouper 0.1.0

## Integrazione con il desktop

- L'integrazione diretta (riquadri posizionati sul layer del desktop, sopra
  Progman/WorkerW) dipende dal comportamento di `explorer.exe`: dopo un riavvio
  della shell il ripristino è automatico ma può richiedere alcuni secondi
  (controllo periodico ogni 5 s).
- I riquadri sono finestre top-level (necessario per la trasparenza): Win+D li
  nasconde temporaneamente. Per riapparire usare "Mostra tutti i riquadri" dal
  tray, la hotkey "Mostra/nascondi tutti i riquadri" o "Porta i riquadri in
  primo piano".
- In presenza di shell di terze parti o configurazioni non standard, l'integrazione
  potrebbe non essere disponibile: l'app passa alla **modalità alternativa**
  (finestre normali, con comando "porta in primo piano"). Non è usato alcun DLL
  injection né alcuna modifica invasiva della shell.
- Alcuni applicativi a schermo intero (giochi, video) possono nascondere temporaneamente
  i riquadri: è il comportamento atteso dei desktop "virtuali".

## Riquadri associati a directory

- Il monitoraggio usa `FileSystemWatcher` senza sottocartelle: le modifiche alle
  sottocartelle non innescano aggiornamenti (è disponibile l'aggiornamento
  periodico e manuale).
- Directory di rete irraggiungibili: il riquadro segnala "non disponibile" e
  riproga; non c'è coda offline dei contenuti.
- Directory cloud sincronizzate (es. OneDrive): i file "solo online" possono
  richiedere il download prima di essere elencati con dimensione reale.

## Interfaccia

- Nella 0.1.0 non sono presenti: regole automatiche di organizzazione, schede
  multiple, riquadri dinamici, profili multipli, avvio di gruppi di app,
  protezione con autenticazione, sincronizzazione tra PC, auto-aggiornamento,
  gestione enterprise e plugin (l'architettura è però predisposta a supportarli).
- La ricerca filtra gli elementi visibili del riquadro; non è una ricerca
  full-text nei contenuti dei file.
- Le icone usano le associazioni native di Windows con cache: icone personalizzate
  non registrate potrebbero non apparire.

## Hotkey

- Le hotkey globali sono registrate a livello di sistema: eventuali conflitti con
  altre applicazioni vengono segnalati e la combinazione può essere modificata
  dalle impostazioni, ma non c'è risoluzione automatica dei conflitti.

## Piattaforma

- Solo Windows 10/11 x64. Nessun supporto per ARM in questa versione.
- Richiede .NET 10 per lo sviluppo; l'eseguibile pubblicato è autonomo.

## Dati e sicurezza

- L'eliminazione di un riquadro o di un riferimento non tocca mai i file originali;
  nella 0.1.0 **non esiste** alcun cestino interno né cancellazione definitiva:
  è una scelta di sicurezza, non un'omissione.
- I backup della configurazione sono limitati agli ultimi 5 salvataggi.
- Il log (`debug.log`) non contiene contenuti riservati dei file dell'utente;
  registra solo eventi tecnici dell'applicazione.