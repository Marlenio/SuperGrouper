# Architettura — SuperGrouper 0.1.0

## Panoramica

SuperGrouper è un'applicazione WPF per Windows 10/11 (x64) che crea riquadri
persistenti sul desktop. L'architettura segue il pattern **MVVM** (Model–View–ViewModel)
e si appoggia alle API Win32 per l'integrazione con il desktop, le hotkey globali
e le icone di sistema.

- **Linguaggio/runtime**: C# su .NET 10 (LTS), `net10.0-windows`.
- **UI**: WPF; WinForms è usato solo per `NotifyIcon` (icona di tray).
- **Persistenza**: file JSON versionati in `%APPDATA%\SuperGrouper\`.
- **Distribuzione**: eseguibile autonomo (self-contained) win-x64, senza runtime
  richiesto e senza privilegi di amministrazione.

## Layer

```
┌─────────────────────────────────────────────────────────────┐
│ Views (WPF XAML)                                            │
│   PaneWindow, PaneSettingsDialog, SettingsWindow, About...  │
├─────────────────────────────────────────────────────────────┤
│ ViewModels                                                  │
│   MainViewModel, PaneViewModelBase,                         │
│   VirtualPaneViewModel, DirectoryPaneViewModel,             │
│   PaneItemViewModel                                         │
├─────────────────────────────────────────────────────────────┤
│ Services                                                    │
│   ConfigService, Logger, LocalizationService,               │
│   DesktopHostService, MonitorService, IconCacheService,     │
│   DirectoryMonitorService, HotkeyService, TrayService,      │
│   AutoStartService, ThemeService, SingleInstanceSignal,     │
│   ShellInterop (P/Invoke)                                   │
├─────────────────────────────────────────────────────────────┤
│ Models                                                      │
│   PaneConfig, LayoutConfig, SettingsConfig, enum            │
└─────────────────────────────────────────────────────────────┘
```

## Integrazione con il desktop

`DesktopHostService` implementa l'aggancio dei riquadri al desktop:

1. Recupera la finestra `Progman` (il desktop di Explorer).
2. Invia il messaggio speciale `0x052C` con magic `0x052C0525` per far creare a
   Explorer la finestra `WorkerW` (il livello "sfondo" del desktop).
3. Individua la finestra `SHELLDLL_DefView` / `WorkerW` da usare come host.
4. Ogni finestra riquadro viene resa `WS_EX_TOOLWINDOW` (assente da taskbar e
   Alt+Tab) e posizionata nella z-order immediatamente sopra l'host
   (`SetWindowPos` con Progman/WorkerW come riferimento): sopra lo sfondo,
   dietro le finestre delle applicazioni.

> **Perché non `SetParent`**: le finestre WPF con `AllowsTransparency` sono
> "layered" e DWM non le compone come finestre figlie di Progman/WorkerW
> (resterebbero invisibili pur essendo "visibili" per Win32). La z-order
> top-level gestita ottiene lo stesso risultato visivo preservando angoli
> arrotondati e trasparenza.

Un timer di controllo (5 s) verifica che l'host sia ancora valido (ad esempio dopo
un riavvio di Explorer) e, se serve, riattiva l'integrazione. Se l'integrazione
diretta non è disponibile, i riquadri restano finestre normali (modalità di
fallback) e il comando "porta in primo piano" le mette temporaneamente in cima.

> **Nota**: non viene usato alcun DLL injection né alcuna modifica invasiva della
> shell; si usano solo messaggi e finestre standard di Windows.

## Multi-monitor e DPI

`MonitorService` elenca i monitor tramite `EnumDisplayMonitors` + `GetMonitorInfo`
e legge il DPI per monitor con `GetDpiForMonitor`. Ogni riquadro salva il proprio
`MonitorId`; al ripristino la posizione viene riconciliata con il monitor corrente
e, se il monitor non è più presente, il riquadro viene ricollocato sul monitor
primario (protezione fuori schermo).

## Persistenza e migrazioni

`ConfigService` gestisce `settings.json` e `layout.json`:

- **JSON versionato**: ogni file ha un campo `Version`; le migrazioni
  (`MigrateSettings`, `MigrateLayout`) normalizzano i dati delle versioni precedenti
  e scartano le voci malformate.
- **Salvataggio atomico**: si scrive su un file temporaneo e si sostituisce quello
  definitivo (`File.Replace`), così un crash non lascia file corrotti.
- **Backup**: prima di ogni sostituzione viene creato un backup in `backup/`, con
  rotazione (al massimo 5 copie).
- **Recupero**: se il file principale è corrotto, viene ripristinato l'ultimo backup;
  in assenza di backup si tornano ai valori predefiniti.
- **Export/Import**: copia manuale dei file di configurazione con validazione della
  versione (un file di versione più recente viene rifiutato).

## Localizzazione

`LocalizationService` carica i cataloghi `Resources/Strings/{it,en}.json` (nessuna
stringa nel codice sorgente) e espone una facade osservabile (`Loc`) usata nei
binding XAML. La lingua può essere "it", "en" o "system"; le chiavi mancanti
ricadono sull'inglese e, in ultima analisi, sulla chiave stessa.

## Icone

`IconCacheService` ottiene le icone dalle associazioni native di Windows
(`SHGetFileInfo`) con una cache LRU (512 voci) e caricamento asincrono (max 4
operazioni concorrenti), fuori dal thread dell'interfaccia.

## Directory monitorate

`DirectoryMonitorService` usa `FileSystemWatcher` (con debounce) più un timer
periodico per aggiornare i riquadri associati a directory. Gli errori (ad esempio
rete irraggiungibile) vengono gestiti senza bloccare l'interfaccia: il riquadro
segnala lo stato "non disponibile" e riprova.

## Hotkey globali

`HotkeyService` registra le hotkey con `RegisterHotKey` e le intercetta tramite
`WM_HOTKEY`. Il parser (`TryParseCombo`) valida le combinazioni e segnala i
conflitti, permettendo la modifica dalle impostazioni.

## Prestazioni

- Scansione delle directory e caricamento delle icone fuori dal thread UI.
- Aggiornamenti asincroni; niente polling ad alta frequenza.
- Cache delle icone; gestione degli handle e dei watcher con `Dispose`.
- Log con rotazione automatica; gestione centralizzata delle eccezioni.

## Estensibilità (plugin)

L'architettura a servizi con interfacce e il sistema di localizzazione centralizzato
sono progettati per consentire, in versioni future, l'aggiunta di plugin e nuove
tipologie di riquadro, senza modifiche invasive ai layer esistenti.