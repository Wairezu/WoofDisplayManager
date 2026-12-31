# Changelog

Tutte le modifiche rilevanti di **WoofDisplayHub** (precedentemente *WoofDisplayManager*) sono tracciate in questo file.

## Convenzione di Versioning (`MAJOR.MINOR.PATCH`)
- **Modifiche principali (`0.1.0` → `0.2.0`)**: nuove funzionalità di rilievo, nuove modalità LCD, nuovi moduli hardware, cambi architetturali o restyling UI importanti.
- **Modifiche secondarie / Patch (`0.1.0` → `0.1.1`)**: bug fix, miglioramenti di compatibilità driver/protocollo, ottimizzazioni di memoria/CPU, piccoli ritocchi grafici o diagnostici.

---

## [1.2.5] — 2026-12-31 *(Dettagli Grafici Temi LCD: Fori di Proiettile Outlaws su Western & Elmo Romano su S.P.Q.R.)*

### Miglioramenti Grafici Temi LCD
- **Tema `Western` (*stile Outlaws*)**:
  - Aggiunti **fori di proiettile da revolver** con crepe radiali, alone da impatto e profondità 3D sulle card GPU/CPU (doppio colpo), sull'angolo della carta da poker FPS, sulla card RAM, sulle targhe di *Music* e *Ambient Weather* e sulle assi di legno dello sfondo.
- **Tema `S.P.Q.R.` (*stile anfora / Hercules*)**:
  - Aggiunto un **elmo dell'antica Roma (*galea*)** con cresta piumata rosso imperiale, calotta oro olimpico, paranuca svasato e contorni nero ossidiana come icona CPU, nell'angolo della card RAM (*Gaming Stats*), accanto all'orologio (*Ambient Weather*) e sull'angolo del footer di *Music* (mantenendo sempre intatta la copertina reale di Spotify/YouTube quando presente).

---

## [1.2.4] — 2026-12-31 *(Supporto Batteria Controller GameSir 2.4 GHz & Deduplicazione XInput)*

### Nuovi Dispositivi Wireless Supportati (USB-HID Nativo)
- **Controller GameSir 2.4 GHz / USB (`VID_3537`)**:
  - Aggiunta lettura nativa **in sola lettura** della batteria reale e dello stato di ricarica per i controller GameSir (**Nova / Nova Lite / Nova 2 Lite**, **Nova Vision**, **T3XS**, **Cyclone 2**, **Cyclone 3 / N3S**, **G7 Pro / 8K**, **Nova Pro / Tarantula Pro**).
  - Riconoscimento del ricevitore **GameSir 2.4 GHz (`3537:2106`)** anche quando il controller è spento/in standby, mantenendo lo stesso ID stabile e l'eventuale nome personalizzato tra stato spento, 2.4 GHz e cavo USB.
- **Deduplicazione automatica `Xbox Controller #1`**:
  - Quando il controller GameSir è collegato tramite dongle 2.4 GHz, la voce generica `Xbox Controller #1 (Batteria non disponibile)` viene automaticamente sostituita dalla card reale del controller GameSir con la percentuale batteria effettiva.
  - Migliorata la diagnostica per i controller XInput cablati/emulati, mostrando modello e `VID:PID` reali nei dettagli tecnici.

---

## [1.2.3] — 2026-12-27 *(Pulsante Refresh Rapido Dispositivi Wireless nella Home)*

### Miglioramenti UI
- **Pulsante Refresh nella card `Batterie dispositivi` della Home**: sostituito il tasto *Mostra tutti / Show all* con un pulsante compatto **Aggiorna** (`↻`) che forza immediatamente il rilevamento e l'aggiornamento dei dispositivi wireless direttamente dalla Home.

---

## [1.2.2] — 2026-12-27 *(Rifinitura Card Dispositivi Wireless & Ottimizzazione Leggerezza in Background / Gaming)*

### Ottimizzazioni CPU & RAM (Zero Rinunce alle Funzionalità)
- **95% di risvegli thread in meno in background (`DisplayService`)**: sostituito il ciclo di attesa a intervalli da 50 ms con un segnale event-driven (`SemaphoreSlim`), passando da 20 risvegli/sec a 1 solo risveglio/sec a 1 FPS e rendendo istantaneo il refresh al cambio impostazioni.
- **Zero aggiornamenti UI nascosti in System Tray**: sospesi i dispatch sul thread WPF di `FansViewModel` e del colore anteprima `ArgbViewModel` (fino a 30/sec con effetti animati) mentre la finestra è ridotta nella System Tray; tutto si riallinea istantaneamente alla riapertura.
- **Polling sensori più leggero**: disabilitato il modulo `Memory` ridondante di `LibreHardwareMonitorLib` (la RAM usa già l'API Win32 nativa `GlobalMemoryStatusEx` a costo quasi nullo).
- **Avvio più veloce**: l'enumerazione delle finestre di *Screen Cast* avviene ora solo su richiesta quando *Screen Cast* è attivo (zero scansioni all'avvio minimizzato).

### Rifiniture Dispositivi Wireless
- **Fix layout card `Dispositivi wireless`**: risolto il troncamento del sottotitolo e del pulsante di rinomina accanto al badge batteria.
- **Nome predefinito Attack Shark X3 (`0x85`)**: aggiornato il nome predefinito per i codici Xenta condivisi tra Attack Shark X3 e X6 in `Attack Shark X3 / X6`.

---

## [1.2.1] — 2026-12-27 *(Supporto Batteria Dongle Wireless 2.4 GHz: Attack Shark X3 & Epomaker TH80 SE)*

### Nuovi Dispositivi Wireless 2.4 GHz Supportati (USB-HID Nativo)
- **Mouse Attack Shark X3 e famiglia Xenta 2.4 GHz (`1D57:FA60` / `1D57:FA65`)**:
  - Lettura **100% passiva in sola lettura** (non invia alcun comando al mouse, zero impatto in gioco e pienamente compatibile con gli hub USB).
  - Riconoscimento automatico del modello (Attack Shark X3, X3 Pro/Max, X11, X6/R1, V3, X8, Delux, Inphic, FURYCUBE), filtro del falso `100%` al risveglio, rilevamento stato *In carica* e gestione automatica dello standby senza mai mostrare percentuali inventate.
- **Tastiera Epomaker TH80 SE e ricevitori Royuan / Rongyuan 2.4 GHz (`3151:4011` e famiglia)**:
  - Lettura in sola lettura della percentuale reale della batteria dal ricevitore 2.4 GHz, gestione dello standby e rilevamento automatico della ricarica quando collegata via cavo USB.
  - Identificativo stabile dedicato così puoi rinominare la tastiera (es. `Epomaker TH80 SE`) mantenendo il nome anche dopo riavvii e standby.

---

## [1.2.0] — 2026-12-22 *(Redesign Completo dei 7 Temi LCD, Icone Meteo Personalizzate & Colori App Windows)*

### 7 Temi Definitivi con Identità Visiva Unica (anche in Scala di Grigi)
- **Clean** e **Cyberpunk**: invariati nella grafica originale.
- **S.P.Q.R.** (*stile anfora greco-romana / Hercules*): terracotta e pannelli nero ossidiana a figure nere, greca continua in oro olimpico, colonne con volute ioniche a spirale, nuvolette stilizzate dell'Olimpo e medaglioni meteo incisi.
- **Western** (*stile Outlaws 1997*): cornici in ottone anticato sbalzato con riccioli e rivetti, targhe in pergamena con inchiostro seppia, carte da gioco impilate col cuoricino su FPS, tubo termometro in vetro rosso sulla barra RAM e stampe meteo vintage su pergamena con polvere del deserto animata.
- **Comics** (*vecchio fumetto americano Golden/Silver Age*): carta da fumetto vintage con retini Ben-Day CMYK rosso/ciano, vignette con cornice nera spessa e ombra netta sfalsata, riquadri didascalia gialli, starburst dietro gli FPS e icone meteo pop fumettistiche.
- **Pompompurin** (*kawaii pastello*): sfondo a strisce burro e bianco, card a cuscino con bordo cacao, cagnolino giallo con orecchie cadenti e basco marrone col picciolo presente su Gaming Stats, Music e Ambient Weather, più icone meteo morbide e sorridenti.
- **8-Bit** (*autentica pixel art*): zero antialiasing, finestre RPG a gradini, cielo pixel stellato con orizzonte a blocchi e scacchiera arcade, barre e sprite meteo `14×14` pixelati animati.
- **Pulizia elenco temi e migrazione automatica**: rimossi *Matrix*, *Lovecraft*, *Zelda*, *Noir Vigilante* e *Heroic Pulse*; eventuali preferenze precedenti salvate passano automaticamente e in sicurezza a **Clean**.

### 45 Icone Meteo Originali & Popup Batteria a Tema
- **Set di 9 icone meteo disegnate su misura per ciascuno dei 5 temi ridisegnati** (*Sole*, *Parzialmente nuvoloso*, *Nuvoloso*, *Pioggia*, *Temporale*, *Neve*, *Nebbia*, *Notte serena*, *Notte nuvolosa*), selezionate automaticamente in base alle condizioni reali Open-Meteo giorno/notte con leggere animazioni.
- **Popup notifiche batteria wireless** coordinato allo stile di cornici, ombre, angoli e font del tema LCD attivo.
- **Leggerezza preservata**: le animazioni decorative si fermano automaticamente durante il gaming e quando la musica è in pausa (1 FPS).

### Nuova Opzione "Colori dell'applicazione" su Windows
- Aggiunto nelle **Impostazioni → Generali** il selettore **Colori dell'applicazione** con due modalità istantanee a runtime (senza mai modificare il logo ufficiale):
  - **WOOF Original** *(predefinito)*: mantiene il design classico viola/giallo.
  - **Segui tema LCD**: adatta pannelli, card, pulsanti, bordi e barra del titolo dell'app Windows alla palette del tema LCD selezionato (inclusa la variante chiara pastello per *Pompompurin*).

---

## [1.1.1] — 2026-12-22 *(Hotfix Critico Avvio)*

### Correzioni
- **Risolto il crash immediato all'avvio su Windows introdotto nella `v1.1.0`**: rimosse le chiavi di localizzazione duplicate (`Str_Save` e `Str_Cancel`) nei dizionari di lingua italiano e inglese che impedivano l'inizializzazione dell'interfaccia all'avvio.
- **Protezione anti-regressione automatica**: aggiunto un test automatico che verifica tutti i file di risorse XAML ad ogni build per impedire che chiavi duplicate possano mai più finire in release.

---

## [1.1.0] — 2026-12-21 *(Nuova Sezione Dispositivi Wireless, Notifiche Smart, Menu ARGB Ridisegnato, 10 Temi Definitivi & Fix Chiusura `X`)*

### Nuova Sezione `Dispositivi wireless` & Riquadro `Batterie dispositivi` nella Home
- **Nuova scheda dedicata `Dispositivi wireless` nella barra laterale**: gestisci in un unico posto mouse, tastiere, cuffie e controller Bluetooth/BLE/XInput rilevati da Windows, con aggiornamento dinamico su collegamento e scollegamento e dettagli tecnici espandibili.
- **Nuovo riquadro `Batterie dispositivi` nella Home**: posizionato subito sotto l'*Anteprima LCD* con percentuali reali, barre grafiche, stato di connessione/ricarica e collegamento rapido **Mostra tutti**.
- **Rinomina persistente (alias interno WOOF)**: assegna un nome personalizzato a ogni periferica wireless (con pulsante *Ripristina nome originale*) senza modificare le impostazioni di Windows; il nome scelto viene mostrato in Home, nella scheda Dispositivi wireless e nelle notifiche.
- **Deduplicazione cavo/wireless e stati reali**: evita di duplicare un dispositivo quando viene collegato via cavo per la ricarica e mostra solo stati realmente esposti da Windows (*In carica*, *Alimentato ma non in carica*, *Batteria completamente carica*, *Alimentazione da batteria* o *Stato ricarica non disponibile* — nessun dato inventato).
- Migrazione pulita: rimosso il vecchio riquadro batteria da *Impostazioni*, preservando tutte le preferenze già salvate.

### Notifiche Smart per Dispositivi Wireless (con Modalità Gaming & Anti-Spam)
- **4 automazioni intelligenti** configurabili globalmente o per singolo dispositivo:
  1. **Batteria scarica** (soglia personalizzabile + isteresi anti-spam).
  2. **Ricarica completata** (si attiva solo al termine di una ricarica reale, mai all'avvio se già al 100%).
  3. **Dispositivo scollegato** (con finestra di tolleranza di 10 secondi per evitare falsi avvisi in caso di breve riconnessione).
  4. **Nuovo dispositivo connesso** (silenzioso all'avvio dell'app).
- **Modalità Gaming integrata**: durante i giochi silenzia automaticamente gli avvisi non urgenti mantenendo solo gli avvisi critici di batteria scarica senza mai rubare il focus.

### Menu `Illuminazione ARGB` Più Chiaro e Intuitivo
- **Etichette effetti comprensibili** in italiano e inglese (*Colore fisso*, *Respiro*, *Arcobaleno*, *Reattivo alla temperatura*, *Reattivo alla musica*, *Spento*).
- **Nuova sezione `Illuminazione singolo dispositivo`**: mostra chiaramente quale dispositivo è selezionato, include l'anteprima del colore personalizzato e, quando *Sincronizza dispositivi* è attivo, blocca i controlli spiegando il motivo con un pulsante rapido a 1 clic per disattivare la sincronizzazione globale (mantenendo salvate le personalizzazioni dei singoli dispositivi).

### Revisione Definitiva dei 10 Temi LCD
- **Elenco definitivo di 10 temi**: *Clean*, *Cyberpunk*, *Matrix*, *S.P.Q.R.*, *Western*, *Lovecraft*, *Comics*, *Pompompurin*, *Zelda* e *8-Bit*.
- Rimossi *Noir Vigilante* e *Heroic Pulse*; le configurazioni v1.0 che utilizzavano nomi precedenti o temi rimossi vengono migrate automaticamente senza errori (con fallback sicuro su *Clean*).

### Fix Critico Chiusura (`X`), System Tray & Impostazioni Riorganizzate
- **Corretto il popup di conferma alla pressione della `X`**: risolto il problema che impediva la comparsa della finestra *Vuoi chiudere WOOF Display Hub?* su Windows 11; confermata gestione pulita di *Esci*, *Riduci in background*, *Annulla* (`Esc`), *Non chiedere più* e ripristino affidabile dalla System Tray.
- **Pagina `Impostazioni` riorganizzata in 5 sezioni pulite** (*Generali*, *Avvio e chiusura*, *Prestazioni*, *Display e diagnostica*, *Aggiornamenti e informazioni*), rimuovendo i selettori duplicati.
- **Nuovi strumenti in *Display e diagnostica***: pulsante **Esporta log diagnostici** (report sanitizzato senza dati personali né credenziali) e **Ripristina impostazioni predefinite** con finestra di conferma (senza eliminare immagini, GIF, video o log esterni).

---

## [1.0.0] — 2026-12-21 *(Prima Release Pubblica — WOOF Visual Theme Engine 2.0, Chiusura Intelligente, Compatibilità Multi-Hardware & Modalità Gaming)*

### Nuovo Motore Visivo: 12 Temi Completamente Ridisegnati
- **12 temi unici per forma, tipografia e geometria** (non semplici cambi colore): *Clean*, *Cyberpunk*, *Digital Rain*, *S.P.Q.R.*, *Western*, *Eldritch*, *Comic Book*, *Noir Vigilante*, *Heroic Pulse*, *Pastel Paws*, *Enchanted Realms* e *8-Bit Retro*.
- Ogni tema adatta **indicatori GPU/CPU, cornici, barre dell'equalizzatore musicale, scene meteo e popup batteria wireless** con un proprio stile grafico e tipografico dedicato.
- Rimosso il vecchio tema *Cybersecurity* (eventuali configurazioni salvate passano automaticamente a *Clean*).

### Chiusura Intelligente (`X`) & System Tray Migliorata
- **Nuova finestra di conferma alla pressione della `X`**: scegli se **Uscire**, **Ridurre in background** o **Annullare**, con opzione **Non chiedere più** (che non viene mai salvata se clicchi *Annulla*).
- Nuova sezione **Comportamento alla chiusura** in *Impostazioni* (*Quando premo la X*: *Chiedi ogni volta*, *Riduci in background*, *Esci dall'applicazione*) sincronizzata in tempo reale con il popup.
- Riducendo in background l'app scompare dalla barra delle applicazioni, mette in pausa l'anteprima UI per risparmiare risorse e resta accessibile dalla **System Tray** (doppio clic per riaprire, tasto destro per cambiare modalità o uscire subito).
- Gestione sicura dello spegnimento e riavvio di Windows: l'app ripristina automaticamente il controllo delle ventole al BIOS senza mai bloccare l'arresto del PC.

### Interfaccia Più Chiara & Nuova Vista `Ambient Weather`
- **Etichette riviste e più intuitive** in italiano e inglese, con distinzione netta tra **Display automatico** (contenuto dello schermo LCD) e **Raffreddamento automatico** (profilo ventole).
- **Layout `Ambient Weather` ripulito**: rimossa la barra superiore superflua, orologio grande con una sola data e nome dinamico della città selezionata al posto della descrizione testuale meteo.
- **Note di aggiornamento formattate in Impostazioni**: il riquadro *Ultima Patch* ora è leggibile e formattato, con un pulsante **Copia** rapido e protezione anti-spam (attesa di 10 secondi) sulla ricerca manuale degli aggiornamenti.

### Compatibilità Hardware Ampia & Prestazioni in Gaming
- **Modalità Prestazioni Gaming automatica**: quando avvii un gioco, le animazioni puramente decorative dei temi vengono messe in pausa per ridurre al minimo l'uso di CPU/USB, mantenendo sempre attivi i dati live di *Gaming Stats*, le curve delle ventole e la protezione termica.
- **Supporto multi-scheda madre e profili separati**: le curve e i nomi personalizzati delle ventole sono ora salvati per scheda madre; sui PC con sensori in sola lettura o non supportati la sezione ventole passa in modalità sicura senza errori né scritture forzate.
- Aggiunta documentazione pubblica completa per **Compatibilità Hardware**, **Risoluzione Problemi** e **Licenze di Terze Parti**.

---

## [0.9.0] — 2026-12-19 *(Modifica principale — Dashboard Home, 13 Temi Unificati Theme & Style, Auto Smart Semplificato, Avvio Automatico Affidabile & Batteria Wireless)*
### Novità Principali
- **Nuova Dashboard `Home` come schermata di avvio & Sidebar più pulita**:
  - Rimossa la scritta `"NAVIGAZIONE"` e aggiunta **`Home`** come prima voce in alto e pagina aperta di default.
  - Tutto a 1 clic in un'unica schermata: **Anteprima Live 320×240**, selettore rapido delle **5 modalità display**, selettore unico **`Theme & Style`**, controllo globale **Ventole** e controllo globale **LED ARGB** (modalità + colori base + 3 preset Custom).
- **Sistema `Theme & Style` Unificato con 13 Temi**:
  - Un solo selettore applica lo stile scelto in modo coerente a **Gaming Stats**, **Music**, **Ambient Weather** e **Popup Batteria Wireless**.
  - **13 temi disponibili**: *Clean & Modern*, *Cyberpunk Synthwave*, *Matrix*, *Antica Roma*, *Western*, *Lovecraftiano*, *Fumetto*, *DC Style*, *Marvel Style*, *Pompompurin*, *Zelda*, *8-Bit Retro* e *Cybersecurity* (migrazione automatica dei vecchi profili *Cyber Terminal* e *Vapor Neon* verso *Cyberpunk Synthwave*).
- **Modalità `✨ Auto Smart` Semplificata (zero duplicati)**:
  - Rimossi i menu a tendina ridondanti e le regole complesse: ora c'è una sola barra chiara con 5 pulsanti uguali (**`✨ Auto Smart` | `Gaming Stats` | `Music` | `Ambient Weather` | `Screen Cast`**).
  - Priorità fissa e prevedibile: **1. Gioco attivo → Gaming Stats** (anche con Spotify aperto) • **2. Musica in riproduzione → Music** • **3. Idle → Ambient Weather**.
- **Monitoraggio Batteria Dispositivi Wireless + Mini Popup non invasivo**:
  - Controlla automaticamente ogni 60 secondi (0% impatto in gioco) la batteria di **controller Xbox/XInput**, **mouse**, **tastiere** e **cuffie Bluetooth/BLE** senza driver esterni.
  - Mostra un mini popup discreto in basso a destra **senza mai rubare il focus nei giochi fullscreen**, sincronizzato ai colori del tema attivo in `Theme & Style` (con chiusura automatica dopo 8 secondi, cooldown di 30 minuti, soglia configurabile in Impostazioni e pulsante **Test Popup Batteria**).
- **Fix Avvio Automatico con Windows**:
  - Task pianificato migliorato con ritardo iniziale di 4 secondi per dare tempo a USB e OpenRGB, stato verificato in tempo reale in **Impostazioni**, pulizia automatica dei vecchi task obsoleti e ri-sincronizzazione automatica del percorso dopo ogni aggiornamento.

---

## [0.8.0] — 2026-12-19 *(Modifica principale — Nuova Modalità Display Screen Cast)*
### Nuova Modalità: Screen Cast in Tempo Reale
- **4ª modalità display manuale (`Screen Cast`)**:
  - Ora puoi trasmettere in diretta sul display LCD del dissipatore un **Monitor intero**, una **Singola finestra** oppure un'**Area ritagliata dello schermo** (selezionabile dalla tab **Display** e dal menu rapido della **System Tray**).
  - Quando attivi **Screen Cast**, l'**Auto-Switch si mette automaticamente in pausa** con un badge dedicato e un pulsante **Riattiva Auto-Switch** a 1 clic, così lo streaming non viene interrotto da notifiche o cambi finestra finché non decidi di tornare alle altre modalità.
- **3 sorgenti di cattura (100% anti-cheat safe, senza DLL injection)**:
  - **Monitor intero**: elenco automatico di tutti i monitor collegati (principale e secondari/virtuali) con risoluzione.
  - **Singola finestra**: elenco delle finestre aperte con pulsante **Aggiorna lista**; continua a trasmettere anche se la finestra viene parzialmente coperta e mostra un avviso pulito sul display (*"Finestra chiusa / minimizzata"*) se viene ridotta a icona o chiusa.
  - **Area ritagliata dello schermo**: overlay trasparente a tutto schermo stile *Strumento di Cattura* con bordo **Giallo Lemon** (`Esc` per annullare), opzione **Blocca proporzione 4:3** attiva di default per riempire esattamente il `320×240` senza bande nere e salvataggio automatico delle coordinate.
- **Adattamento immagine, fluidità e consumo zero quando inattivo**:
  - Scegli come adattare l'immagine tra **Riempi (Crop)**, **Adatta (Letterbox)** e **Stira (Stretch)**, imposta la fluidità a **10 / 15 / 20 FPS** (default **15 FPS**) e decidi se mostrare o nascondere il cursore del mouse.
  - **0,0% CPU quando non in uso**: la cattura schermo si attiva solo quando `Screen Cast` è selezionato e rilascia istantaneamente tutta la memoria video appena cambi modalità o metti il PC in sospensione.

---

## [0.7.0] — 2026-12-18 *(Modifica principale — Minutaggio Reale Spotify/SMTC & Vero Audio Spectrum Visualizer)*
### Novità Principali in Modalità Music
- **Barra del Minutaggio Reale (`m:ss ━━●━━ m:ss`)**:
  - La barra di avanzamento in basso ora mostra il **tempo trascorso e la durata reale** della canzone (stile Spotify, es. `2:31 ━━━━●━━ 2:54`) sincronizzati in tempo reale con Windows Media Controls su tutti e 3 i preset (*Outrun Sunset*, *Cyber Terminal* e *Vapor Neon*).
  - Si aggiorna istantaneamente su cambio brano, Play/Pausa e avanzamento rapido (Seek); se un player non fornisce la durata del brano, i timer vengono nascosti in modo pulito.
- **Vero Audio Spectrum Visualizer in tempo reale**:
  - Le 14 barre equalizzatore a destra della copertina ora reagiscono **all'audio reale in riproduzione sul PC** (bassi a sinistra, voci al centro, alti a destra), con controllo automatico del guadagno e decadimento fluido fino alla linea di riposo in pausa o silenzio.
  - Segue automaticamente il cambio del dispositivo audio predefinito di Windows (cuffie ↔ casse) senza dover riavviare l'app.
  - **Zero impatto in gioco**: la cattura audio resta attiva **solo** in modalità **Music** durante la riproduzione (15–20 FPS fluidi sul display LCD) e si **sospende completamente** (0% CPU) in *Gaming Stats*, *Ambient Weather*, sospensione o musica in pausa (dove il display torna a 1 FPS).
- **Icone Play / Pausa vettoriali nitide**:
  - Sostituito il simbolo di riproduzione che appariva come rettangolo vuoto con icone vettoriali pulite (triangolo Play e doppia barra Pausa) su tutti i preset Music.

---

## [0.6.2] — 2026-12-18 *(Patch — Drag & Drop da Amministratore, Nuova Icona Pulita, Schermata Novità Ridisegnata & Tab Display a 3 Card)*
### Novità & Miglioramenti
- **Drag & Drop sfondi sempre funzionante (anche come Amministratore)**:
  - Risolto il blocco di Windows che impediva di trascinare file da Esplora File quando l'app gira con privilegi elevati.
  - Ora puoi trascinare direttamente immagini (`.png`, `.jpg`, `.bmp`, `.webp`), GIF (`.gif`) e mini-video (`.mp4`, `.webm`, `.mov`) nella finestra per applicarli subito allo schermo del dissipatore, con avviso chiaro se il formato non è supportato.
- **Nuova icona ufficiale `WOOF DISPLAY HUB`**:
  - Aggiornata l'icona con il nuovo design minimalista **Lemon & Violet** ad alta leggibilità (angoli arrotondati trasparenti su barra delle applicazioni, System Tray, finestra e logo più grande nella sidebar).
- **Schermata "Novità della versione" completamente ridisegnata**:
  - Testi formattati in modo pulito con titoli in **Giallo Lemon**, elenchi puntati ordinati, parole evidenziate in grassetto e badge compatti (niente più simboli Markdown grezzi), finestra più comoda e scorrimento sempre posizionato all'inizio.
- **Tab `Display` più ordinata in 3 sezioni chiare**:
  - **Modalità & Auto-Switch**: pulsanti rapidi per passare subito tra **Gaming Stats**, **Music** e **Ambient Weather** + regole Auto-Switch riordinabili.
  - **Aspetto & Sfondi Schermo LCD**: stili grafici, **Colore Accento Schermo LCD** con spiegazione chiara (solo display del dissipatore, non modifica i LED ARGB del PC), luminosità, rotazione rapida (`0° / 90° / 180° / 270°`) e zona Sfondi con Drag & Drop.
  - **Opzioni Avanzate & Diagnostica**: racchiuse in un pannello espandibile ordinato in fondo, con icone informative `ⓘ` e pulsante Test Pattern.

---

## [0.6.1] — 2026-12-18 *(Patch — Barra Titolo Sottile, 3 Preset Custom ARGB & Griglia Dispositivi, Rinomina Modalità Display, Fix RAM in GB & Tooltip Informativi)*
### Miglioramenti Grafici & Correzioni
- **Barra del titolo superiore sottile e integrata (`MainWindow` & `PatchNotesWindow`)**:
  - Ridotta l'altezza della `TitleBar` allo standard Windows (**`34px`**) con sfondo viola scuro uniforme **`#120E1B`**, sottile linea separatrice **`#2A2042`** e perfetto allineamento di titolo e pulsanti finestra (`—` / `□` / `×`).
- **Tab `LED ARGB` — 3 Preset Custom RGB, Griglia Compatta Dispositivi & Fix Spaziature (`ArgbView` & `ArgbViewModel`)**:
  - Aggiunti **3 slot colore personalizzabili** (**`Custom 1`**, **`Custom 2`**, **`Custom 3`**) nella sezione *I miei preset (Custom)*: 1 clic applica il colore salvato a slider e LED, mentre il pulsante 💾 salva il colore `R / G / B` corrente nello slot e lo persiste in `config.json`.
  - Trasformata la lista dei **Dispositivi ARGB Rilevati** in una **griglia compatta a 2 colonne** di card quadrate (icona tipo dispositivo, nome troncato con tooltip completo, badge `N LED • Direct`, pulsante compatto `Test`), con **bordo di selezione Giallo Lemon (`#F4F738` 2px)** pulito al posto dello sfondo giallo pieno.
  - Corretta la spaziatura sulle etichette degli slider (*`Luminosità LED: 100%`*, *`Velocità effetto (Breathing / Rainbow): 74%`*, e slider nella tab Display/Ventole) e attivato `TextWrapping="Wrap"` sulla checkbox di auto-avvio OpenRGB.
- **Rinomina uniforme delle 3 Modalità Display in tutta l'app**:
  - Rinominate ovunque (tab Display, selettori modalità, Auto-Switch, anteprima live, System Tray e traduzioni ITA/ENG) in **`Gaming Stats`**, **`Music`** e **`Ambient Weather`**, mantenendo la piena retrocompatibilità con i `config.json` esistenti.
- **Fix Checkbox `Mostra RAM in GB (invece di %)` + Icone Informative `ⓘ` (`LcdFrameRenderer` & `DisplayView`)**:
  - La spunta **`Mostra RAM in GB (invece di %)`** ora aggiorna subito il riquadro RAM sullo schermo LCD: se attiva mostra i **GB utilizzati** come valore principale grande (es. `19.8 GB`) e la `%` + totale in alto a destra; se disattiva mostra la **`%`** in grande e `usati/totali GB` in alto a destra.
  - Aggiunta una discreta **icona cerchiata `ⓘ`** (con evidenziazione Giallo Lemon al passaggio del mouse e tooltip ITA/ENG rapido) accanto a tutte e 4 le opzioni avanzate nella tab Display (*Mostra RAM in GB*, *Fallback FPS RTSS*, *Inverti Byte Order RGB565*, *Modalità Mock / Simulatore*).

---

## [0.6.0] — 2026-12-18 *(Modifica principale — OpenRGB Post-Boot Re-Sync, System HUD y=128 & Clean Fix, Synthwave Meteo-Reattivo, Ventole Auto Smart, Footer 3 Icone & Modale Patch Notes)*
### Nuove Funzionalità & Correzioni Critiche
- **Fix OpenRGB dopo riavvio PC (`OpenRgbService` & `OpenRgbSdkClient`)**:
  - Aggiunto **re-sync automatico post-boot / post-connessione / post-standby** (`+3s`, `+8s`, `+15s` + controllo periodico `controllerCount`): appena la scheda madre `ASUS TUF GAMING X670E-PLUS` termina l'enumerazione USB dopo le RAM, `WoofDisplayHub` aggiorna i controller, ridimensiona eventuali zone ARGB rimaste a `0` LED (`RESIZEZONE 1000`), forza la modalità **`Direct` (`SET_CUSTOM_MODE 1100`)** su **tutti** i dispositivi e riapplica istantaneamente l'ultimo effetto/colore salvato in `config.json`.
  - Avvio automatico in background (`--minimized`) completamente sincronizzato con tutte le impostazioni salvate (LCD, curve ventole e LED ARGB).
- **System HUD (Modalità 1 — 320×240) — Split `y = 128` & Fix `Clean & Modern`**:
  - Spostata la linea di divisione orizzontale a **`y = 128`** (53% riga superiore GPU/CPU con semicerchi raggio `48px` / 47% riga inferiore FPS, RAM e Orario+Meteo+Data `DD/MM/YY` ben centrati).
  - Risolto il cambio preset tra **`Clean & Modern`** (bordi arrotondati morbidi, archi continui puliti senza glow/tacche) e **`Gaming / Cyberpunk`** (card chamfered con tacche neon, archi e barra RAM segmentati con glow), con aggiornamento istantaneo dell'anteprima e del display LCD e separazione chiara da **Stile Musica & Ambient**.
- **Sfondi Synthwave Reattivi al Meteo (Modalità 3 — Ambient & Meteo)**:
  - Tutti e 3 i temi Synthwave (*Cyber Terminal*, *Outrun Sunset*, *Vapor Neon*) ora adattano la scena in tempo reale al codice WMO e giorno/notte di Open-Meteo (quando non è impostato uno sfondo personalizzato):
    - **Sereno**: sole synthwave a righe di giorno / **luna crescente neon + stelle scintillanti** di notte.
    - **Nuvoloso**: nuvole viola scuro con contorno neon fucsia/ciano.
    - **Pioggia / Temporale**: cielo temporalesco, **pioggia neon ciano diagonale animata** e lampo/fulmine periodico in caso di temporale.
    - **Neve**: cielo blu-viola freddo e **fiocchi di neve bianchi/ciano** animati.
    - **Nebbia**: fasce di foschia viola/lavanda sull'orizzonte synthwave.
- **Tab Ventole — Nuovo Preset Globale `Auto Smart` & Fix Bug Rinomina (`FansView` & `FanControllerService`)**:
  - Aggiunto **`Auto Smart`** nella barra globale: silenzioso in Idle (~30–35% fino a 55°C con curva di sicurezza 65°C→60%, 75°C→85%, 85°C→100%), passa fluidamente in ~4s alla curva **Performance** quando viene rilevato un gioco attivo e torna silenzioso dopo un debounce di 10s all'uscita, con badge di stato live.
  - **Fix definitivo rinomina ventole**: i valori RPM/PWM vengono ora aggiornati **in-place** senza ricreare la `ObservableCollection` (impedendo alla `TextBox` di chiudersi al tick successivo) con focus e selezione automatici.
- **Pulizia UI Impostazioni, Footer Sidebar a 3 Icone & Recap Patch Notes**:
  - Rimosso il selettore tema applicazione da Impostazioni (tema fisso **Lemon & Violet**) e spostata la sezione Aggiornamenti in fondo alla pagina Impostazioni.
  - Sostituito il pulsante Impostazioni nel footer della sidebar con **3 bottoni-icona centrati** con tooltip ITA/ENG: `⚙️` Impostazioni, `🔄` Controlla aggiornamenti (con animazione di rotazione) e `⬇️` Aggiorna (spento quando aggiornato, acceso in **Giallo Lemon `#F4F738`** appena è disponibile una nuova versione).
  - Aggiunta la finestra modale automatica **Patch Notes** in stile Lemon & Violet (*"Novità della versione vX.Y.Z"*) che appare una sola volta dopo ogni aggiornamento (tracciata tramite `LastSeenAppVersion` in `config.json`).

---

## [0.5.0] — 2026-12-17 *(Modifica principale — Slider Click-to-Point, Drag & Drop Media/Video, 3 Stili Synthwave & Controllo Globale/Rinomina Ventole)*
### Nuove Funzionalità & Miglioramenti
- **Click diretto su tutti gli Slider (`IsMoveToPointEnabled="True"`)**:
  - Abilitato globalmente in `App.xaml` ed esplicitamente su tutti gli slider di `DisplayView`, `FansView` e `ArgbView`: cliccando in qualsiasi punto della barra il cursore salta immediatamente al valore corrispondente.
- **Drag & Drop per Immagini, GIF e Mini-Video nella tab Display (`DisplayView` & `GifFramePlayer`)**:
  - Aggiunta una **Drop-Zone dedicata** con selettore destinazione (`Gaming` / `Ambient`), evidenziazione visiva in **Giallo Lemon `#F4F738`** al trascinamento e validazione pulita dei formati supportati (`.png`, `.jpg`, `.jpeg`, `.bmp`, `.webp`, `.gif`, `.mp4`, `.webm`, `.mov`).
  - Supporto leggero ai **mini-video brevi** (estrazione frame via pipe `ffmpeg` pre-scalati a `320×240` RGB565 a 15 FPS con limite di 6s / 90 frame per mantenere la RAM minima), con avviso chiaro all'utente se FFmpeg non è presente sul PC (zero crash).
- **3 Nuovi Stili Cyberpunk Synthwave per Musica & Ambient Meteo (selezionabili in Impostazioni a runtime, senza modificare il System HUD Modalità 1)**:
  - **`Cyber Terminal` (Default)**: palette Lemon & Violet, card chamfered, griglia prospettica viola, CRT scanlines leggerissime, header tech (`AUDIO_LINK // SPOTIFY` / `ENV_HUD // CITTÀ` + `DD/MM/YY`), corner brackets gialli sulla copertina, EQ viola→lemon e dettagli meteo Open-Meteo (**umidità % e vento km/h**).
  - **`Outrun Sunset`**: cielo viola scuro, sole synthwave a righe sfumato (giallo → arancio → fucsia `#FF2A85`), linea orizzonte ciano `#00F0FF`, griglia prospettica animata fucsia (preservando sempre lo sfondo personalizzato dell'utente in Ambient se impostato), orario gigante con glow ciano e barra glass in basso.
  - **`Vapor Neon`**: sfondo radiale viola/magenta scuro, **copertina album a disco vinile circolare rotante** con foro centrale e anello neon fucsia luminoso in Modalità Musica, EQ ciano→fucsia, e orario pulito con linea neon fucsia + pillola meteo arrotondata in Ambient.
- **Tab Ventole — Controllo Globale 1-Clic & Rinomina Manuale (`FansView`, `FanPresets` & `FanControllerService`)**:
  - Aggiunta la barra **"Controllo Globale (Tutte le ventole)"** con 5 preset istantanei per tutti i canali insieme: **Silenziosa**, **Bilanciata**, **Performance**, **Full Speed (100%)** e **BIOS Auto** (ripristino immediato controllo BIOS), mantenendo la personalizzazione indipendente per ogni singola ventola.
  - Aggiunta la **rinomina manuale** di ogni canale ventola (pulsante ✏️ *Rinomina* con conferma Invio/Salva e pulsante *Nome originale*), persistita in `config.json` (`Fans.CustomNames`).
- **Traduzioni & Test**: aggiornati `Strings.it.xaml` e `Strings.en.xaml` (parità 100%) e portati gli unit test a **110/110** verdi.

---

## [0.4.2] — 2026-12-17 *(Patch — Fix cambio colore ARGB, copertine Spotify SMTC & gestione tasto Home)*
### Correzioni & Miglioramenti
- **Fix cambio colore LED ARGB (`ArgbView.xaml` & `OpenRgbService`)**:
  - Risolto il binding errato `RelativeSource AncestorType=UserControl` sui quadrati colore preset e sul pulsante **Test LED (R/G/B)** (che puntava a `MainViewModel` invece che ad `ArgbViewModel` → ora legato a `ElementName=ArgbRoot`).
  - Aggiunti **slider R / G / B live (0–255)** + 12 preset colore e sveglia immediata (`SemaphoreSlim`) del loop `OpenRgbService` così il cambio colore si applica istantaneamente su RAM e ventole (inclusi gli override per dispositivo).
- **Fix copertine album Spotify (`MediaSmtcService` & `LcdFrameRenderer`)**:
  - Risolto il bug di cache in `LcdFrameRenderer.EnsureAlbumArtCached` che bloccava permanentemente la copertina su `null` quando Spotify pubblicava titolo/artista prima della miniatura.
  - Aggiunti `stream.Seek(0)`, selezione automatica della sessione attivamente in riproduzione (`SessionsChanged`, priorità a Spotify rispetto a tab browser inattivi) e retry limitati (`500 ms / 1.2 s / 2.5 s`) per agganciare le copertine caricate in ritardo da Spotify senza polling continuo.
- **Gestione tasto `Home` nella finestra principale (`MainWindow.xaml.cs`)**: impedito allo `ScrollViewer` WPF di intercettare il tasto `Home` fuori dai campi di testo quando WoofDisplayHub è in primo piano.

---

## [0.4.1] — 2026-12-17 *(Patch — Fix OpenRGB Direct mode su ASUS X670E & dispositivi multi-zona)*
### Correzioni Critiche
- **Fix ID pacchetti OpenRGB SDK (`SetCustomMode = 1100` vs `UpdateMode = 1101`)**: corretti i due ID pacchetto che risultavano invertiti in `OpenRgbSdkClient`, impedendo ai controller rimasti in `Rainbow` (come la scheda madre `ASUS TUF GAMING X670E-PLUS`) di passare in modalità `Direct`.
- **Attivazione `Direct` affidabile**: invio standard di `NET_PACKET_ID_RGBCONTROLLER_SETCUSTOMMODE (1100)` con payload vuoto seguito da `NET_PACKET_ID_RGBCONTROLLER_UPDATEMODE (1101)` (protocollo negoziato esplicitamente a v3), con filtro dei pacchetti asincroni `DEVICE_LIST_UPDATED (100)` durante l'handshake.
- **Parser multi-zona & isolamento errori per dispositivo**: aggiunto supporto completo alle zone/segmenti/flag v3–v5 (`ZoneCount` e fallback somma LED di zona), e `try/catch` indipendente per ciascun controller nel loop `UpdateLeds (1050)` di `OpenRgbService` così un errore su un dispositivo non blocca mai gli altri.
- **Diagnostica visiva nella tab LED ARGB**: ogni controller ora mostra `[#Index] Nome — N LED — M Zone — Modalità attiva` per verificare a colpo d'occhio i 120+ LED e lo stato `Direct`.

---

## [0.4.0] — 2026-12-17 *(Modifica principale — Nuovo System HUD 320×240, Fix RAM, Auto-Switch 3 Priorità & OpenRGB Pro)*
### Nuove Funzionalità & Correzioni
- **Nuovo System HUD edge-to-edge 320×240 (Modalità 1 — Gaming & Risorse)**:
  - Rimossa la barra superiore per sfruttare tutti i 320×240 pixel (`padding 4px`, `gap 4px`) con palette **Lemon & Violet** (`#120E1B` / `#1C152B` / `#F4F738` / `#B56BFF`) e supporto completo a **Clean & Modern** (archi lisci con cap tondi) e **Cyberpunk** (angoli smussati con tacche neon, archi e barra RAM segmentati con glow).
  - **Riga superiore (`140px`)**: due grandi card 50/50 **GPU** (sinistra) e **CPU** (destra) con grandi archi a semicerchio (`165°–375°`, `r=52px`, spessore `11px`), `%` utilizzo in alto a destra e temperatura `°C` + `CELSIUS` grande al centro.
  - **Riga inferiore (`88px`)**: card **FPS** (`82px`), card **RAM** (`134px`, GB usati/totali + barra spessa + `%` grande) e card **Orario / Meteo / Data** (`88px`, `HH:mm`, icona meteo vettoriale + `°C` Open-Meteo e data in formato `DD/MM/YY`).
- **Fix definitivo RAM bloccata a 0% (`SystemMemoryReader`)**: sostituito il rilevamento primario con l'API nativa Win32 **`GlobalMemoryStatusEx`** (`kernel32.dll`) a overhead quasi nullo, garantendo valori sempre esatti e identici al Task Manager di Windows.
- **Auto-Switch & Stile a 3 Priorità configurabili**:
  - Ordine di default `P1: Gioco → Gaming & Risorse`, `P2: Musica (SMTC) → Now Playing`, `P3: Idle → Ambient & Meteo`, completamente riordinabile in UI tramite frecce Su/Giù con toggle per regola e persistenza in `config.json`.
  - Rilevamento gioco rafforzato (esclusi `explorer.exe`, `dwm.exe`, browser, `WoofDisplayHub` e overlay) con **debounce configurabile** (default `4s`) per evitare sfarfallii su Alt+Tab, e **stato live** in UI (*"Attivo: Priorità 1 — Gioco (nome.exe)"* / *"Priorità 2 — Musica (Spotify)"* / *"Priorità 3 — Idle"*).
- **Fix, Auto-Avvio & Diagnostica LED ARGB (OpenRGB SDK)**:
  - Attivazione automatica della modalità **`Direct`** via `PacketUpdateMode (1100)` alla connessione e prima di `UpdateLeds` (con fallback `SetCustomMode`), fondamentale per schede madri ASUS X670E e RAM DDR5.
  - Banner di diagnostica automatica per **Illuminazione dinamica di Windows 11** (`HKCU\Software\Microsoft\Lighting\AmbientLightingEnabled == 1`) con pulsante rapido per aprire `ms-settings:personalization-lighting`, più rilevamento di software RGB concorrenti (`LightingService`, `ArmouryCrate`, `iCUE`, `SignalRGB`, `LGHUB`, `RazerSynapse`).
  - Visualizzazione della modalità attiva per ogni dispositivo + pulsante **"Test LED (R/G/B)"** per ciascun controller.
  - Opzione **Auto-avvio OpenRGB in background** (`--startminimized --server`) con selettore percorso `OpenRGB.exe` e pulsante di avvio manuale.

---

## [0.3.0] — 2026-12-17 *(Modifica principale — Rebranding WoofDisplayHub, Nuova Icona, Temi & Lingua Live)*
### Nuove Funzionalità & Restyling
- **Rebranding completo in `WoofDisplayHub`**: aggiornati titolo finestra, header della sidebar, System Tray, scheda *Informazioni*, metadati dell'eseguibile (`Product` / `AssemblyTitle`) e attività di avvio automatico (`WoofDisplayHub_AutoStart` con pulizia della vecchia voce).
- **Migrazione trasparente & Compatibilità Auto-Updater**: al primo avvio copia automaticamente `%AppData%\WoofDisplayManager\config.json` in `%AppData%\WoofDisplayHub\config.json` senza perdere nessuna impostazione; l'auto-updater resta compatibile al 100% con le installazioni `v0.2.x`.
- **Nuova icona ufficiale `WoofDisplayHub`**: aggiunte `Assets/WoofDisplayHub.png` (angoli arrotondati trasparenti) e `Assets/WoofDisplayHub.ico` multi-risoluzione (`16×16`, `32×32`, `48×48`, `64×64`, `128×128`, `256×256`), applicate a eseguibile, finestra principale, System Tray, sidebar e sezione Info.
- **Nuovo Tema Predefinito "Lemon & Viola" (`Lemon & Violet`)**: palette scura notte viola (`#120E1B` / `#1C152B` / `#241B38`, bordi `#3A2C59`) con accenti **Giallo Lemon** (`#F4F738` / `#FFE838`), testo scuro `#120E1B` ad alto contrasto sui pulsanti primari gialli, accenti secondari **Viola Ametista** (`#9D4EDD`), grafico ventole coordinato (griglia viola, curva gialla con glow viola/lemon) e colore accento di default del display LCD impostato a `#F4F738`.
- **7 Temi selezionabili istantaneamente a runtime (zero riavvio, zero leak)**: *Lemon & Viola* (default), *Scuro (Dark)*, *Chiaro (Light)*, *Sistema (Windows)*, *AMOLED (Pitch Black)*, *Midnight (Blu Notte)* e *Woof Cyber*.
- **Localizzazione istantanea Italiano / English (`Strings.it.xaml` / `Strings.en.xaml`)**: cambio lingua a runtime senza riavviare l'app, incluso il menu contestuale della System Tray.
- **Impostazioni riorganizzate & Pulsante dedicato (⚙️)**: pulsante *Impostazioni* sempre ancorato in basso nella sidebar, card ordinate per *Aspetto & Lingua*, *Sistema/Sensori/Aggiornamenti* (con intervallo sensori `500 / 1000 / 2000 ms`), *Display Hardware & Diagnostica* (con pulsante **Apri cartella config/log**) e *Informazioni*.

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
