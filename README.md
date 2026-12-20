# SuperGrouper

[![License](https://img.shields.io/badge/License-Apache_2.0-blue.svg)](LICENSE)
![AI Assisted](https://img.shields.io/badge/Development-AI_Assisted-purple)

**Versione 0.1.0** — Organizzatore del desktop a riquadri per Windows.

SuperGrouper permette di organizzare il desktop in riquadri persistenti che vivono
sul desktop stesso (dietro le finestre, sopra lo sfondo), contenenti riferimenti a
file, cartelle, collegamenti e URL, oppure il contenuto reale di una directory
(locale, di rete, UNC o cloud sincronizzato).

---

## Caratteristiche (0.1.0)

- **Due tipologie di riquadro**
  - *Virtuale*: contiene solo riferimenti ai contenuti; i file originali non
    vengono mai duplicati, spostati o cancellati. La stessa risorsa può comparire
    in più riquadri.
  - *Associato a directory*: mostra il contenuto reale di una directory locale, di
    rete, UNC o cloud, con aggiornamento automatico (FileSystemWatcher +
    aggiornamento periodico + manuale). Non si blocca se la rete non è raggiungibile.
- **Integrazione con il desktop**: i riquadri sono finestre figlie del desktop
  (Progman/WorkerW), assenti da taskbar e Alt+Tab, utilizzabili con Win+D.
  Modalità alternativa di fallback se l'integrazione diretta non è disponibile.
- **Gestione riquadri**: crea, rinomina, elimina, duplica, sposta, ridimensiona,
  blocca; barra titolo, menu contestuale, scrollbar, snap opzionale.
- **Drag & drop**: file, cartelle, collegamenti, URL. Doppio clic apre con il
  comportamento standard di Windows.
- **Riordino interno**: trascinando un'icona su un'altra si sposta nella nuova
  posizione (i riquadri virtuali passano all'ordinamento manuale).
- **Navigazione** nei riquadri directory: Indietro/Avanti/Su, percorso,
  "Apri in Explorer".
- **Vista**: icone piccole/medie/grandi/elenco; ordinamento per nome, tipo, data,
  dimensione o manuale (crescente/decrescente); ricerca filtrante.
- **Personalizzazione per riquadro**: colori, trasparenza, dimensione icone e
  caratteri, angoli arrotondati, mostra/nascondi nomi e bordi. Temi chiaro/scuro/auto.
- **Riquadri richiudibili**: modalità compatta (solo barra titolo), espansione con
  clic o hover, auto-chiusura all'uscita del mouse, ritardi configurabili.
- **Multi-monitor**: rilevamento, DPI per monitor, monitor associato salvato,
  ricollocazione se il monitor viene disconnesso, protezione fuori schermo.
- **Icona di sistema (tray)** con menu completo.
- **Hotkey globali** personalizzabili (mostra/nascondi tutti; porta in primo piano).
- **Persistenza** in `%APPDATA%\SuperGrouper\` con JSON versionato, migrazioni,
  salvataggio atomico, backup automatici ed export/import.
- **Avvio automatico** (HKCU Run, senza privilegi di amministrazione) e
  **istanza singola** per utente.
- **Interfaccia in italiano e inglese**, selezionabile dalle impostazioni.
- **Nessuna telemetria**, nessuna connessione automatica, nessun download non
  autorizzato. L'eliminazione di un riquadro o di un riferimento non tocca mai i
  file originali; nella 0.1.0 non è prevista alcuna cancellazione definitiva.

## Requisiti

- Windows 10 o Windows 11 (x64).
- Nessun privilegio di amministrazione necessario.

Sono disponibili due varianti di distribuzione:

| Variante | Archivio | Runtime |
|----------|----------|---------|
| Self-contained | `SuperGrouper_0.1.0_Windows_x64.zip` (~67 MB) | Nessuno: il runtime .NET 10 è incluso |
| Senza runtime | `SuperGrouper_0.1.0_Windows_x64_no_runtime.zip` (~0,2 MB) | Richiede il [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (x64) |

## Installazione

1. Estrarre lo zip della variante desiderata in una cartella a scelta.
2. Avviare `SuperGrouper.exe`.

Con la variante *senza runtime*, se il .NET 10 Desktop Runtime non è installato,
Windows mostra un messaggio con il link per scaricarlo.

## Avvio da sorgenti

Requisiti: [SDK .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
# Compilazione
dotnet build SuperGrouper.slnx -c Release

# Test automatici
dotnet test SuperGrouper.slnx

# Pubblicazione: zip self-contained, zip senza runtime e zip dei sorgenti
.\publish.ps1
```

## Struttura del progetto

```
SuperGrouper/
├── SuperGrouper.slnx            # Solution (formato .slnx, .NET 10)
├── publish.ps1                  # Script di pubblicazione win-x64 (self-contained, senza runtime, sorgenti)
├── src/SuperGrouper/            # Applicazione WPF (MVVM)
│   ├── Models/                  # Modelli di configurazione ed enum
│   ├── Services/                # Integrazione desktop, config, icone, hotkey, ecc.
│   ├── ViewModels/              # ViewModel (MVVM)
│   ├── Views/                   # Finestre WPF
│   └── Resources/Strings/       # Cataloghi localizzazione IT/EN (JSON)
├── tests/SuperGrouper.Tests/    # Test automatici (xunit)
└── docs/                        # Architettura, manuale, test, limitazioni
```

## Dati dell'applicazione

I dati sono salvati in `%APPDATA%\SuperGrouper\`:

| File | Contenuto |
|------|-----------|
| `settings.json` | Impostazioni generali (versionato) |
| `layout.json` | Elenco e stato dei riquadri (versionato) |
| `debug.log` | Log con rotazione automatica |
| `backup/` | Backup automatici degli ultimi 5 salvataggi |

## Documentazione

- [Architettura](docs/architettura.md)
- [Manuale utente](docs/manuale-utente.md)
- [Test](docs/test.md)
- [Limitazioni note](docs/limitazioni.md)
- [Changelog](CHANGELOG.md)

## Asset di terze parti

- L'icona "baule chiuso" (EXE e icona di sistema) deriva da
  [Twemoji](https://github.com/twitter/twemoji) (🧰 toolbox, U+1F9F0), © Twitter,
  Inc. e contributori, distribuita con licenza
  [CC-BY 4.0](https://creativecommons.org/licenses/by/4.0/).

## AI-Assisted Development

SuperGrouper was developed with the assistance of Artificial Intelligence (AI).

AI tools were used to support software design, source code generation, debugging, and documentation.

## Licenza

Apache License 2.0 — vedere [LICENSE](LICENSE).