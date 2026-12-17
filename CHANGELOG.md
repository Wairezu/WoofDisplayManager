# Changelog

Tutte le modifiche rilevanti di **WoofDisplayManager** sono tracciate in questo file.

## Convenzione di Versioning (`MAJOR.MINOR.PATCH`)
- **Modifiche principali (`0.1.0` → `0.2.0`)**: nuove funzionalità di rilievo, nuove modalità LCD, nuovi moduli hardware, cambi architetturali o restyling UI importanti.
- **Modifiche secondarie / Patch (`0.1.0` → `0.1.1`)**: bug fix, miglioramenti di compatibilità driver/protocollo, ottimizzazioni di memoria/CPU, piccoli ritocchi grafici o diagnostici.

---

## [0.2.1] — 2026-12-17 *(Patch — Fix critici display fisico 0402:3922)*
### Correzioni Critiche
- **Fix immagine corrotta / sdoppiata (stride GRAM `240×320`)**: separata la superficie di composizione dritta (`320×240` o `240×320`) dal buffer wire inviato via SCSI, applicando di default la geometria `240×320` (`SwapWireAxes = true`, stride 480 byte/riga) richiesta dalla GRAM verticale dei pannelli Thermalright `0402:3922` (FBL `0x32` / `0x33`) con rotazione zero-clipping.
- **Fix rotazione di default all'avvio**: impostata rotazione `90°` (`Rotate90`) come valore predefinito in `AppConfig` per le nuove configurazioni.
- **Anti-ghosting & integrità chunk SCSI**: aggiunti `ResetMatrix()` e pulizia `SKBlendMode.Src` ad ogni frame su superfici `SKAlphaType.Opaque`, conversione RGB565 consapevole di `SKBitmap.RowBytes` e `ColorType` (`Bgra8888`/`Rgba8888`), e `SemaphoreSlim(1, 1)` atomico sull'invio dei 3 chunk SCSI.
- **Anteprima UI sempre dritta**: l'anteprima WPF ora mostra il frame nell'orientamento leggibile (`Stretch=Uniform` 320×240 / 240×320) mentre invia al cavo SCSI il buffer ruotato per il pannello fisico.
- **Diagnostica hardware rapida**: aggiunta barra FBL/Endianness/Wire Stride nella tab *Display*, pulsante **Invia Test Pattern** (bordo bianco 2px, 4 quadranti colore, freccia `▲ TOP`) e toggle **Swap Assi Wire (240×320 / 320×240)** in *Impostazioni*.

---

## [0.2.0] — 2026-12-17 *(Modifica principale — Auto-Updater & GitHub Releases)*
### Nuove Funzionalità
- **Auto-Updater integrato (`UpdateService`)**: controlla le release ufficiali su GitHub (`releases/latest`) all'avvio (disattivabile) o manualmente da *Impostazioni*, scarica automaticamente `WoofDisplayManager-win-x64.zip` con barra di avanzamento, chiude l'app in modo pulito (ripristinando il BIOS ventole e pulendo il display LCD), sostituisce i file e riavvia l'applicazione preservando `config.json`.
- **Banner di notifica aggiornamento**: barra discreta in cima alla finestra principale con pulsante **Aggiorna ora** visibile solo quando è disponibile una versione più recente.
- **Pipeline GitHub Actions (`.github/workflows/release.yml`)**: compila, testa e pubblica automaticamente `WoofDisplayManager-win-x64.zip` sulle GitHub Releases ad ogni tag `v*` estraendo le patch notes da `CHANGELOG.md`.

---

## [0.1.1] — 2026-12-17 *(Patch — Modifica secondaria)*
### Correzioni & Miglioramenti
- **Driver SCSI Windows `0402:3922`**: gestita la risposta short-poll del firmware ALi su Windows 10/11 (`WinError 121 / ERROR_SEM_TIMEOUT` con `ScsiStatus == 0` e payload FBL valido già scritto nel buffer).
- **Stabilizzazione inizializzazione LCD**: aggiunta pausa di assestamento di `1 s` dopo il Poll (prima di `Init`) e `100 ms` dopo `Init` per evitare che il reset USB di `USBSTOR` faccia perdere l'inizializzazione lasciando lo schermo nero.
- **Anti-blink su Windows**: aggiunta sospensione temporanea del polling `TEST UNIT READY` di `classpnp` tramite `IOCTL_STORAGE_MCN_CONTROL` (`0x2D0944`) finché il dispositivo è connesso.
- **Rilevamento FBL & Diagnostica**: aggiunto supporto al rilevamento Big-Endian per FBL `0x31` (oltre a `0x33`), timeout handshake portato a `10 s` e visualizzazione dei codici esatti `Win32` e `SCSI` nel riquadro di stato in caso di errore.
- **Versioning centralizzato**: introdotto `CHANGELOG.md`, versione unica in `Directory.Build.props` e visualizzazione della versione corrente (`v0.1.1`) nella barra del titolo dell'app.

---

## [0.1.0] — 2026-12-16 *(Release Iniziale — Modifica principale)*
### Nuove Funzionalità
- **Core & Driver SCSI (`0402:3922`)**: comunicazione nativa Windows tramite `IOCTL_SCSI_PASS_THROUGH_DIRECT`, auto-rilevamento USB via SetupAPI/WMI, conversione zero-allocation BGRA→RGB565 (LE/BE + luminosità), rotazione software `0°/90°/180°/270°`, gestione Sleep/Resume e modalità Mock/Simulatore.
- **Motore Grafico SkiaSharp (3 Modalità × 2 Preset)**:
  - *Gaming & Risorse* (CPU, GPU, RAM, FPS live, orario + sfondo immagine/GIF).
  - *Musica (Now Playing)* via Windows SMTC nativo con copertina sfocata in cache, colore dominante e titolo marquee scorrevole.
  - *Ambient & Meteo* via Open-Meteo (ricerca città, cache locale, icone vettoriali + sfondo immagine/GIF).
  - Preset *Clean & Modern* e *Gaming / Cyberpunk* con colore accento personalizzabile e **Auto-Switch intelligente**.
- **Telemetria & FPS Anti-Cheat Safe**: `LibreHardwareMonitorLib` (solo moduli essenziali, priorità GPU dedicata) + monitor FPS via Windows ETW DXGI/D3D9 (compatibile Vanguard/EAC/BattlEye) con fallback opzionale RTSS Shared Memory v2.
- **Curve Ventole PWM (ASUS TUF GAMING X670E-PLUS)**: controllo canali SuperIO con editor grafico WPF interattivo, isteresi asimmetrica, smoothing, soglia d'emergenza `85 °C → 100%` e ripristino automatico BIOS su uscita/sospensione.
- **LED ARGB via OpenRGB SDK**: client TCP nativo (`127.0.0.1:6742`), sync globale o override per dispositivo, effetti *Statico*, *Respiro*, *Arcobaleno*, *Spento*, *Reattivo Temperatura* e *MusicSync (Spotify)*.
- **UI & Sistema**: WPF Fluent Dark (`WPF-UI`), System Tray con pausa anteprima UI a finestra chiusa, persistenza atomica in `%AppData%\WoofDisplayManager\config.json` e avvio automatico elevato tramite Task Scheduler (`--minimized`, senza UAC).
