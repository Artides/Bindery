# Bindery — Piano di implementazione e avanzamento

Roadmap del [design](design.md) (§7), con lo stato di ogni criterio. L'MVP coincide con M4. Aggiornare questo file alla chiusura di ogni criterio; il dettaglio delle verifiche sta nelle note di esito di ogni milestone.

Legenda: `[x]` completato e verificato · `[~]` completato con una riserva (vedi nota) · `[ ]` da fare.

## Stato

| Milestone | Stato | Esito |
| --- | --- | --- |
| M0 — Spike interop | ✅ Completata | [m0-esito.md](m0-esito.md) |
| M1 — Fetta verticale iOS | ✅ Completata | [m1-esito.md](m1-esito.md) |
| M2 — Comunicazione completa iOS | ✅ Completata, una decisione aperta | [m2-esito.md](m2-esito.md) |
| M3 — Dipendenze e packaging iOS | ✅ Completata, due verifiche manuali | [m3-esito.md](m3-esito.md) |
| M4 — Android (fine dell'MVP) | ✅ Completata, una verifica manuale e un criterio da confrontare col prompt | [m4-esito.md](m4-esito.md) |
| M5 — Consolidamento | 🚧 **Prossima** | — |

**Punto attuale:** il 9 dicembre 2026 sono entrati i metodi sincroni e `BinderyHost` (versione 0.2.0, vedi sotto). M4 chiusa il 3 dicembre 2026: l'MVP gira su iOS e Android, da sorgenti e da pacchetto. Restano i breakpoint Swift/Kotlin (manuale) e il confronto con gli otto punti della Definition of Success. Prossima: M5.

## Dopo l'MVP — metodi sincroni e avvio prima del contenitore (9 dicembre 2026, versione 0.2.0)

Nati dal primo pacchetto reale con un SDK vendor di telemetria: l'SDK va inizializzato sul main thread al lancio, prima del contenitore, e il percorso dei crash non può aspettare il thread pool.

- [x] Metodi sincroni nei `[NativeService]` (D6 rivista): messaggio `call`, handler eseguito sul thread del chiamante, anche con `[MainThread]`; BND1003 resta per `ValueTask` e per i `[ManagedService]`, BND1016 per il `CancellationToken`
- [x] `BinderyHost.Start()` e `services.AddBindery(host)` (D22); un secondo bridge nello stesso processo solleva `InvalidOperationException`
- [x] Unit test: analizzatore, file di riferimento dei tre generatori, messenger (`SynchronousCallTests`)
- [x] Self-test `synchronous` nell'esempio Greeter, con l'host avviato prima del contenitore e chiamate sincrone dal main thread: simulatore iOS (Debug)
- [x] Lo stesso self-test su emulatore Android (Pixel_7, API 33, Debug)
- [ ] Release e NativeAOT dei metodi sincroni; pacchetto consumer (`run-sim.sh … Consumer`) da rifare con 0.2.0

## Dopo l'MVP — `add android` come MAUI (9–10 dicembre 2026)

Le dipendenze NuGet seguono la regola di .NET MAUI: solo quelle dirette, come versioni minime, il resto transitivo (design §6.4).

- [x] `PackageReference` solo per ciò da cui gli artefatti incorporati dipendono direttamente
- [x] Ciò che si raggiunge solo attraverso pacchetti NuGet non viene né riferito né incorporato (varianti `-jvm`, BOM)
- [x] I vincoli dei BOM non contano come dipendenze
- [x] Scartati: riferire tutta la chiusura, allineare le versioni dai nuspec (`Align`), scegliere la versione più bassa che soddisfa Maven
- [x] Central Package Management: con `ManagePackageVersionsCentrally` i riferimenti non portano versione e quelle generate valgono solo per i pacchetti che `Directory.Packages.props` non fissa (prima NU1008)
- [ ] Aperto: la verifica dei POM (`VerifyDependencies="false"`) resta a carico del progetto

## Decisioni aperte

- [x] **Contropressione degli eventi** (da M2): decisa il 3 dicembre 2026, **resta lo scarto** di §4.3. Nessun cambio di protocollo; chi ha produttori a raffica alza `EventBufferCapacity`, e il primo scarto di ogni flusso produce un avviso su `ILogger`. Il criterio M2 resta `[~]` per scelta. Vedi [m2-esito.md](m2-esito.md#punti-da-decidere).
- [x] **Push in MAUI** (da M2): decisa il 3 dicembre 2026, si accetta. Su iOS le push restano una riga per hook nel `MauiUIApplicationDelegate`; va scritto nella guida (M5).
- [ ] **Definition of Success** (da M4): gli otto punti stanno nel prompt originale, che non è nel repository. Va riportato l'elenco (in `design.md` o qui) per spuntarli contro l'esempio Greeter, che usa già SDK reali (Markwon da Maven, swift-numerics da SPM).

## M0 — Spike interop ✅

- [x] 10.000 messaggi C# → Swift → C# identici: Debug sul simulatore, Release CoreCLR, `PublishAot`
- [~] Release e NativeAOT su **dispositivo**: compilano e linkano; esecuzione da verificare a mano (nessun dispositivo collegato)
- [x] Callback `[UnmanagedCallersOnly]` dal main thread e da un thread in background
- [x] Due framework Swift (core e modulo), registrazione tramite funzione C
- [x] Class library non-binding impacchettata e consumata da un'app separata (con correzione dell'assunzione 3)
- [x] Variante statica: non necessaria, la dinamica funziona
- [x] Android API 28 e API 37: C# → Kotlin e callback con `RegisterNatives`, Debug e Release con trimming e R8
- [x] Nota di esito: D1–D5 confermate, si prosegue

## M1 — Fetta verticale iOS ✅

- [x] Da un clone pulito `dotnet build` genera Swift e C#, compila framework e app; il proxy restituisce il valore dell'handler
- [x] Cambiare la firma nel contratto fa fallire la compilazione Swift
- [x] Errore dell'handler → `NativeServiceException` con lo stesso codice; stub → `NativeMethodNotImplementedException`
- [x] BND1001 per un tipo non supportato, BND1003 per un metodo sincrono
- [x] Unit test: codec C# per ogni tipo, protocollo, correlazione, IR e codice generato contro file di riferimento
- [~] `PublishAot` e `TrimMode=full` senza avvisi: verificato in compilazione; esecuzione NativeAOT su dispositivo da fare a mano
- [~] BND3001 sul target iOS fuori da macOS: verificato simulando l'host (`-p:BinderyHostIsMac=false`), non su una macchina Linux

## M2 — Comunicazione completa iOS ✅

- [~] 1.000 eventi completi e in ordine: passa con `EventBufferCapacity` ≥ 1.000; con il valore predefinito (64) un produttore a raffica perde eventi → decisione aperta
- [x] La cancellazione ferma il flusso nativo; un errore nativo chiude il flusso con l'eccezione corrispondente
- [x] Il token cancellato arriva all'handler Swift; `OperationCanceledException` in C#
- [x] 100 richieste concorrenti, ciascuna con la propria risposta
- [x] Servizio inverso chiamato da Swift durante una richiesta, con risultato o errore tipizzato
- [x] View controller presentato tramite il contesto, da app MAUI e da app .NET for iOS
- [x] Hook di apertura URL consegnato; nell'app MAUI lo registra `UseBinderyLifecycle()` in `MauiProgram`
- [x] `[MainThread]` eseguito sul main thread
- [x] Chiudere il contenitore DI con richieste pendenti produce `ObjectDisposedException`
- [x] 100.000 messaggi senza crescita della memoria oltre la soglia
- [x] Test Swift di codifica e decodifica per ogni riga della tabella dei tipi

## M3 — Dipendenze e packaging iOS ✅

- [x] `dotnet bindery add ios` importa un XCFramework statico e uno dinamico, usati dall'handler; una dipendenza Swift Package Manager (swift-numerics `RealModule`) viene risolta e compilata
- [~] `dotnet pack` produce i pacchetti; un'app separata con il solo `PackageReference`, senza CLI, compila e passa i self-test sul simulatore (Debug e Release); per dispositivo compila, l'esecuzione è da verificare a mano
- [x] `init`, `generate`, `sync`, `add`, `doctor` come Global Tool (`--tool-path`) e Local Tool (manifest), con `--project`, `--framework`, `--configuration`, `--platform`, `--verbose`, `--output`
- [x] `--dry-run` non scrive alcun file
- [x] `sync` confronta i contratti con git: elenca servizi, metodi e DTO aggiunti, rimossi o modificati, segnala i breaking change (BND5007, `--fail-on-breaking`) e gli handler da aggiornare; i file utente restano identici
- [x] `doctor` segnala con BND5xxx l'assenza di Xcode, workload o JDK, e un Xcode di versione sbagliata (BND5006)
- [x] Il privacy manifest del modulo (e quello dell'SDK dinamico) è nel bundle dell'app compilata
- [~] `dotnet pack` su Linux fallisce con BND3002: verificato simulando l'host (`-p:BinderyHostIsMac=false`), non su una macchina Linux

## M4 — Android (fine dell'MVP) ✅

- [~] La suite di M1–M3 passa su Android: API 37 Debug e Release (trim full + R8), API 28 Release, API 33 per MAUI e consumer; su emulatori arm64, il telefono fisico è da provare a mano
- [x] AAR locale, JAR locale e artefatto Maven (Markwon) con dipendenza transitiva AndroidX mappata su NuGet, senza classi duplicate (R8 passa)
- [x] Ritorno da un'attività esterna e richiesta di un permesso tramite il contesto, senza codice nell'app; nell'app MAUI `UseBinderyLifecycle()` inoltra i nuovi intent
- [x] Un solo pacchetto prodotto su macOS, consumato da un'app separata su entrambe le piattaforme (emulatore Android e simulatore iOS)
- [ ] Verifica manuale: breakpoint in Swift e in Kotlin durante il debug dell'app .NET (vedi "Verifiche manuali in sospeso")
- [ ] Gli otto punti della Definition of Success dimostrati da un esempio con un SDK reale: l'esempio c'è, manca l'elenco dei punti (vedi "Decisioni aperte")

## M5 — Consolidamento

- [ ] Due pacchetti Bindery convivono nella stessa app su entrambe le piattaforme
- [ ] Lo stesso SDK portato da due pacchetti produce BND4004; con il pacchetto carrier la build passa
- [ ] Modalità con SDK fornito dal consumatore, incluso il linkage statico su iOS
- [ ] Verifica manuale: validazione App Store Connect (privacy manifest nel report) e controllo delle pagine da 16 KB di Google Play
- [ ] Documentazione: guida introduttiva, riferimento di contratti e tipi, guida al packaging, diagnostiche, risoluzione dei problemi; due esempi, con e senza MAUI

## Verifiche manuali in sospeso

- [ ] Esecuzione su un iPhone fisico: Release CoreCLR e NativeAOT (M0, M1), e l'app consumer dei pacchetti (M3)
- [ ] BND3001 / BND3002 su una macchina Linux reale (M1, M3)
- [ ] Breakpoint in Swift (Xcode, attach al processo) e in Kotlin (Android Studio, attach al processo) durante il debug dell'app .NET (M4, assunzione 7)
- [ ] Self-test su un telefono Android fisico arm64, Debug e Release (M4)
