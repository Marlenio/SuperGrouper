# Test — SuperGrouper 0.1.0

## Test automatici

I componenti verificabili senza interfaccia grafica sono coperti da test
automatici **xunit** nel progetto `tests/SuperGrouper.Tests`.

Esecuzione:

```powershell
dotnet test SuperGrouper.slnx
```

Esito dell'ultima esecuzione: **63 test superati, 0 falliti, 0 ignorati**
(conteggio per caso di test, incluse le varianti delle `[Theory]`).

I test non usano parallelizzazione (lo stato di `ConfigService` è condiviso) e
ogni test che tocca la configurazione o i file usa cartelle temporali dedicate.

### Copertura per area

| Area | Classe di test | Cosa verifica |
|------|----------------|---------------|
| Persistenza | `ConfigServiceTests` (12) | Round-trip settings/layout; recupero da file corrotto (con e senza backup); file vuoto; rotazione backup (max 5); migrazione (rimozione riquadri malformati, normalizzazione versione); export/import con validazione (JSON corrotto, versione più recente, cartella vuota); salvataggio atomico senza file temporanei residui |
| Ordinamento e filtro | `PaneSorterTests` (10) | Ordinamento per nome/tipo/data/dimensione/manuale, crescente e decrescente; immutabilità della raccolta originale; filtro per nome o percorso, case-insensitive, query vuota |
| Hotkey | `HotkeyParseTests` (17 casi) | Parser combinazioni valide (lettere, cifre, F1–F12, Space, Tab, modificatori combinati, maiuscole/minuscole, spazi); combinazioni non valide (senza modificatore, tasto sconosciuto, vuoto) |
| Elementi riquadro | `PaneItemTests` (17 casi) | Formattazione dimensioni leggibili (B/KB/MB/GB, cultura del sistema); verifica esistenza riferimenti (file, directory, mancante) **senza mai modificare i file originali**; riconoscimento URL; nome ed estensione; dimensione icone per modalità di vista; indipendenza della copia di configurazione |
| Localizzazione | `LocalizationTests` (7) | Caricamento cataloghi IT/EN; cambio lingua; lingua di sistema; fallback a inglese per lingua sconosciuta; chiave sconosciuta → restituisce la chiave; parità delle chiavi tra i due cataloghi |

### Riferimento ai criteri della specifica (§19)

I criteri verificabili automaticamente coperti da questi test:

1. Salvataggio/caricamento configurazione (round-trip) ✔
2. Recupero da file corrotti ✔
3. Backup e rotazione ✔
4. Migrazione versioni ✔
5. Export/import con validazione ✔
6. Salvataggio atomico ✔
7. Ordinamento (tutti i campi, entrambe le direzioni) ✔
8. Filtro/ricerca ✔
9. Parser hotkey (valide e non valide) ✔
10. Verifica esistenza riferimenti senza toccare i file ✔
11. Formattazione dimensioni ✔
12. Riconoscimento URL ✔
13. Mappatura modalità di vista → dimensione icone ✔
14. Localizzazione (cataloghi, fallback, parità chiavi) ✔
15. Indipendenza della duplicazione configurazione ✔
16. Nessuna cancellazione definitiva nei percorsi testati ✔

## Test manuali (non automatizzabili in questo ambiente)

L'ambiente di sviluppo non consente la verifica grafica completa (interazione con
il desktop, tray, hotkey globali, multi-monitor). I seguenti punti richiedono
verifica manuale su Windows 10/11 e sono accompagnati dalla procedura:

| # | Funzionalità | Procedura manuale |
|---|--------------|-------------------|
| 1 | Integrazione desktop | Avviare l'app: i riquadri devono stare sul desktop, dietro le finestre, assenti da taskbar/Alt+Tab; Win+D li nasconde temporaneamente e "Mostra tutti i riquadri" (tray o hotkey) li ripristina |
| 2 | Fallback integrazione | Verificare il log (`%APPDATA%\SuperGrouper\debug.log`): in assenza di host desktop l'app deve dichiarare la modalità alternativa e i riquadri restano finestre normali |
| 3 | Riavvio Explorer | Riavviare `explorer.exe`: l'integrazione deve ripristinarsi da sola (controllo periodico) |
| 4 | Drag & drop | Trascinare file/cartelle/collegamenti/URL in un riquadro virtuale; doppio clic: apertura con comportamento standard |
| 5 | Riquadro directory | Creare un riquadro su una cartella; modificare la cartella da Explorer: il riquadro si aggiorna; testare percorso UNC irraggiungibile → stato "non disponibile" senza blocco |
| 6 | Navigazione | Indietro/Avanti/Su/percorso/"Apri in Explorer" |
| 7 | Vista e ordinamento | Cambiare vista (icone piccole/medie/grandi/elenco) e ordinamento; la selezione è esclusiva (una sola voce attiva per volta); verifica ricerca filtrante |
| 8 | Personalizzazione | Colori (codice esadecimale e palette cliccabile), trasparenza con anteprima in tempo reale, icone, caratteri, angoli, bordi, nomi; OK salva, Annulla ripristina; verifica persistenza dopo riavvio |
| 9 | Riquadri richiudibili | Modalità clic e hover, auto-chiusura, ritardi configurabili |
| 10 | Multi-monitor | Spostare riquadri tra monitor, DPI misti, disconnettere un monitor → ricollocazione; cambio risoluzione |
| 11 | Tray | Tutte le voci del menu; chiusura finestra impostazioni non termina l'app |
| 12 | Hotkey globali | Mostra/nascondi e porta in primo piano; conflitti → avviso e modifica |
| 13 | Avvio automatico | Attivare dalle impostazioni, verificare HKCU Run, riavviare la sessione |
| 14 | Istanza singola | Avviare una seconda istanza: deve attivarsi l'istanza esistente (segnale mostra/ripristino) |
| 15 | Temi | Chiaro/scuro/auto con cambio tema di sistema |
| 16 | Lingue | IT/EN/system; verifica che nessuna stringa sia nel codice (cataloghi JSON) |
| 17 | Riordino interno | In un riquadro virtuale trascinare un'icona su un'altra: la posizione cambia e resta dopo il riavvio (passaggio automatico all'ordinamento manuale); nei riquadri da directory il riordino non è attivo |
| 18 | Icona baule chiuso | L'EXE e l'icona del tray mostrano il baule chiuso; un riquadro chiuso si trasforma nell'icona del baule con il nome sotto (un clic la riapre, trascinando lo si sposta; dopo il riavvio le dimensioni del riquadro sono quelle salvate) |
| 19 | Cancellazione icone | Tasto destro su un'icona → "Elimina" (o tasto Canc con icona selezionata): conferma richiesta; nel riquadro virtuale viene rimosso solo il riferimento (il file resta sul disco); nel riquadro da directory l'elemento finisce nel Cestino (recuperabile) |

> **Nota di onestà**: al momento della pubblicazione della 0.1.0 sono stati
> eseguiti con esito positivo la build, i 63 test automatici e uno smoke test
> dell'eseguibile (avvio, integrazione desktop attiva nel log, terminazione
> pulita). I test manuali della tabella sopra **non** sono stati tutti eseguiti
> in ambiente automatizzato e restano da verificare su macchina Windows con
> desktop interattivo.