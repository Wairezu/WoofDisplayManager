# WoofDisplayHub

Applicazione desktop nativa Windows 10/11 (`.NET 8`, WPF Fluent UI, SkiaSharp) ultra-leggera per gestire in modo unificato:

1. **Display LCD USB 2.4" (320×240)** del dissipatore **Thermalright Frozen Warframe 360 Black ARGB** (controller ALi Corp `VID: 0x0402`, `PID: 0x3922`) tramite **SCSI Pass-Through Direct** (`IOCTL_SCSI_PASS_THROUGH_DIRECT`, zero driver Zadig/WinUSB).
2. **Monitoraggio Hardware & FPS live in-game** via `LibreHardwareMonitorLib` (solo moduli CPU/GPU/RAM/Motherboard/Controller, intervallo configurabile `500 / 1000 / 2000 ms`) ed eventi Windows **ETW DXGI/D3D9** (anti-cheat safe per Vanguard, EAC, BattlEye) con fallback opzionale **RTSS Shared Memory v2** (MSI Afterburner).
3. **Curve PWM Ventole** per schede madri (ottimizzato per **ASUS TUF GAMING X670E-PLUS**) con editor grafico interattivo, isteresi asimmetrica, smoothing esponenziale, soglia d'emergenza (default `85 °C → 100%`) e **ripristino automatico del controllo BIOS** alla chiusura o sospensione.
4. **LED ARGB** (scheda madre, RAM, ventole) tramite client TCP nativo **OpenRGB SDK** (`127.0.0.1:6742`), con effetti base + **Reattivo Temperatura** e **Spotify / SMTC Music Sync**.
5. **7 Temi Live + Localizzazione ITA/ENG**: tema predefinito **Lemon & Viola** (`#120E1B` / `#F4F738` / `#9D4EDD`), più *Scuro*, *Chiaro*, *Sistema (Windows)*, *AMOLED*, *Midnight* e *Woof Cyber*, con cambio tema e lingua istantaneo a runtime senza riavvio.

---

## Architettura della Solution

```text
WoofDisplayManager.sln
├── src/
│   ├── WoofDisplayManager.Core/      # Modelli, ConfigService JSON (+ migrazione automatica),
│   │                                 # driver SCSI 0402:3922, motore SkiaSharp (3 modalità × 2 stili + GIF),
│   │                                 # Hardware/FPS/SMTC/Weather/Fans/OpenRGB/StartupTask/ThemePaletteResolver
│   └── WoofDisplayManager.App/       # UI WPF Fluent (WPF-UI), Asset icona WoofDisplayHub,
│                                     # LocalizationService (IT/EN), ThemeService (7 temi), System Tray,
│                                     # Anteprima live 320×240, Grafico interattivo curve ventole
└── tests/
    └── WoofDisplayManager.Tests/     # Unit test xUnit (CDB SCSI, ABI struct, RGB565, rotazione/GRAM,
                                      # Auto-Switch, Renderer, Curve Ventole, OpenRGB, Temi, Lingue, Migrazione)
```

---

## Requisiti

- **Sistema Operativo**: Windows 10 (build 19041+) o Windows 11 (x64)
- **SDK (per compilare da sorgente)**: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- **Privilegi**: Amministratore (richiesti per `IOCTL_SCSI_PASS_THROUGH_DIRECT` su dispositivo SCSI, sensori/SuperIO di LibreHardwareMonitor e sessione ETW DXGI). L'opzione *Avvia con Windows* crea l'attività `WoofDisplayHub_AutoStart` nel **Task Scheduler** con `RunLevel=HighestAvailable` per avviarsi ridotta a icona senza popup UAC.
- **Opzionale (ARGB)**: [OpenRGB](https://openrgb.org/) avviato con **SDK Server** attivo su `127.0.0.1:6742` (`OpenRGB --server`).

---

## Build, Test e Avvio

```powershell
# 1. Ripristina dipendenze e compila in Release
dotnet build WoofDisplayManager.sln -c Release

# 2. Esegui tutti gli unit test
dotnet test tests/WoofDisplayManager.Tests/WoofDisplayManager.Tests.csproj -c Release

# 3. Pubblica eseguibile Windows x64 pronto all'uso
dotnet publish src/WoofDisplayManager.App/WoofDisplayManager.App.csproj -c Release -r win-x64 --self-contained false -o publish/win-x64
```

Per avviare direttamente ridotto nella System Tray:

```powershell
WoofDisplayManager.exe --minimized
```

---

## Funzionalità Principali

### Display LCD (`0402:3922` — 320×240 RGB565)
- **Auto-rilevamento USB SCSI** via SetupAPI (`GUID_DEVINTERFACE_DISK` / `GUID_DEVINTERFACE_CDROM`) con fallback WMI `Win32_DiskDrive` e auto-riconnessione silenziosa ogni 3 secondi (inclusi eventi Sleep/Resume).
- **Rilevamento automatico FBL & GRAM verticale**: distingue `0x32` (LE) e `0x33`/`0x31` (BE), gestisce la geometria GRAM `240×320` (`SwapWireAxes`), parte con rotazione `90°` e include **Invia Test Pattern** per diagnostica immediata.
- **3 Modalità + Auto-Switch intelligente** (Gioco attivo → Musica SMTC → Ambient & Meteo):
  1. **Gaming & Risorse**: CPU/GPU °C e %, RAM (GB o %), FPS live, orario + sfondo statico o **GIF animata**.
  2. **Musica (Now Playing)**: Windows SMTC nativo (Spotify, YouTube Music, Apple Music, browser), copertina album, sfondo Gaussian Blur calcolato una sola volta per brano, titolo con scorrimento marquee.
  3. **Ambient & Meteo**: orario grande, data, meteo gratuito via **Open-Meteo** (ricerca città integrata, cache locale ogni 20 min, nessuna API key) + sfondo statico o GIF animata.
- **2 Stili Visivi**: *Clean & Modern* e *Gaming / Cyberpunk* + colore accento personalizzabile (default Giallo Lemon `#F4F738`), luminosità (0–100%), rotazione software (`0° / 90° / 180° / 270°`) e **Modalità Mock / Simulatore**.

### Ottimizzazioni RAM e CPU
- Alla chiusura (`X`) la finestra si nasconde nella **System Tray** e mette in pausa il rendering dell'anteprima WPF (continuando ad aggiornare il solo display fisico).
- Frame rate adattivo: **1 FPS** su contenuti statici, **5–20 FPS configurabili** solo con GIF animata o testo scorrevole attivo.
- Buffer `SKBitmap`, `byte[]` RGB565 e frame GIF (pre-scalati in `RGB565`) riutilizzati per evitare allocazioni nel loop di rendering e GC spike durante il gaming.

### Curve Ventole & Fail-Safe
- Editor grafico nativo WPF completamente adattato al tema attivo: trascina i punti (`°C → % PWM`), doppio clic per aggiungere un punto, tasto destro su un punto per eliminarlo.
- Sorgente sensore configurabile per canale (`CPU`, `GPU`, `Max(CPU, GPU)`), isteresi asimmetrica e smoothing.
- **Fail-Safe obbligatorio**: superata la soglia di emergenza (default `85 °C`) le ventole vanno istantaneamente al **100%**; alla chiusura pulita, disattivazione o sospensione del PC viene chiamato `SetDefault()` per restituire il controllo al BIOS della scheda madre.

### Configurazione & Migrazione Automatica
Tutte le impostazioni vengono salvate atomicamente in:
`%AppData%\WoofDisplayHub\config.json`

Se aggiorni da una versione `v0.2.x` (`WoofDisplayManager`), il vecchio `%AppData%\WoofDisplayManager\config.json` viene migrato automaticamente al primo avvio senza perdere alcuna configurazione.

### Aggiornamenti Automatici (Auto-Updater)
- Scarica lo `.zip` pronto (`WoofDisplayManager-win-x64.zip`) dalla sezione **Releases** di GitHub (generato automaticamente da GitHub Actions ad ogni tag `v*`).
- Quando esce una nuova versione, **WoofDisplayHub** mostra un banner **"Aggiorna ora"** (e la sezione dedicata in *Impostazioni*) che scarica, applica l'aggiornamento e riavvia l'app preservando tutte le impostazioni.

### Storico Versioni & Patch Notes
Consulta [CHANGELOG.md](CHANGELOG.md) per lo storico completo delle modifiche principali (`0.X.0`) e delle patch secondarie (`0.X.Y`).

---

## Licenza
Distribuito sotto licenza **MIT**. Vedi [LICENSE](LICENSE).
