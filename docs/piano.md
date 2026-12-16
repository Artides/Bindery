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

**Punto attuale.** I progetti di integrazione mostrano i file nativi delle piattaforme dichiarate e generano il progetto nativo del target compilato. Bindery 0.3.3 usa .NET 10 per la libreria e il motore MSBuild. La build Android redistribuisce gli artefatti Maven diretti e le transitive selezionate con `Use="maven"`. Il pacchetto `Bindery.Native` dichiara le dipendenze di dependency injection anche per i progetti senza MAUI. Il motore .NET avvia le toolchain native direttamente. Restano le verifiche manuali dei breakpoint Swift/Kotlin, la verifica su dispositivi fisici e i criteri di M5. Il [README](../README.md) descrive il flusso corrente.

## Dopo l'MVP — piattaforme delle integrazioni

- [x] La vista del progetto include i file nativi delle sole piattaforme dichiarate nei target framework. La generazione e il collegamento restano specifici per il framework compilato.
- [x] Suite con 126 test, inclusi i controlli separati di visibilità e aggiornamento, gli errori del generatore e la conservazione degli handler durante la rimozione e il ripristino della piattaforma.
- [x] Build e pack con Bindery.Native 0.3.3 locale e cache isolata. La libreria solo iOS produce le risorse Xcode, quella solo Android produce il bridge AAR. Nella libreria multipiattaforma la prima build con `-f net10.0-ios` genera solo Xcode e il pack completo separa gli artefatti per framework.
- [x] Valutazione MSBuild con `DesignTimeBuild=true` sulle due librerie a target singolo. I file residui della piattaforma esclusa restano fuori da `None` e `UpToDateCheckInput`.

## Dopo l'MVP — redistribuzione Maven (versione 0.3.3)

- [x] Suite con 115 test, inclusa la selezione degli artefatti Maven diretti e transitivi.
- [x] Pack di `Bindery.Native` e `Contoso.Greeter`. Il pacchetto Greeter contiene Markwon e CommonMark e usa il binding NuGet per AndroidX Annotation.
- [x] Build Android Release di Greeter Consumer con R8 dal feed locale.

## Dopo l'MVP — compatibilità .NET 10 (versione 0.3.1)

- [x] Suite .NET 10 su macOS con 115 test, inclusa la compilazione del C# generato.
- [x] Pack di `Clover.Bindery` e `Contoso.Greeter` per .NET 10, iOS e Android. Il manifest NuGet include le dipendenze DI per tutti e tre i target.
- [x] Build di Greeter Consumer senza MAUI per simulatore iOS e Android, con le dipendenze DI risolte tramite il pacchetto di integrazione.
- [x] Build dell’esempio Battery con MAUI per simulatore iOS e Android, con il runtime predefinito dei workload.

## Dopo l'MVP — integrazione nella build (versione 0.3.0)

- [x] Prima build parallela di una libreria pulita con un riferimento a `Bindery`, inclusi i target iOS e Android
- [x] Migrazione da 0.2.0 e da configurazione JSON a `Bindery.xml`
- [x] Rigenerazione dopo modifiche al contratto e ricostruzione dei progetti nativi mancanti, con handler preservati e diff Git pulito alla seconda build
- [x] Risoluzione Maven dopo il restore e riutilizzo dei binding NuGet già ripristinati. Pack di Greeter e build dell’app consumer Android in Release con R8
- [x] Build dell’app consumer iOS per simulatore in Debug e Release
- [~] Pack di Bindery e di Greeter per iOS e Android su macOS con il motore .NET e senza script di avvio nel NuGet. Verifica Android su Windows ancora da eseguire.

## Dopo l'MVP — metodi sincroni e avvio prima del contenitore (9 dicembre 2026, versione 0.2.0)

Nati dal primo pacchetto reale con un SDK vendor di telemetria: l'SDK va inizializzato sul main thread al lancio, prima del contenitore, e il percorso dei crash non può aspettare il thread pool.

- [x] Metodi sincroni nei `[NativeService]` (D6 rivista): messaggio `call`, handler eseguito sul thread del chiamante, anche con `[MainThread]`; BND1003 resta per `ValueTask` e per i `[ManagedService]`, BND1016 per il `CancellationToken`
- [x] `BinderyHost.Start()` e `services.AddBindery(host)` (D22); un secondo bridge nello stesso processo solleva `InvalidOperationException`
- [x] Unit test: analizzatore, file di riferimento dei tre generatori, messenger (`SynchronousCallTests`)
- [x] Self-test `synchronous` nell'esempio Greeter, con l'host avviato prima del contenitore e chiamate sincrone dal main thread: simulatore iOS (Debug)
- [x] Lo stesso self-test su emulatore Android (Pixel_7, API 33, Debug)
- [ ] Release e NativeAOT dei metodi sincroni; self-test dell’app consumer sul simulatore per la versione corrente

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

- [x] Un XCFramework statico e uno dinamico sono usati dall’handler. Xcode risolve e compila il prodotto SwiftPM `RealModule`
- [~] Un’app separata ripristina il pacchetto di integrazione e passa i self-test sul simulatore. Per il dispositivo è stata verificata la compilazione
- [x] Il privacy manifest del modulo e quello dell’SDK dinamico sono presenti nel bundle compilato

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
- [ ] Diagnostica BND3001 per un target iOS su una macchina Linux reale
- [ ] Breakpoint in Swift (Xcode, attach al processo) e in Kotlin (Android Studio, attach al processo) durante il debug dell'app .NET (M4, assunzione 7)
- [ ] Self-test su un telefono Android fisico arm64, Debug e Release (M4)
