# Bindery — Design architetturale

Dec 3, 2026 · @Claudio

> **Revisione del 9 dicembre 2026.** D6 è rovesciata: i contratti ammettono metodi sincroni, eseguiti sul thread del chiamante (messaggio `call`, §3.1 e §4.3), anche con `[MainThread]`. Nuova D22: `BinderyHost` avvia il bridge prima del contenitore DI (§4.4). Il protocollo resta v1 e l'ABI resta 1: le aggiunte sono compatibili, ma un modulo con metodi sincroni richiede il core 0.2.0.
>
> **Revisione del 3 dicembre 2026, dopo M0.** Decisioni del committente: Mono è ritirato e Bindery usa solo CoreCLR (e NativeAOT dove indicato); il `.xcodeproj` generato sta nel repository git; l'unico versionamento dei contratti è quello di git, quindi `bindery.snapshot.json` è eliminato e `sync` confronta i contratti con la revisione git di riferimento. Gli esiti di M0 sono in [m0-esito.md](m0-esito.md) e hanno aggiornato le assunzioni 2–6 e il rischio R2; quelli di M1 in [m1-esito.md](m1-esito.md) (tra l'altro: solo arm64, scene lifecycle obbligatorio con iOS 27); quelli di M2 in [m2-esito.md](m2-esito.md), con una contraddizione aperta tra §4.3 (scarto degli eventi) e il criterio dei 1.000 eventi; quelli di M3 in [m3-esito.md](m3-esito.md) (CLI, dipendenze vendor e SPM, pacchetti consumati da un'app separata).

## Premessa e fatti verificati

Bindery è realizzabile su .NET 11 con un punto di interop fisso molto piccolo: tre operazioni per piattaforma (inizializza, invia, ricevi), cioè due funzioni C e una callback su iOS e una classe Kotlin con un solo metodo nativo su Android. Tutto il resto è generato dai contratti C#. Il rischio è concentrato nel linking Swift su iOS e nel packaging NuGet degli artefatti Apple: per questo M0 precede ogni altra attività.

Questo documento è un design, non un'implementazione. I frammenti di codice servono solo a fissare firme e formati.

### Stato di .NET 11 verificato sulla documentazione

| Tema | Fatto verificato | Fonte |
| --- | --- | --- |
| Runtime mobile | CoreCLR è l'unico runtime supportato su Android, iOS, tvOS e Mac Catalyst. Mono non è supportato: `UseMonoRuntime=true` produce l'errore NETSDK1242. | [What's new MAUI 11](https://learn.microsoft.com/en-us/dotnet/maui/whats-new/dotnet-11?view=net-maui-11.0), [release notes dotnet/macios](https://github.com/dotnet/macios/wiki/.NET-11-release-notes) |
| Esecuzione su iOS | Nessun JIT. Composite ReadyToRun (parziale in Debug, completo in Release) più interprete CoreCLR sempre attivo per il codice non precompilato. | [Runtimes and compilation](https://learn.microsoft.com/en-us/dotnet/maui/deployment/runtimes-compilation?view=net-maui-11.0) |
| Esecuzione su Android | Debug: CoreCLR + JIT. Release: composite ReadyToRun parziale + JIT, trimming attivo. | [Runtimes and compilation](https://learn.microsoft.com/en-us/dotnet/maui/deployment/runtimes-compilation?view=net-maui-11.0) |
| NativeAOT | Alternativa opt-in solo in publish (`PublishAot`). Sperimentale su Android. | [Runtimes and compilation](https://learn.microsoft.com/en-us/dotnet/maui/deployment/runtimes-compilation?view=net-maui-11.0) |
| Versioni minime | iOS 15.0, Mac Catalyst 17.0, Android API 24. Android x86 non supportato, arm32 sì. | [release notes dotnet/macios](https://github.com/dotnet/macios/wiki/.NET-11-release-notes), [Android API 24](https://learn.microsoft.com/en-us/dotnet/core/compatibility/maui/11/android-minimum-api-level) |
| Toolchain Apple | Xcode 27.2. **Verificato in M0:** il workload iOS 27.2.11039 rifiuta Xcode 27.1 con un errore esplicito. La pagina MAUI cita ancora Xcode 26.4. | [release notes dotnet/macios](https://github.com/dotnet/macios/wiki/.NET-11-release-notes) |
| Callback da nativo a managed | Le API di embedding Mono sono rimosse. La via indicata è `[UnmanagedCallersOnly]` con puntatori a funzione C#. | [release notes dotnet/macios](https://github.com/dotnet/macios/wiki/.NET-11-release-notes) |
| Lifecycle iOS | Le app compilate con Xcode 27 devono adottare il lifecycle basato su UIScene. | [release notes dotnet/macios](https://github.com/dotnet/macios/wiki/.NET-11-release-notes) |

### Conseguenze sul prompt

- **Segnalazione su §4 (Compile Time First).** L'affermazione "su iOS il codice è sempre compilato AOT" non è più esatta in .NET 11: il default è ReadyToRun più interprete. Il requisito viene riformulato così: nessuna reflection e nessun codice dinamico, compatibilità con `TrimMode=full` e con NativeAOT, verificata in CI.
- **Runtime supportati dall'MVP.** CoreCLR su iOS e Android. NativeAOT su iOS è testato in CI da M1. NativeAOT su Android è best effort finché resta sperimentale. Mono è fuori perimetro perché non esiste su .NET 11.
- **Requisito Xcode.** Dato il conflitto tra le fonti, `doctor` legge la versione richiesta dal workload installato invece di usare un valore fisso.
- **Segnalazione su §6.4 (Code Generation).** Il prompt elenca un Incremental Source Generator per il codice C#. Questo design non lo usa: l'Engine, che serve comunque per scrivere i file Swift e Kotlin, genera anche il C# come file in `obj/` (D14). Un secondo host di analisi dentro il compilatore raddoppierebbe packaging e test senza dare nulla al consumatore, che vede solo l'interfaccia del contratto. Il costo: le diagnostiche BND1xxx compaiono alla build e non durante la digitazione.
- **Segnalazione su §4 (Extensible Architecture) e §6.1 (Runtime).** I punti di estensione sono previsti ma non costruiti: il trasporto vede solo byte e i codec sono codice generato, quindi un codec nuovo si aggiunge nei generatori (D19). Non esiste un'interfaccia di codec a runtime. BinaryMessenger, MethodChannel, EventChannel e MessageDispatcher sono ruoli interni del Runtime, non API pubbliche.

### Assunzioni dichiarate

Ogni assunzione è chiusa da uno spike indicato nel registro dei rischi.

1. Un P/Invoke verso un framework dinamico, risolto per nome, funziona su CoreCLR iOS e su NativeAOT. **Vera sul simulatore (M0);** NativeAOT compila e linka per dispositivo, l'esecuzione su dispositivo resta da verificare.
2. Java.Interop in .NET 11 permette di registrare metodi nativi con puntatori a funzione. **Vera (M0):** `JniEnvironment.Types.RegisterNatives(JniObjectReference, ReadOnlySpan<JniNativeMethod>)`.
3. ~~`dotnet pack` impacchetta i `NativeReference` di una class library non-binding nel sidecar `.resources`.~~ **Falsa (M0):** il workload crea il sidecar solo nei binding project. `Bindery.NativeResources.targets` chiama direttamente il task `CreateBindingResourcePackage`; da lì in poi `pack` e il consumo funzionano senza altro (R2).
4. La toolchain Swift di Xcode 27 espone `@_cdecl` o l'equivalente ufficiale `@c`. **Vera (M0):** Swift 6.4 supporta `@c`.
5. I pacchetti NuGet di Kotlin stdlib e kotlinx.coroutines sono disponibili per `net11.0-android`. **Vera:** stdlib in M0 (`Xamarin.Kotlin.StdLib`), coroutines in M4 (`Xamarin.KotlinX.Coroutines.Android` 1.10.2.3, dipendenza di `Bindery`).
6. .NET for Android applica con R8 il file `proguard.txt` contenuto negli AAR. **Vera (M0).**
7. Il debugger Java e il debugger .NET si agganciano insieme allo stesso processo Android su CoreCLR.
8. `add` può leggere in modo automatico il pacchetto NuGet che .NET for Android suggerisce per un artefatto Maven (errore XA4242 della verifica delle dipendenze Java). **Vera (M4), in altra forma:** `add` non interpreta l'errore ma legge la stessa mappa (`microsoft-packages-*.json`, dalla cache del workload o da aka.ms). La versione NuGet non è quella Maven: si sceglie la stabile più alta con la stessa major ([m4-esito.md](m4-esito.md)).

## 1. Sintesi delle decisioni

Le righe marcate **\[DV\]** chiudono un punto "Da valutare" del prompt; le alternative sono confrontate nelle sezioni indicate.

| # | Decisione | Alternativa scartata | Motivazione |
| --- | --- | --- | --- |
| D1 | **\[DV\]** iOS, da .NET a Swift: funzioni C esportate direttamente da Swift (`@_cdecl`/`@c`), chiamate con `LibraryImport`. | Shim Objective-C. | Nessun registrar, nessun binding, un linguaggio in meno nel bridge. Lo shim resta il ripiego se lo spike fallisce (§3). |
| D2 | **\[DV\]** iOS, da Swift a C#: puntatori a funzione verso metodi `[UnmanagedCallersOnly]`, consegnati una volta all'inizializzazione. | Delegate o block Objective-C esposti con un binding. | È la via indicata da dotnet/macios dopo la rimozione dell'embedding Mono; compatibile con trimming e NativeAOT. |
| D3 | **\[DV\]** iOS, linking: framework dinamici per il core e per ogni pacchetto di integrazione. Statico solo su richiesta. | Linking statico di default. | Una sola copia del core garantita dal linker dinamico, niente simboli Swift duplicati, privacy manifest nel bundle del framework (§3, §6). |
| D4 | **\[DV\]** Android, da C# a Kotlin: chiamate JNI scritte a mano con le primitive di Java.Interop verso una sola classe statica. | Binding generato del bridge. | Nessun wrapper generato, nessuna dipendenza dalla type map, superficie di tre metodi. |
| D5 | **\[DV\]** Android, da Kotlin a C#: un metodo `external` registrato con `RegisterNatives` verso `[UnmanagedCallersOnly]`. | Classe C# derivata da `Java.Lang.Object` che implementa un'interfaccia Java. | Simmetrico a iOS, nessun Java Callable Wrapper, nessuna libreria `.so` propria. |
| D6 | **\[DV\]** Un metodo che restituisce `Task`, `Task<T>` o `IAsyncEnumerable<T>` è asincrono; uno che restituisce `void` o un valore è **sincrono** ed è eseguito sul thread del chiamante (revisione del 9 dicembre 2026, §4.3). `ValueTask` e i metodi sincroni dei `[ManagedService]` producono BND1003. | Solo metodi asincroni (scelta iniziale); metodo sincrono come richiesta asincrona più attesa bloccante. | L'attesa bloccante va in deadlock quando chiamante e handler vogliono il main thread; l'esecuzione sul thread del chiamante no, ed è ciò che Swift e Kotlin fanno per le funzioni non `async`/`suspend`. |
| D7 | **\[DV\]** Eventi come metodo che restituisce `IAsyncEnumerable<T>`. | Eventi C#; metodo `Subscribe` che restituisce `IDisposable`. | Sottoscrizione, fine flusso, errore e cancellazione hanno già una forma; si mappa su `AsyncThrowingStream` e `Flow` (§5). |
| D8 | **\[DV\]** Target non supportati: stub generato che solleva `PlatformNotSupportedException`, registrato con `TryAdd`. | Solo eccezione; solo fallback obbligatorio. | Il default è esplicito e un fallback o un mock registrato dal consumatore vince senza configurazione (§4). |
| D9 | **\[DV\]** Mac Catalyst fuori dall'MVP, senza precluderlo. | Mac Catalyst nell'MVP. | Molti SDK non hanno la slice Catalyst; raddoppia la matrice di test. Su Catalyst vale lo stub di D8. |
| D10 | **\[DV\]** Licenza MIT. | Apache-2.0. | Allineata a .NET, MAUI e CommunityToolkit. Apache-2.0 aggiunge la concessione esplicita sui brevetti: se serve, è una questione aperta (§9). |
| D11 | Versioni minime: iOS 15.0, il minimo di .NET 11, e Android API 28. | Android API 24, il minimo di .NET 11. | Scelta del committente. Da API 26 i tipi data usano direttamente `java.time` (§5). |
| D12 | Service ID e Method ID sono nomi stabili: `<prefisso pacchetto>/<servizio>` e nome del metodo. | Identificatori numerici o hash. | Leggibili nel tracing JSON, stabili al riordino, collisioni evitate dal prefisso (§5). |
| D13 | Il codice di serializzazione è emesso direttamente dai generatori, nei tre linguaggi. | System.Text.Json con il suo source generator sul lato C#. | Formato identico e controllato nei tre linguaggi (decimal, date, enum); nessuna dipendenza aggiunta. |
| D14 | Un solo Engine analizza i contratti con Roslyn e genera C#, Swift e Kotlin. Build e CLI lo lanciano come processo separato. | Incremental Source Generator per il C#, più l'Engine per il nativo. | L'Engine serve comunque per scrivere i file nativi: un secondo host di analisi nel compilatore raddoppia packaging e test e può divergere dal primo (§4.1). |
| D15 | Progetto Apple generato come `.xcodeproj` con cartelle sincronizzate, compilato con l'item `XcodeProject`. | Solo Swift Package Manager. | `XcodeProject` richiede un `.xcodeproj`; produrre un framework dinamico da un package puro è fragile (§6). |
| D16 | Kotlin: codec generato su `org.json`, stdlib e coroutines dai pacchetti NuGet esistenti. | kotlinx.serialization; jar di Kotlin dentro l'AAR. | Zero dipendenze nuove e nessuna classe duplicata con i pacchetti AndroidX dell'app (§6). |
| D17 | Il codice in `Generated/` è rigenerato a ogni build ed escluso da git. Il `.xcodeproj` generato, invece, sta in git. Nessun file di snapshot: l'unico versionamento è git. | `Generated/` sotto controllo di versione; snapshot dei contratti. | Il contratto C# resta l'unica fonte; nessun diff rumoroso. Il `.xcodeproj` in git permette di aprire il progetto in Xcode senza una build (§6). |
| D18 | Un SDK nativo condiviso viaggia in un pacchetto NuGet "carrier" dedicato. | Ogni integrazione incorpora la propria copia. | Due copie dello stesso SDK rompono il dexing su Android e duplicano le classi Objective-C su iOS (§6). |
| D19 | Il runtime è un solo assembly: attributi, eccezioni, messaggistica e provider. Il pacchetto Bindery include anche gli strumenti di build. Nessuna API pubblica di canale o di codec. | Pacchetto Abstractions separato; interfacce pubbliche di messenger e codec. | I canali li usa solo il codice generato, e ogni API pubblica va versionata. Il punto di estensione per un codec futuro sono i generatori (§5.1). |
| D20 | Nessun timeout nel framework: chi vuole un limite annulla il `CancellationToken`. | Attributo `[NativeTimeout]` e timeout globale. | Duplicano la cancellazione, che ogni metodo ha già. |
| D21 | Tre progetti .NET: Runtime, Engine, Sdk, Maui. L'Engine è anche la CLI. | Un progetto per responsabilità (quattordici). | Le responsabilità restano come cartelle; un confine tra assembly serve solo dove cambia il target o la distribuzione (§4.1). |
| D22 | `BinderyHost.Start()` avvia il bridge senza contenitore DI; `services.AddBindery(host)` lo consegna poi al contenitore, che registra su di esso i propri moduli. Un solo bridge vivo per processo: il secondo avvio solleva `InvalidOperationException`. | Messenger creato solo dal contenitore; accesso statico globale al messenger. | Gli SDK vendor vanno inizializzati al lancio, prima che il contenitore esista; il core nativo è già unico per processo, quindi l'istanza esplicita lo rende visibile senza stato statico pubblico (§4.4). |

## 2. Analisi dell'esistente e posizionamento

Bindery riusa la catena di build che .NET offre già da .NET 9 e sostituisce solo la parte che oggi costa: il binding per singolo SDK. Rispetto a Native Library Interop elimina il binding project del wrapper e aggiunge contratti tipizzati, sincronizzazione e packaging.

### Confronto con le soluzioni disponibili

| Soluzione | Come funziona | Limite rispetto all'obiettivo | Cosa riusa Bindery |
| --- | --- | --- | --- |
| Binding Project tradizionali | Generano wrapper C# dell'intera API nativa. Su iOS serve una definizione API esplicita; Swift è raggiungibile solo se esposto a Objective-C. | Un progetto per SDK, da rifare a ogni versione; le dipendenze transitive vanno soddisfatte a mano. | Niente nel flusso. Possono coesistere nella stessa app. |
| [Native Library Interop](https://learn.microsoft.com/dotnet/communitytoolkit/maui/native-library-interop) | Wrapper nativo sottile scritto dallo sviluppatore, più binding del solo wrapper. | Resta un binding project per integrazione; su iOS va mantenuto `ApiDefinition.cs`; rende bene solo con tipi primitivi. | Lo stesso schema di build: progetto nativo compilato da `XcodeProject` e `AndroidGradleProject`. |
| Flutter Platform Channels | Messaggi binari su un messenger, con MethodChannel ed EventChannel sopra un codec. | Non tipizzati: nomi e argomenti sono stringhe e mappe. | La struttura a strati del runtime (§4). |
| Flutter Pigeon | Genera codice tipizzato per i due lati da una definizione Dart. | Schema in un linguaggio dedicato; nessuna integrazione con build e packaging .NET. | L'idea di contratto unico e handler che implementano un'interfaccia generata. |

### Item MSBuild esistenti: cosa coprono e cosa no

| Item | Copre | Non copre | Uso in Bindery |
| --- | --- | --- | --- |
| [`XcodeProject`](https://learn.microsoft.com/en-us/dotnet/ios/building-apps/build-items) (da .NET 9) | Compila un `.xcodeproj`, produce XCARCHIVE e XCFRAMEWORK e li aggiunge come `NativeReference`. Metadati: `SchemeName`, `Configuration`, `CreateNativeReference`, `OutputPath`; inoltra `Kind`, `Frameworks`, `SmartLink`. | Generazione del progetto; percorso del framework core proveniente da NuGet; diagnostica su host non macOS; controllo dei privacy manifest. | Riusato così com'è per compilare il progetto generato. |
| [`AndroidGradleProject`](https://learn.microsoft.com/dotnet/android/building-apps/build-items) (da .NET 9) | Compila un modulo Gradle e aggiunge gli AAR come `AndroidLibrary`. Metadati: `Configuration`, `ModuleName`, `OutputPath`, `CreateAndroidLibrary`; inoltra `Bind` e `Pack`. | Generazione del progetto e del wrapper; le dipendenze Maven del modulo non entrano nell'AAR; il default `Bind=true` va forzato a `false`. | Riusato con `Bind="false"` e `Pack="true"`. |
| [`AndroidMavenLibrary`](https://learn.microsoft.com/en-us/dotnet/android/binding-libs/advanced-concepts/android-maven-library) (da .NET 9) | Scarica un artefatto da Maven Central, Google o un URL, lo aggiunge come `AndroidLibrary` e scarica i POM per la verifica delle dipendenze. | Dipendenze transitive, da dichiarare una per una; repository che richiedono autenticazione. | Riusato per gli artefatti senza binding NuGet, con `Bind="false"`. |
| `AndroidLibrary` | Include JAR e AAR locali; `Bind="false"` li include senza binding, `Pack` li porta nel pacchetto. | Niente di rilevante. | Riusato per gli AAR locali: nessun fat AAR. |
| `AndroidIgnoredJavaDependency`, `AndroidAdditionalJavaManifest` | Completano la verifica delle dipendenze Java. | — | Scritti da `add` quando una dipendenza è soddisfatta in altro modo. |
| `NativeReference` | Collega XCFramework, framework e librerie statiche. | Trasporto nel pacchetto NuGet da una libreria non-binding (assunzione 3). | Riusato per gli SDK Apple locali. |

### Cosa aggiunge Bindery

- **Contratti tipizzati da C#** con proxy, DTO, dispatcher e codec generati per i tre linguaggi.
- **Un bridge generico per piattaforma**, scritto una volta nel framework. Il punto di interop fisso esiste, ma non cresce con il numero di SDK.
- **Generazione dei progetti nativi** e scaffolding non distruttivo degli handler.
- **Risoluzione delle dipendenze**: chiusura transitiva Maven, mappatura sui pacchetti NuGet esistenti, repository privati.
- **Sincronizzazione** con il confronto dei contratti rispetto a git e diagnostiche `BNDxxxx`.
- **Packaging**: target che iniettano gli item sopra, controllano l'host e trasportano metadati, privacy manifest e regole R8.

## 3. Meccanismo di interop

Il trasporto scambia solo buffer di byte opachi, nei due sensi, senza mai bloccare il chiamante. La superficie fissa è identica nelle due piattaforme: inizializza, invia, ricevi. Servizi, metodi e tipi vivono sopra, nel protocollo (§5).

### 3.1 Regole comuni

- **Proprietà dei buffer.** Chi chiama possiede il buffer; chi riceve lo copia prima di ritornare. Nessun puntatore sopravvive alla chiamata e non serve una funzione di rilascio. Lo zero-copy è rimandato insieme ai codec binari.
- **Nessuna attesa tra thread.** `send` accoda e ritorna; le risposte arrivano come messaggi nel verso opposto. L'unica eccezione è il messaggio `call` (metodo sincrono): il core esegue l'handler sul thread che ha chiamato `send` e consegna la risposta, tramite la stessa callback, prima che `send` ritorni. Il chiamante non aspetta mai un altro thread .NET né un task o una coroutine.
- **Rientranza.** Il bridge è full duplex: un handler può invocare un servizio inverso mentre è in esecuzione. Nessun lock è tenuto durante una chiamata che attraversa il confine.
- **Versione dell'ABI.** Un solo numero. Il provider C# lo passa all'inizializzazione e ogni modulo generato lo dichiara alla registrazione; il core rifiuta le combinazioni incompatibili con un errore esplicito.

### 3.2 Apple (prima piattaforma)

Superficie C fissa esportata dal framework `BinderyCore`:

```c
int32_t bnd_initialize(const bnd_host_t* host);   /* host->abi_version; host->on_message: void (*)(const uint8_t*, int32_t) */
void    bnd_send(const uint8_t* data, int32_t length);
```

Ogni pacchetto di integrazione esporta in più una sola funzione, `bnd_register_<modulo>()`, che registra i propri dispatcher nel core. La chiama l'estensione DI generata: niente reflection e niente scansione di classi.

**\[Da valutare\] Esposizione di Swift verso .NET**

| Alternativa | Pro | Contro |
| --- | --- | --- |
| **A. Funzioni C esportate da Swift** (`@_cdecl` o `@c`) — raccomandata | Un solo linguaggio; nessun registrar né binding; chiamata diretta con `LibraryImport`. | `@_cdecl` è un attributo non ufficiale; va verificato lo stato di `@c` nella toolchain (assunzione 4). |
| B. Shim Objective-C con funzioni C | Solo costrutti stabili. | Un file e un linguaggio in più; il core Swift deve esporsi a Objective-C. |
| C. Binding minimo di una classe Objective-C | Usa l'infrastruttura standard di .NET for iOS. | Dipende dal registrar e dal trimming dei tipi esportati; è il costo che il progetto vuole eliminare. |

B è il ripiego previsto se M0 mostra problemi con A. La superficie C non cambia tra A e B.

**\[Da valutare\] Richiamo da nativo a C#**

| Alternativa | Pro | Contro |
| --- | --- | --- |
| **A. Puntatori a funzione verso `[UnmanagedCallersOnly]`** passati in `bnd_initialize` — raccomandata | Indicata da dotnet/macios; nessuna allocazione di delegate; valida anche con NativeAOT. | Su iOS manca il JIT: M0 deve provare che il thunk di ingresso funziona in Debug e in Release. |
| B. Classe C# esportata a Objective-C tramite registrar | Meccanismo collaudato. | Richiede un binding e tipi esportati; più lento; sensibile al trimming. |
| C. Simboli esportati dal codice managed | Nessuna inizializzazione. | Disponibile solo con NativeAOT, che non è il default. |

**\[Da valutare\] Linking statico o dinamico**

| Aspetto | **Framework dinamici** — raccomandati | Librerie statiche |
| --- | --- | --- |
| Copie del core | Una, garantita dal linker dinamico e dall'unificazione NuGet. | Una solo se nessun pacchetto incorpora il core. |
| Simboli Swift duplicati | Esclusi: ogni pacchetto ha un modulo con nome univoco derivato dal PackageId. | Possibili se due pacchetti incorporano lo stesso codice. |
| Runtime Swift | Già nel sistema da iOS 12.2: con minimo iOS 15 non si incorpora nulla. | Uguale, ma il link finale dell'app deve trovare le librerie di compatibilità Swift: flag aggiuntivi nel progetto consumatore. |
| Privacy manifest | Nella radice del bundle del framework, dove Apple lo legge. | Va trasportato a parte come risorsa. |
| SDK del fornitore | Collegato così com'è. Uno statico finisce dentro il framework del pacchetto. | Risolto al link finale dell'app. |
| Costo | Un framework in più da caricare per pacchetto. | Nessuno all'avvio. |

Il linkage statico resta un'opzione per pacchetto, introdotta in M5. **Conflitto segnalato:** la modalità "SDK non incluso nel pacchetto" (§13 del prompt) con un SDK Apple distribuito solo come libreria statica è incompatibile con il framework dinamico, perché il link incorporerebbe l'SDK. In quel caso il pacchetto deve essere statico.

**Altri aspetti**

- **Core Swift.** `BinderyCore` contiene router, provider di contesto e hub di lifecycle. È compilato con library evolution (`BUILD_LIBRARY_FOR_DISTRIBUTION`), perché i framework dei pacchetti sono compilati dopo e con compilatori diversi.
- **Callback native.** Delegate e listener degli SDK restano nel codice Swift dell'handler, che li traduce in eventi o in chiamate a servizi inversi. Nessun oggetto nativo attraversa il confine.
- **Main thread.** Gli handler dei metodi asincroni sono funzioni `async`; quelli dei metodi sincroni sono funzioni semplici (`throws`), chiamate dal dispatcher sul thread di `bnd_send`. L'attributo `[MainThread]` genera `@MainActor` sul metodo del protocollo Swift in entrambi i casi. Per un metodo sincrono il dispatcher passa da `BinderyMainThread.sync`: sul main thread chiama `MainActor.assumeIsolated`, altrimenti `DispatchQueue.main.sync` (mai dal main thread, dove è un deadlock documentato). Nessun semaforo e nessun `Task` atteso: Apple li indica come non sicuri con la concorrenza Swift.
- **Lifecycle.** Il core vive per tutto il processo. Il contesto UI è descritto in §4.

### 3.3 Android (seconda piattaforma)

Superficie fissa, una classe nel modulo `bindery-core`:

```kotlin
object BinderyCore {
    @JvmStatic fun initialize(context: Context, abiVersion: Int)
    @JvmStatic fun send(message: ByteArray)
    @JvmStatic private external fun onMessage(message: ByteArray)
}
```

**\[Da valutare\] Invocazione del bridge da C#**

| Alternativa | Pro | Contro |
| --- | --- | --- |
| **A. Chiamate JNI manuali** con le primitive di Java.Interop e ID di metodo in cache — raccomandata | Tre metodi statici; nessun wrapper generato; nessuna dipendenza dalla type map. | Codice JNI scritto a mano, però piccolo e fisso. |
| B. Binding minimo del solo bridge | Chiamate tipizzate generate. | Porta il generatore di binding nella build del runtime e tipi da preservare al trimming, per tre metodi. |

**\[Da valutare\] Richiamo da nativo a C#**

| Alternativa | Pro | Contro |
| --- | --- | --- |
| **A. `RegisterNatives`** sul metodo `external`, verso `[UnmanagedCallersOnly]` — raccomandata | Simmetrica a iOS; nessun Java Callable Wrapper; nessuna libreria `.so` del framework. | Va verificata l'API di registrazione disponibile in .NET 11 (assunzione 2). |
| B. Classe C# che implementa un'interfaccia Java | Meccanismo standard di .NET for Android. | Genera un wrapper Java, dipende da type map e marshal methods, più fragile con il trimming. |

**Altri aspetti**

- **Buffer.** Gli array di byte sono copiati con le funzioni JNI di regione; i riferimenti locali sono rilasciati subito.
- **Context.** Il provider C# passa l'`Application.Context` in `initialize`. Il core registra `ActivityLifecycleCallbacks` e tiene un riferimento debole all'Activity in primo piano: nessun codice nell'app ospite.
- **Main thread.** Gli handler dei metodi asincroni sono `suspend fun` su `Dispatchers.Default`; `[MainThread]` genera l'esecuzione su `Dispatchers.Main.immediate`. Gli handler dei metodi sincroni sono `fun` semplici, chiamate sul thread JNI di `send`, senza coroutine. Con `[MainThread]` il dispatcher usa `BinderyMainThread.sync`: se è già sul main looper esegue in linea, altrimenti accoda un `FutureTask` con `Handler.post` e lo attende. Mai `runBlocking`: sul main thread si blocca al primo ritorno su `Dispatchers.Main`.
- **Thread di callback.** `onMessage` può arrivare da qualsiasi thread Java; il lavoro managed passa subito al thread pool.
- **Pagine da 16 KB.** Il bridge non contiene codice nativo compilato, quindi non introduce librerie `.so` da allineare.

### 3.4 Runtime e target

| Piattaforma | Runtime in .NET 11 | Predefinito | Supporto nell'MVP | Versione minima |
| --- | --- | --- | --- | --- |
| iOS | CoreCLR (ReadyToRun + interprete); NativeAOT opt-in | CoreCLR | CoreCLR; NativeAOT testato in CI | iOS 15.0 |
| Android | CoreCLR (JIT, ReadyToRun in Release); NativeAOT sperimentale | CoreCLR | CoreCLR; NativeAOT best effort | API 28 (.NET 11 ammette API 24) |
| Mac Catalyst | Come iOS | CoreCLR | Fuori dall'MVP (D9) | 17.0 |

**\[Da valutare\] Mac Catalyst.** Includerlo nell'MVP richiede una slice in più in ogni XCFramework e una seconda matrice di test, e molti SDK non la forniscono. Escluderlo costa poco: il progetto Xcode generato non la preclude e sul target vale lo stub di D8. Raccomandazione: fuori dall'MVP, rivalutato dopo M5.

## 4. Architettura dei componenti

Il runtime distribuito nell'app contiene solo messaggistica e provider di piattaforma. Analisi e generazione vivono in un solo eseguibile di sviluppo, l'Engine, che non entra mai nell'applicazione finale.

&#91;embedded content: percorso di un messaggio · 8 componenti, 1 confine\]

I due riquadri evidenziati sono l'unico codice di interop: appartengono al framework e non cambiano con gli SDK. Proxy e dispatcher sono generati dal contratto; l'handler è l'unico codice scritto dallo sviluppatore. Richieste, risposte ed eventi percorrono la stessa catena nei due sensi.

### 4.1 Progetti della solution

Due progetti .NET di prodotto e due componenti nativi. L’Engine è un eseguibile separato perché gira sull’host, mentre il runtime è compilato per le piattaforme del consumer.

| Progetto | Responsabilità | Dipende da |
| --- | --- | --- |
| `src/Bindery/Bindery.csproj` | Packaging, integrazione MSBuild e attributi dei contratti ed eccezioni pubbliche. Messaggistica interna: invio e ricezione delle buste, correlazione, cancellazione, flussi di eventi. Estensioni DI. Provider Apple e Android per target. Trasporta `BinderyCore.xcframework` e `bindery-core.aar`. | Astrazioni di DI e logging di Microsoft.Extensions |
| `src/Bindery.Engine/Bindery.Engine.csproj` | Eseguibile unico per build e CLI. Cartelle: analisi dei contratti con Roslyn e diagnostiche BND1xxx; IR, serializzabile per il confronto di `sync`; generatori C#, Swift e Kotlin; scaffolding non distruttivo; sync; dipendenze native; comandi della CLI. | Roslyn |
| `native/apple/BinderyCore`, `native/android/bindery-core` | Bridge generico Swift e Kotlin. | — |

Il runtime managed in `Bindery.dll` è indipendente da Roslyn e dall’Engine. Build e CLI eseguono lo stesso Engine, quindi analisi e generazione esistono una volta sola e non possono divergere. L'Engine gira fuori dal processo MSBuild per non entrare in conflitto con la versione di Roslyn del compilatore.

**Perché l'Engine genera anche il C#.** Un source generator non può scrivere i file Swift e Kotlin, quindi l'Engine serve in ogni caso. Affiancargli un generatore dentro il compilatore vorrebbe dire due host per la stessa analisi, una libreria condivisa vincolata a `netstandard2.0` e un controllo a runtime per scoprire se i due hanno prodotto risultati diversi. Con un solo Engine il C# generato è un insieme di file in `obj/bindery/` aggiunti alla compilazione, come fanno gli strumenti basati su file (per esempio Grpc.Tools). Il consumatore non perde nulla: usa l'interfaccia del contratto, scritta a mano, e l'estensione DI già compilata nel pacchetto.

### 4.2 Pacchetti NuGet pubblicati

| Pacchetto | Contenuto | Chi lo referenzia |
| --- | --- | --- |
| `Bindery` | Runtime managed, bridge nativi compilati, Engine in `tools/` e integrazione MSBuild. | Progetti di integrazione. |
| `dotnet-bindery` | Lo stesso Engine, impacchettato come Global Tool e Local Tool. | Chi sviluppa l'integrazione. |

Il consumer riceve transitivamente `Bindery`. La build dell’app usa il runtime, gli asset nativi e il target MAUI. Il riferimento diretto attiva la generazione nel progetto di integrazione tramite `build/Bindery.props`.

### 4.3 Semantica di threading ed errori

| Aspetto | Regola |
| --- | --- |
| Thread degli handler nativi | Swift: task della concorrenza strutturata. Kotlin: coroutine su `Dispatchers.Default`. Con `[MainThread]` sul metodo o sul servizio: `@MainActor` e `Dispatchers.Main.immediate`. |
| Completamento dei `Task` in C# | Sempre sul thread pool, mai sul thread della callback nativa. Dopo un `await` vale il normale `SynchronizationContext` del chiamante. |
| Consegna degli eventi in C# | Tramite un canale con buffer limitato: 64 elementi, scarto del più vecchio. La capacità è un'opzione globale. |
| Metodi sincroni (D6) | Ammessi nei `[NativeService]`: restituiscono `void` o un valore. La richiesta è un messaggio `call`; l'handler è una funzione nativa semplice, eseguita sul thread del chiamante, e la risposta è consegnata prima che `send` ritorni. Nessun `Task`, nessuna attesa, nessun passaggio dal thread pool: il costo è la codifica più la chiamata. Chiamate sincrone dallo stesso thread sono quindi ordinate. Niente `CancellationToken` (BND1016), flussi o `NativeView`. |
| Metodi sincroni con `[MainThread]` | Dal main thread: esecuzione in linea. Da un altro thread: il chiamante aspetta che il main thread esegua l'handler. Va in stallo solo se il main thread sta a sua volta aspettando quel thread, come per ogni `DispatchQueue.main.sync` o `Handler.post` atteso: non chiamarli tenendo un lock che il main thread può volere. |
| Handler sincroni lenti | Un handler sincrono blocca il chiamante per tutta la sua durata. Sul main thread vale il limite di piattaforma (ANR Android dopo 5 s di input non servito): il lavoro lungo va in un metodo asincrono. |
| Da eccezione nativa a .NET | L'handler solleva `BinderyError(code, message, details)`, che diventa `NativeServiceException` con `Code`, `Message` e `Details`. Ogni altro errore arriva con codice `unhandled` e il nome del tipo nativo nei dettagli. |
| Altri esiti | Metodo non implementato: `NativeMethodNotImplementedException`. Errore di protocollo: `BinderyProtocolException`. Cancellazione: `OperationCanceledException`. |
| Da eccezione .NET a nativo (servizi inversi) | Simmetrico: `NativeServiceException` conserva il codice; le altre eccezioni arrivano come `unhandled`. Lo stack trace non attraversa il confine: resta nel log del lato in cui nasce l'errore. |
| Timeout | Nessuno nel framework (D20): un flusso UI nativo può durare minuti. Chi vuole un limite annulla il `CancellationToken`, per esempio con `CancelAfter`. |
| App in background | Le richieste restano pendenti e riprendono al ritorno. Nessuna cancellazione automatica. |
| Rilascio del bridge con richieste pendenti | Il core vive quanto il processo, quindi accade solo alla chiusura del contenitore DI: i `Task` pendenti falliscono con `ObjectDisposedException` e le risposte tardive sono scartate. |

### 4.4 Lato consumatore

- **Registrazione.** `services.AddBindery(options => …)` registra il messenger come singleton ed è idempotente. Ogni pacchetto genera `services.Add<NomePacchetto>()`, che registra i proxy come singleton con `TryAdd` e chiama la funzione di registrazione del proprio modulo nativo.
- **Prima del contenitore (D22).** `var host = BinderyHost.Start();` avvia il bridge al lancio dell'app. Ogni pacchetto genera `host.Get<Servizio>()`, che registra il modulo e restituisce il proxy: così un SDK vendor si inizializza con una chiamata sincrona prima di `Build()`. `services.AddBindery(host)` consegna lo stesso bridge al contenitore, in qualsiasi ordine rispetto ad `Add<NomePacchetto>()`; da quel momento il contenitore ne è il proprietario e lo ferma quando viene chiuso.
- **Opzioni.** Una sola: `EventBufferCapacity`.
- **Servizi inversi.** `services.AddManagedService<IContratto, Implementazione>()`, singleton di default, risolto dal provider radice.
- **\[Da valutare\] Target non supportati.** Alternativa A: il proxy solleva sempre `PlatformNotSupportedException`. Alternativa B: il consumatore deve registrare un fallback. Raccomandata la combinazione: sul target `net11.0` generico il pacchetto contiene uno stub che solleva l'eccezione, registrato con `TryAdd`; un fallback registrato prima dal consumatore ha la precedenza.
- **Mock nei test.** Il servizio è un'interfaccia: si sostituisce con `services.Replace` o con qualsiasi libreria di mocking. I test non caricano alcun codice nativo.

### 4.5 Contesto UI e lifecycle

| Hook | iOS | Android | Codice nell'app ospite |
| --- | --- | --- | --- |
| Contesto corrente | Scena attiva e view controller più in alto, calcolati dal core. | `Context` dell'applicazione e Activity in primo piano. | Nessuno. |
| Inizializzazione degli SDK | `onStart` del modulo, chiamato alla registrazione. | Uguale. | Nessuno oltre a `Add<NomePacchetto>()`. |
| Ritorno da attività esterne e permessi | Non applicabile. | Activity trasparente del core che avvia l'intent o chiede il permesso e restituisce il risultato come funzione `suspend`. | Nessuno. |
| Apertura URL | Inoltro dal delegate della scena. | Inoltro da `OnNewIntent`. | Una riga per hook. |
| Notifiche push | Inoltro di token e payload dall'app delegate. | Di norma gestite dal servizio dell'SDK dichiarato nel manifest. | Una riga per hook su iOS. |

Gli handler ricevono un `BinderyContext` e possono implementare un protocollo opzionale di lifecycle. Nelle app MAUI iOS e Android, `builder.UseBinderyLifecycle()` registra gli eventi di MAUI tramite `ConfigureLifecycleEvents`. Il pacchetto `Bindery` fornisce l'estensione come sorgente compilato dal progetto MAUI. Su iOS le notifiche push richiedono gli hook nel `MauiUIApplicationDelegate`. È stato scartato lo swizzling dell'app delegate: è fragile ed è in contrasto con il lifecycle UIScene ormai obbligatorio.

### 4.6 Debug e osservabilità

- **Breakpoint Swift.** In Debug il framework è compilato con la configurazione Debug di Xcode. Lo sviluppatore apre il progetto generato in Xcode e usa "Attach to Process" sull'app avviata da .NET.
- **Breakpoint Kotlin.** Si apre `native/android` in Android Studio e si aggancia il debugger Java al processo, insieme al debugger .NET (assunzione 7).
- **Tracing.** Tutti i messaggi passano dal runtime managed, quindi basta registrarli lì, su `ILogger`: a livello `Debug` la busta senza payload, a livello `Trace` anche il payload. Lo attiva la normale configurazione del logging dell'app; con i livelli predefiniti è spento. Non servono un'opzione dedicata né log sul lato nativo.
- **Diagnostiche.** Codici stabili, mai riutilizzati.

| Intervallo | Origine |
| --- | --- |
| BND1xxx | Analisi dei contratti |
| BND2xxx | Generatori |
| BND3xxx | Build MSBuild e host |
| BND4xxx | Dipendenze e packaging |
| BND5xxx | CLI e `doctor` |
| BND9xxx | Errori del runtime, riportati nelle eccezioni |

## 5. Protocollo e sistema dei contratti

Ogni messaggio è una busta JSON UTF-8 con versione, tipo, identificatore di correlazione e nomi stabili di servizio e metodo. Il trasporto vede solo byte, quindi un codec binario potrà sostituire JSON senza toccare contratti né bridge.

### 5.1 Busta del messaggio

```json
{"v":1,"t":"req","id":42,"svc":"contoso.payments/payment","m":"pay","p":{"amount":"12.50"}}
{"v":1,"t":"res","id":42,"s":"error","e":{"code":"card_declined","message":"…","details":{}}}
```

| Campo | Significato |
| --- | --- |
| `v` | Versione del protocollo. Vale 1; una versione diversa produce un errore di protocollo. La negoziazione è rimandata. |
| `t` | Tipo: `req` richiesta, `call` richiesta sincrona (stessi campi di `req`; il ricevente risponde con `res` prima di ritornare da `send`), `res` risposta, `cancel` cancellazione, `evt` elemento di un flusso, `end` fine di un flusso. |
| `id` | Request ID: contatore a 64 bit per verso. La coppia verso più `id` correla risposte, eventi e cancellazioni. |
| `svc`, `m` | Service ID e Method ID. |
| `p` | Payload: un oggetto con un campo per parametro, oppure il valore di ritorno. |
| `s` | Esito della risposta: `ok`, `error`, `notImplemented`, `cancelled`, `protocolError`. |
| `e` | Errore: `code`, `message`, `details`. |

- **Richieste concorrenti.** Nessun limite e nessun ordine garantito tra richieste `req` diverse; le `call` di uno stesso thread sono eseguite una dopo l'altra. Gli elementi di uno stesso flusso arrivano in ordine.
- **Cancellazione.** Il `CancellationToken` non viaggia nel payload. Alla cancellazione parte un messaggio `cancel` con lo stesso `id`; il `Task` C# termina subito e una risposta tardiva è scartata. Sul lato nativo si cancella il task Swift o la coroutine dell'handler.
- **Eventi.** La sottoscrizione è una `req` verso un metodo che restituisce un flusso. Seguono zero o più `evt` e un `end` con l'esito. Chi ascolta chiude con `cancel`.
- **Campi sconosciuti.** I tre decoder li ignorano. Metadati come un identificatore di traccia si potranno aggiungere senza cambiare versione; nell'MVP non esistono.
- **Punto di estensione.** Il trasporto vede solo byte e i codec sono codice generato: un codec binario si introduce come nuovo output dei generatori, con una nuova versione dell'ABI. Nell'MVP non ci sono interfacce di codec a runtime né un nome di codec da dichiarare.

### 5.2 Service ID e Method ID

- **Service ID** = `<prefisso>/<nome>`. Il nome viene da `[NativeService("payment")]`. Il prefisso è il PackageId in minuscolo, modificabile con un attributo di assembly.
- **Method ID** = nome del metodo senza suffisso `Async`, in camelCase, modificabile con `[NativeMethod("…")]`. Gli overload non sono ammessi (BND1005).
- **Collisioni tra pacchetti.** Il prefisso le esclude per costruzione. Se due moduli registrano comunque lo stesso Service ID, il core fallisce all'avvio con BND9002 e nomina entrambi.

### 5.3 Dichiarazione dei contratti

```csharp
[NativeService("payment")]                 // implementato in Swift e Kotlin
public interface IPaymentService
{
    Task<PaymentResult> PayAsync(PaymentRequest request, CancellationToken ct);
    [MainThread] Task PresentCheckoutAsync(CancellationToken ct);
    IAsyncEnumerable<PaymentStatus> WatchStatusAsync(CancellationToken ct);
}

[ManagedService("paymentDelegate")]        // implementato in C#, invocato dal nativo
public interface IPaymentDelegate
{
    Task<bool> ConfirmAsync(decimal amount, CancellationToken ct);
}
```

Per un `[NativeService]` i generatori producono il proxy C# e, sul lato nativo, il protocollo Swift o l'interfaccia Kotlin che l'handler deve implementare. Per un `[ManagedService]` avviene l'inverso: dispatcher in C#, client tipizzato in Swift e Kotlin.

Regole dell'MVP: solo interfacce; metodi asincroni, oppure sincroni nei soli `[NativeService]` (D6); `CancellationToken` facoltativo come ultimo parametro dei metodi asincroni; DTO come `record` o classi con proprietà pubbliche; annotazioni di nullabilità attive; niente metodi generici, parametri `ref`/`out` o ereditarietà tra DTO. Ogni violazione e ogni tipo non supportato producono una diagnostica BND1xxx alla build, con file e posizione.

**\[Da valutare\] Forma degli eventi**

| Alternativa | Pro | Contro |
| --- | --- | --- |
| **A. Metodo che restituisce `IAsyncEnumerable<T>`** — raccomandata | Inizio, fine, errore e cancellazione hanno già una forma; si mappa su `AsyncThrowingStream` e `Flow`; nessuna perdita di sottoscrizioni dimenticate. | Meno familiare di un evento; richiede un ciclo `await foreach`. |
| B. Eventi C# | Sintassi nota. | `add` e `remove` sono sincroni e non possono fallire; nessun modo di segnalare fine o errore; favorisce i leak. |
| C. `Subscribe(handler)` che restituisce `IDisposable` | Semplice da usare nella UI. | Usa una callback come parametro, che il prompt rimanda a dopo l'MVP. |

La forma C può essere offerta più avanti come metodo di estensione sopra A, senza cambiare il protocollo.

### 5.4 Mappatura dei tipi dell'MVP

| C# | JSON | Swift | Kotlin | Note |
| --- | --- | --- | --- | --- |
| `bool` | `true` / `false` | `Bool` | `Boolean` |  |
| `string` | stringa | `String` | `String` |  |
| `int` | numero | `Int32` | `Int` |  |
| `long` | numero intero | `Int64` | `Long` | I tre codec generati leggono gli interi a 64 bit senza passare da `double`. Strumenti esterni basati su JavaScript possono arrotondare oltre 2^53. |
| `float` | numero | `Float` | `Float` | NaN e infiniti sono un errore di codec: JSON non li rappresenta e gli encoder delle tre piattaforme li rifiutano già. |
| `double` | numero | `Double` | `Double` | Come `float`. |
| `decimal` | stringa, cultura invariante | `Decimal` | `java.math.BigDecimal` | Un valore nativo fuori dall'intervallo di `decimal` è un errore di codec. |
| `enum` | stringa con il nome del membro | `enum` con valore `String` | `enum class` | Stabile al riordino. `[Flags]` non supportato nell'MVP. Un nome sconosciuto è un errore di codec. |
| `T?` | `null` o valore | `T?` | `T?` | Vale per tipi valore e riferimento. |
| `T[]`, `List<T>`, `IReadOnlyList<T>` | array | `[T]` | `List<T>` |  |
| `Dictionary<string, T>` | oggetto | `[String: T]` | `Map<String, T>` |  |
| `record`, DTO | oggetto, chiavi in camelCase | `struct` `Codable`, `Sendable` | `data class` | Senza ereditarietà né polimorfismo. |
| `byte[]` | stringa Base64 standard | `Data` | `ByteArray` | Per payload piccoli; lo streaming binario è rimandato. |
| `DateTime` | stringa RFC 3339 in UTC con `Z` | `Date` | `java.time.Instant` | I valori `Local` sono convertiti in UTC; `Unspecified` è trattato come UTC. Precisione garantita al millisecondo. |
| `DateTimeOffset` | stringa RFC 3339 con offset | `BNDDateTimeOffset` | `java.time.OffsetDateTime` | In Swift è un tipo del core: istante più offset in secondi. |
| `Guid` | stringa di 36 caratteri minuscoli | `UUID` | `java.util.UUID` |  |
| `Task` | risposta senza payload | `async throws` | `suspend fun` |  |
| `Task<T>` | payload della risposta | `async throws -> T` | `suspend fun: T` |  |
| `void` | `call`, risposta senza payload | `throws` | `fun` | Metodo sincrono: sul thread del chiamante. |
| `T` | `call`, payload della risposta | `throws -> T` | `fun: T` | Metodo sincrono. |
| `CancellationToken` | non serializzato; messaggio `cancel` | cancellazione del task | cancellazione della coroutine |  |
| `IAsyncEnumerable<T>` | sequenza di `evt` chiusa da `end` | `AsyncThrowingStream<T, Error>` | `Flow<T>` |  |

Con il minimo Android ad API 28, Kotlin usa direttamente `java.time`, disponibile da API 26: il core non definisce tipi data propri.

I codec sono generati per intero: `Utf8JsonWriter` e `Utf8JsonReader` in C#, `Codable` in Swift, `org.json` della piattaforma in Kotlin. Nessuna reflection e nessuna dipendenza aggiunta.

## 6. Build e packaging

`dotnet build` genera il codice infrastrutturale, compila i progetti nativi con gli item esistenti di .NET e fallisce se un handler non rispetta il contratto. `dotnet pack` produce un pacchetto che il consumatore installa con un normale `PackageReference`.

### 6.1 Layout del progetto di integrazione

```text
Contoso.Payments/
├─ Contoso.Payments.csproj        net11.0; net11.0-ios; net11.0-android
├─ bindery.json                   configurazione                      [versionato]
├─ Contracts/                     contratti C#                        [versionato]
└─ native/
   ├─ apple/
   │  ├─ ContosoPayments.xcodeproj   generato dalla configurazione    [versionato]
   │  ├─ User.xcconfig               impostazioni manuali             [utente]
   │  ├─ PrivacyInfo.xcprivacy       privacy manifest del modulo      [utente]
   │  ├─ Handlers/                   User Code                        [utente]
   │  ├─ Generated/                  Generated Code                   [non versionato]
   │  └─ Frameworks/                 XCFramework locali               [versionato]
   └─ android/
      ├─ settings.gradle.kts, build.gradle.kts, gradlew, gradle/      [versionato]
      ├─ libs/                       AAR e JAR locali                 [versionato]
      └─ bridge/src/main/
         ├─ AndroidManifest.xml      permessi e componenti            [utente]
         ├─ consumer-rules.pro       regole R8 aggiuntive             [utente]
         ├─ kotlin/handlers/         User Code                        [utente]
         └─ kotlin/generated/        Generated Code                   [non versionato]
```

- **Generated Code.** Il codice nativo sta solo nelle cartelle `Generated/` e `generated/`, con un'intestazione che ne vieta la modifica; il C# generato sta in `obj/bindery/`. Tutto è riscritto a ogni build.
- **User Code.** Lo scaffolder crea un file utente solo se non esiste. Nessun comando lo modifica o lo cancella.
- **Configurazione.** `bindery.json`, accanto al `.csproj`: prefisso del modulo, target minimi, linkage Apple, dipendenze native con versioni fissate, repository Maven.
- **Controllo di versione.** Fuori restano solo il codice generato e gli output di build (`obj/`, DerivedData, `.gradle/`). Un clone pulito si compila con `dotnet build`, senza la CLI.

### 6.2 Pipeline di `dotnet build`

1. **Analisi dei contratti.** L'Engine analizza sorgenti e riferimenti del progetto e costruisce la IR. Il target dichiara input e output: se nulla è cambiato, l'Engine non viene avviato.
2. **Generazione.** Nella stessa esecuzione l'Engine scrive il C# (proxy, codec, registrazione DI, stub) in `obj/bindery/` e riscrive le cartelle `Generated/` native.
3. **Controllo dell'host.** Un target Apple su Windows o Linux fallisce con BND3001. `dotnet pack` fallisce con BND3002 se manca anche una sola piattaforma dichiarata: nessun pacchetto parziale.
4. **Iniezione degli item.** I target aggiungono `XcodeProject`, `AndroidGradleProject`, `AndroidLibrary`, `AndroidMavenLibrary` e `NativeReference` a partire dalla configurazione. Il `.csproj` resta quasi vuoto.
5. **Compilazione nativa.** La eseguono i workload .NET tramite `xcodebuild` e Gradle. Un handler non allineato al protocollo generato fa fallire questo passo: è la garanzia di coerenza chiesta dal prompt.
6. **Compilazione C#.** Il compilatore riceve i file generati al passo 2 insieme ai sorgenti del progetto. Non ci sono source generator né analyzer di Bindery.

La riproducibilità in CI poggia su Gradle Wrapper, versioni fissate nella configurazione, `Package.resolved` versionato e `doctor`, che verifica SDK, workload, Xcode e JDK.

### 6.3 Cosa è riusato e cosa è nuovo

| Compito | Riusato da .NET | Nuovo in Bindery |
| --- | --- | --- |
| Compilare Swift in un XCFramework | `XcodeProject` | Generazione del `.xcodeproj`; percorso del core proveniente da NuGet; mappatura della configurazione Debug/Release. |
| Compilare Kotlin in un AAR | `AndroidGradleProject` | Progetto Gradle, wrapper e configurazione Kotlin generati. |
| AAR e JAR locali | `AndroidLibrary` con `Bind="false"` | Dichiarazione `compileOnly` nel progetto Gradle, così non serve un fat AAR. |
| Artefatti Maven | `AndroidMavenLibrary`, verifica delle dipendenze Java con i relativi suggerimenti di pacchetti NuGet | Chiusura transitiva calcolata con Gradle; repository con autenticazione. |
| XCFramework locali | `NativeReference` | Collegamento nel progetto Xcode generato. |
| Swift Package Manager | Nessun item dedicato | Riferimenti ai package scritti nel `.xcodeproj` e risolti da `xcodebuild`. |
| Merge del manifest, R8 | Toolchain di .NET for Android | Regole di conservazione generate per il bridge. |
| Pacchetto NuGet | `Pack` sugli item, sidecar `.resources` | File di metadati degli artefatti nativi. Target `buildTransitive` solo da M5. |
| Diagnostica su host non macOS | — | BND3001 e BND3002. |

### 6.4 Dipendenze native

**Apple**

| Tipo | Gestione |
| --- | --- |
| XCFramework locali | Copiati in `Frameworks/`, collegati nel progetto Xcode e aggiunti come `NativeReference`. Le architetture sono scelte dalle slice dell'XCFramework. |
| Framework locali | Accettati con un avviso BND4xxx se manca la slice per il simulatore. |
| Librerie statiche | Collegate dentro il framework del pacchetto, con module map generata dagli header. |
| Swift Package Manager, binary target | Riferimento con versione esatta nel progetto Xcode; `Package.resolved` versionato. |

Linking, embedding e risorse seguono il tipo di framework. Dipendenze di sistema non dichiarate, flag del linker e framework deboli si indicano in `bindery.json` o in `User.xcconfig`. Entitlement e chiavi di `Info.plist` appartengono all'app: il pacchetto li elenca nel proprio README.

**Android**

| Tipo | Gestione |
| --- | --- |
| AAR e JAR locali | In `libs/`; `AndroidLibrary` con `Bind="false"` e `Pack="true"`. Nessun fat AAR. |
| Maven Central, Google Maven | `add` calcola con Gradle la chiusura transitiva e la tratta come .NET MAUI tratta le proprie dipendenze AndroidX: diventano `PackageReference` solo gli artefatti da cui quelli incorporati dipendono direttamente, quando .NET for Android indica un pacchetto NuGet che li fornisce (AndroidX, Kotlin, Play Services; è il suggerimento dell'errore [XA4242](https://learn.microsoft.com/en-us/dotnet/android/messages/xa4242)). La versione è un minimo; quei pacchetti dichiarano le proprie dipendenze e NuGet risolve il resto insieme ai pacchetti dell'app. Un artefatto fuori dalla mappa diventa un `AndroidMavenLibrary` con `Bind="false"`, a meno che si raggiunga solo attraverso artefatti mappati: allora arriva con quei pacchetti. I vincoli dei BOM non contano come dipendenze. La versione scelta è la stabile più recente con lo stesso numero maggiore; un'app i cui pacchetti restano su un rilascio precedente (MAUI) fissa in `packageMappings` le versioni che ha in comune, e lì si può anche nominare un artefatto che altrimenti arriverebbe in modo transitivo. In una soluzione con Central Package Management i riferimenti non portano versione: quelle generate diventano `PackageVersion` solo per i pacchetti che `Directory.Packages.props` non fissa, quindi le versioni della soluzione prevalgono. Scartato il 9 dicembre 2026: riferire tutta la chiusura (58 pacchetti invece di 11 per un SDK reale, e il binding imponeva le proprie versioni all'app) e allineare le versioni leggendo i nuspec. Bindery non mantiene una mappa propria: le eccezioni si scrivono in `bindery.json`. |
| Repository Maven privati | `AndroidMavenLibrary` non gestisce l'autenticazione: l'Engine scarica con Gradle, che usa le credenziali di `gradle.properties` o dell'ambiente, e aggiunge i file come `AndroidLibrary`. |
| Altre dipendenze Gradle | Stesso percorso degli artefatti Maven. |

In nessun caso viene generato un binding delle API delle librerie.

### 6.5 Conflitti e coesistenza

- **Dipendenze Maven già fornite da NuGet.** La conversione del punto precedente evita di incorporare un JAR che l'app riceve già da un pacchetto AndroidX o Kotlin. Kotlin stdlib e coroutines non entrano mai negli AAR di Bindery.
- **Più pacchetti Bindery nella stessa app.** Il core arriva solo da `Bindery` e NuGet ne risolve una versione. Ogni modulo dichiara la versione di ABI e il core rifiuta quelle incompatibili. I moduli Swift hanno nomi univoci. Il codice Kotlin generato usa il livello di API Kotlin più basso supportato, quindi funziona con la stdlib più recente scelta da NuGet.
- **Lo stesso SDK portato da due pacchetti.** Ogni pacchetto contiene un file di metadati con coordinate, versione e hash degli artefatti nativi incorporati. Un target nell'app li confronta e fallisce con BND4004, indicando la soluzione: spostare l'SDK in un pacchetto carrier condiviso (D18).

### 6.6 Requisiti degli store

- **Privacy manifest Apple.** Gli XCFramework dei fornitori portano il proprio. Quello del modulo sta in `PrivacyInfo.xcprivacy` e finisce nella radice del framework. `add` avvisa se un SDK importato ne è privo. Il [manifest a livello di app](https://learn.microsoft.com/dotnet/maui/ios/privacy-manifest) resta responsabilità dell'app.
- **Regole R8/ProGuard.** Il modulo Gradle dichiara le regole per i consumatori: quelle generate conservano il punto d'ingresso del bridge e i registri dei dispatcher, quelle dell'utente stanno in `consumer-rules.pro`. Viaggiano dentro l'AAR.
- **Manifest Android e permessi.** Dichiarati nel manifest del modulo e uniti a quello dell'app dalla toolchain di .NET for Android.
- **Pagine da 16 KB.** Il bridge non contiene librerie `.so`. Per quelle degli SDK basta il controllo che .NET for Android esegue già alla build dell'app (avviso [XA0141](https://learn.microsoft.com/en-us/dotnet/android/messages/xa0141) per ogni libreria non allineata): Bindery non ne aggiunge uno proprio. [Google Play lo richiede](https://android-developers.googleblog.com/2025/07/transition-to-16-kb-page-sizes-android-apps-games-android-studio.html) dal 1º novembre 2025 per le app con codice nativo che puntano ad Android 15 o successivo.

### 6.7 Contenuto del pacchetto di integrazione

| Percorso | Contenuto |
| --- | --- |
| `lib/net11.0/` | Assembly con contratti e stub per i target non supportati. |
| `lib/net11.0-ios/` | Assembly con i proxy; sidecar `.resources` con il framework del modulo e gli XCFramework degli SDK. |
| `lib/net11.0-android/` | Assembly con i proxy; AAR del modulo e AAR/JAR degli SDK. |
| `buildTransitive/` | Da M5: target per il controllo di coesistenza e per l'SDK fornito dal consumatore. |
| Metadati | Elenco degli artefatti nativi incorporati. |
| Dipendenze NuGet | `Bindery` e i pacchetti che forniscono le dipendenze Maven mappate. |

**SDK non ridistribuibile.** Con `redistribute: false` su una dipendenza, l'SDK serve a compilare ma non entra nel pacchetto. Il consumatore indica il percorso con un item `BinderySdk`; se manca, la build fallisce con BND4002. Su iOS vale il vincolo di linkage statico segnalato in §3.2.

## 7. Roadmap per milestone

> Lo stato di avanzamento di ogni criterio è in [piano.md](piano.md).

L'MVP coincide con M4. M0 è bloccante: nessuna attività di M1 parte prima del suo esito, perché può cambiare le decisioni D1–D5. Ogni criterio qui sotto è un test automatico in CI, salvo dove è indicata una verifica manuale.

### M0 — Spike interop

Contenuto: prova del meccanismo iOS, andata e ritorno, e verifica preliminare di Android. Codice usa e getta.

- Un'app `net11.0-ios` scambia 10.000 messaggi C# → Swift → C# identici byte per byte, in tre configurazioni: Debug sul simulatore, Release CoreCLR su dispositivo, `PublishAot` su dispositivo.
- La callback verso `[UnmanagedCallersOnly]` funziona sia dal main thread sia da un thread nativo in background.
- Due framework Swift nella stessa app, core e modulo: il modulo si registra nel core tramite la funzione C.
- Una class library non-binding con il framework viene impacchettata con `dotnet pack` e consumata da un'app separata (assunzione 3).
- La variante statica è provata solo se quella dinamica fallisce, come ripiego di R1.
- Android, emulatore API 28 e versione corrente: invio C# → Kotlin e callback con `RegisterNatives`, in Debug e in Release con trimming e R8.
- Esito: una nota che conferma o modifica D1–D5, con decisione di proseguire o fermarsi.

### M1 — Fetta verticale iOS

Contenuto: un servizio request/response, proxy generato, handler Swift, `dotnet build`.

- Da un clone pulito, `dotnet build` genera il codice Swift, compila il framework e l'app di esempio; il proxy restituisce il valore prodotto dall'handler.
- Cambiare la firma di un metodo nel contratto fa fallire `dotnet build` nella compilazione Swift finché l'handler non è aggiornato.
- Un errore sollevato dall'handler arriva come `NativeServiceException` con lo stesso codice. Lo stub iniziale produce `NativeMethodNotImplementedException`.
- Un tipo non supportato produce BND1001; un metodo sincrono BND1003.
- Unit test: andata e ritorno del codec C# per ogni tipo dell'MVP, protocollo, correlazione, IR e codice generato confrontati con file di riferimento.
- L'esempio si pubblica con `PublishAot` e `TrimMode=full` senza avvisi di trimming provenienti da Bindery.
- La build del target iOS su Linux fallisce con BND3001.

### M2 — Comunicazione completa iOS

Contenuto: eventi, cancellazione, servizi inversi, contesto UI e lifecycle.

- Un flusso di 1.000 eventi arriva completo e in ordine. La cancellazione ferma il flusso nativo. Un errore nativo chiude il flusso con l'eccezione corrispondente.
- Cancellare il token fa osservare la cancellazione all'handler Swift e produce `OperationCanceledException` in C#.
- 100 richieste concorrenti ricevono ciascuna la propria risposta.
- Un handler Swift invoca un servizio inverso e riceve risultato o errore tipizzato, anche durante una richiesta in corso.
- Un handler presenta un view controller nativo tramite il contesto, sia da un'app MAUI sia da un'app .NET for iOS senza MAUI. L'hook di apertura URL viene consegnato; nell'app MAUI lo registra `UseBinderyLifecycle()` in `MauiProgram`.
- Un metodo `[MainThread]` è eseguito sul main thread.
- Chiudere il contenitore DI con richieste pendenti produce `ObjectDisposedException`.
- 100.000 messaggi non fanno crescere la memoria oltre una soglia fissata nel test.
- Test Swift di codifica e decodifica per ogni riga della tabella dei tipi.

### M3 — Dipendenze e packaging iOS

Contenuto: importazione XCFramework, `dotnet pack`, consumo da app separata, CLI dell'MVP.

- `dotnet bindery add ios` importa un XCFramework statico e uno dinamico; l'handler ne usa le API. Una dipendenza Swift Package Manager viene risolta e compilata.
- `dotnet pack` produce un pacchetto; un'app separata con il solo `PackageReference`, senza CLI installata, compila e funziona su simulatore e dispositivo.
- `init`, `generate`, `sync`, `add` e `doctor` funzionano come Global Tool e come Local Tool, con le opzioni `--project`, `--framework`, `--configuration`, `--platform`, `--verbose`, `--output`.
- `--dry-run` non scrive alcun file.
- Dopo una modifica al contratto, `sync` elenca servizi, metodi e DTO aggiunti, rimossi o modificati, segnala i breaking change e indica gli handler da aggiornare. Gli hash dei file utente sono identici prima e dopo.
- `doctor` segnala con codici BND5xxx l'assenza di Xcode, workload o JDK.
- Il privacy manifest del modulo è presente nel bundle dell'app compilata.
- `dotnet pack` su Linux fallisce con BND3002.

### M4 — Android (fine dell'MVP)

Contenuto: parità funzionale con M1–M3.

- La stessa suite di M1–M3 passa su Android: emulatore API 28 e versione corrente, un dispositivo arm64, Debug e Release con trimming e R8.
- Un AAR locale e un artefatto Maven con dipendenze transitive AndroidX si importano senza errori di classi duplicate.
- Ritorno da un'attività esterna e richiesta di un permesso funzionano tramite il contesto, senza codice nell'app ospite. Nell'app MAUI `UseBinderyLifecycle()` inoltra anche i nuovi intent.
- Un solo pacchetto prodotto su macOS è consumato da un'app separata su entrambe le piattaforme.
- Verifica manuale: breakpoint in Swift e in Kotlin durante il debug dell'app .NET.
- Gli otto punti della Definition of Success sono dimostrati da un esempio completo con un SDK reale.

### M5 — Consolidamento

Contenuto: coesistenza di più pacchetti, requisiti degli store, documentazione ed esempi.

- Due pacchetti Bindery convivono nella stessa app su entrambe le piattaforme.
- Lo stesso SDK portato da due pacchetti produce BND4004; con il pacchetto carrier la build passa.
- La modalità con SDK fornito dal consumatore funziona, incluso il linkage statico su iOS.
- Verifica manuale: l'app di esempio supera la validazione di App Store Connect, con i privacy manifest degli SDK nel report, e il controllo delle pagine da 16 KB di Google Play.
- Documentazione minima pubblicata: guida introduttiva, riferimento dei contratti e dei tipi, guida al packaging, elenco delle diagnostiche, risoluzione dei problemi. Due esempi: uno con MAUI e uno senza.

### Dentro e fuori dall'MVP

| Area | Nell'MVP (entro M4) | Rimandato |
| --- | --- | --- |
| Comunicazione | Request/response, eventi, cancellazione, servizi inversi | BasicMessageChannel, callback come parametro, streaming binario, timeout dichiarativi, metadati di messaggio |
| Codec | JSON UTF-8 generato | Codec binari, interfacce di codec a runtime, negoziazione di versione |
| Tipi | Tabella di §5.4 | Dizionari con chiavi complesse, converter personalizzati, enum `[Flags]` |
| Piattaforme | iOS e Android su CoreCLR; NativeAOT su iOS | Mac Catalyst, NativeAOT su Android come target garantito, desktop |
| CLI | `init`, `generate`, `sync`, `add`, `doctor` | `remove`, `list`, `validate`, `info`, `clean`, `open` |
| Sync | Diagnostica dal confronto con git | Inserimento automatico degli stub mancanti con parser Swift e Kotlin |
| Build | Build incrementale | Caching avanzato |
| Diagnostica | Errori BND alla build | Analyzer in tempo reale nell'IDE |
| Packaging | Pacchetto singolo con SDK incluso | Linkage statico Apple, SDK fornito dal consumatore, controllo di coesistenza (M5); verifica dei requisiti dell'app alla build del consumatore |
| UI | Contesto, hook di lifecycle, adattatore MAUI | Platform Views |

## 8. Registro dei rischi

I primi due rischi possono invalidare il meccanismo scelto e sono chiusi da M0. Gli altri hanno un ripiego che non cambia l'architettura.

| # | Rischio | Probabilità | Impatto | Mitigazione | Spike |
| --- | --- | --- | --- | --- | --- |
| R1 | Su CoreCLR iOS, senza JIT, il P/Invoke verso un framework dinamico o il thunk di `[UnmanagedCallersOnly]` non funzionano in tutte le configurazioni. Il runtime è nuovo su questa piattaforma. | Media | Alto | Ripieghi senza cambiare la superficie C: shim Objective-C (D1-B) oppure linkage statico. | M0 |
| R2 | `dotnet pack` non trasporta i `NativeReference` di una libreria non-binding. **Verificato in M0: vero.** | — | — | Chiuso: `Bindery.NativeResources.targets` invoca il task `CreateBindingResourcePackage` del workload dopo `CoreCompile`. Dipende da un task interno del workload: coperto da un test in CI. | M0 |
| R3 | Java.Interop non espone la registrazione con puntatori a funzione, oppure CoreCLR su Android mostra instabilità. | Media | Medio | Tabella JNI grezza; in ultima istanza l'alternativa B di D5. | M0 |
| R4 | Incompatibilità binaria Swift tra il core e i moduli compilati con versioni diverse di Xcode. | Media | Alto | Library evolution sul core, superficie pubblica minima, CI con due versioni di Xcode. Ripiego: interfaccia solo C anche tra modulo e core. | All'inizio di M2 |
| R5 | Il linkage statico di codice Swift in un'app .NET richiede flag fragili. | Alta | Medio | Dinamico di default; statico solo su richiesta, documentato, in M5. | M5; in M0 solo come ripiego di R1 |
| R6 | La conversione da artefatti Maven a pacchetti NuGet lascia classi duplicate o mancanti, oppure i suggerimenti di .NET non sono leggibili da `add` (assunzione 8). | Alta | Medio | Verifica delle dipendenze Java di .NET; override manuale in `bindery.json`; diagnostiche BND4xxx. | All'inizio di M4, con tre SDK reali |
| R7 | Il `.xcodeproj` generato si rompe con una nuova versione di Xcode. | Media | Medio | Modello minimo con cartelle sincronizzate; impostazioni in file `.xcconfig`; CI sulla versione minima e sull'ultima. | M1 |
| R8 | Il C# è generato alla build: nell'IDE proxy ed estensione DI mancano finché il progetto non è stato compilato una volta. | Media | Basso | Il target di generazione gira anche nelle design-time build, come per gli altri generatori basati su file; il consumatore usa il pacchetto compilato e non ne risente. | M1 |
| R9 | L'Engine fuori processo rallenta la build incrementale. | Media | Basso | Input e output dichiarati sul target: senza modifiche l'Engine non parte. Soglia misurata in CI per la build senza modifiche. | M1 |
| R10 | JSON e Base64 sono lenti per payload grandi o scambi molto frequenti. | Media | Basso | Punto di estensione dei codec; benchmark; linee guida sulle dimensioni. | M2 |
| R11 | L'Activity trasparente perde il risultato se il processo viene terminato durante l'attività esterna. | Media | Medio | Errore dedicato alla ripresa; limite documentato; inoltro esplicito disponibile all'app ospite. | M4 |
| R12 | Su iPad con più finestre il "contesto corrente" è ambiguo. | Media | Basso | Si usa la scena attiva in primo piano; scelta esplicita della scena dopo l'MVP. | M2 |
| R13 | La documentazione di .NET 11 è ancora incoerente (Xcode richiesto, residui su Mono) e NativeAOT su Android è sperimentale. | Alta | Basso | `doctor` legge i requisiti dal workload; matrice CI con versioni fissate. | — |
| R14 | Un SDK proprietario viene ridistribuito per errore. | Bassa | Alto | `dotnet pack` elenca i binari di terze parti incorporati con un avviso BND4xxx; modalità senza ridistribuzione. | M3 |
| R15 | Il nome "Bindery" o l'id del tool sono già occupati. | Media | Basso | Verifica e riserva del prefisso prima della prima pubblicazione; stato della verifica in §9. | — |

## 9. Questioni aperte e proposte per il progetto open source

Restano sette decisioni del committente: la 1, la 5 e la 7 sono già prese; la 9 e la 10 nascono dalla revisione fatta per ridurre la complessità. Nessuna blocca M0. Prima vengono le proposte richieste dal §17 del prompt.

### Proposte

- **Licenza.** MIT (D10). Il codice generato non è soggetto alla licenza del framework.
- **Versionamento.** SemVer, con la stessa versione per tutti i pacchetti Bindery. La versione maggiore del Runtime identifica la compatibilità di ABI e protocollo. Il nuspec di un pacchetto di integrazione dichiara la versione minima di `Bindery` usata per generarlo. La compatibilità a runtime è verificata dal controllo di ABI dei moduli.
- **Esempi.** Un'integrazione completa di un SDK reale per le due piattaforme; un'app MAUI e un'app senza MAUI che la consumano; un esempio con due pacchetti nella stessa app.
- **Documentazione minima.** Guida introduttiva, contratti e tipi, dipendenze e packaging, collegamento dell'app ospite, elenco delle diagnostiche, risoluzione dei problemi, guida per chi contribuisce.

### Disponibilità del nome

Il nome scelto dal committente è Bindery. La disponibilità non è ancora verificata: le pagine di nuget.org per gli id esatti `Bindery` e `dotnet-bindery` non erano raggiungibili da questo ambiente. Una ricerca non ha mostrato pacchetti con questo nome; il più vicino è [Binder](https://www.nuget.org/packages/Binder/), uno strumento che genera data layer per iOS e Android. Conviene riservare subito il prefisso NuGet `Bindery.` e il nome dell'organizzazione su GitHub.

### Decisioni richieste

1. **Nome.** Deciso il 3 dicembre 2026: il progetto si chiama Bindery. Resta la verifica degli id su NuGet e GitHub.
2. **Licenza.** MIT oppure Apache-2.0, se la concessione esplicita sui brevetti è un requisito.
3. **Pacchetto solo Android.** Il vincolo deciso vieta i pacchetti parziali silenziosi. Si vuole ammettere un pacchetto solo Android prodotto su Linux con un'opzione esplicita, oppure vietarlo sempre?
4. **Codice generato nel repository.** Non versionato (D17) oppure versionato, per poter aprire il progetto nativo senza una build preliminare.
5. **Minimo Android.** Restare su API 24 con i tipi data del core è scartato. Deciso il 3 dicembre 2026: minimo API 28, con `java.time`.
6. **Ridistribuzione degli SDK.** `add` include l'SDK nel pacchetto per impostazione predefinita, con avviso, oppure chiede ogni volta.
7. **Adattatore MAUI.** Pubblicarlo con l'MVP: deciso il 3 dicembre 2026. La parte iOS arriva in M2, quella Android in M4.
8. **NativeAOT su Android e Mac Catalyst.** Confermare che restano fuori dalle garanzie dell'MVP.
9. ~~**`sync` e snapshot.**~~ Deciso il 3 dicembre 2026: niente snapshot, `sync` confronta con git. Il comando è nell'MVP per decisione del committente. La compilazione nativa segnala però già ogni handler non allineato, con file e riga: lo snapshot versionato aggiunge solo un elenco leggibile delle modifiche. Confermare, oppure rimandare `sync` e `bindery.snapshot.json` a dopo l'MVP.
10. **Hook di URL e push, adattatore MAUI.** Gli stessi inoltri si possono esprimere come normali metodi di contratto, chiamati dall'app ospite con la stessa riga di codice per hook. In quel caso il core conserva solo contesto UI e risultati di Activity, e l'adattatore MAUI non ha più nulla da collegare. Confermare la decisione 7, oppure semplificare.

## Fonti

Consultate il 3 dicembre 2026.

- [What's new in .NET MAUI for .NET 11](https://learn.microsoft.com/en-us/dotnet/maui/whats-new/dotnet-11?view=net-maui-11.0)
- [Runtimes and compilation in .NET MAUI](https://learn.microsoft.com/en-us/dotnet/maui/deployment/runtimes-compilation?view=net-maui-11.0)
- [.NET 11 release notes, dotnet/macios](https://github.com/dotnet/macios/wiki/.NET-11-release-notes)
- [Breaking change: minimum Android API level raised to 24](https://learn.microsoft.com/en-us/dotnet/core/compatibility/maui/11/android-minimum-api-level)
- [.NET MAUI Moves to CoreCLR in .NET 11](https://devblogs.microsoft.com/dotnet/dotnet-maui-moves-to-coreclr-in-dotnet-11/) (maggio 2026). Mono è considerato ritirato per decisione del committente, anche se il workload Android 37 distribuisce ancora i runtime pack Mono.
- [Build items, .NET for iOS](https://learn.microsoft.com/en-us/dotnet/ios/building-apps/build-items)
- [Build items, .NET for Android](https://learn.microsoft.com/dotnet/android/building-apps/build-items)
- [AndroidMavenLibrary](https://learn.microsoft.com/en-us/dotnet/android/binding-libs/advanced-concepts/android-maven-library)
- [Resolving Java dependencies, .NET for Android](https://learn.microsoft.com/dotnet/android/binding-libs/advanced-concepts/resolving-java-dependencies)
- [XA4242, .NET for Android](https://learn.microsoft.com/en-us/dotnet/android/messages/xa4242)
- [XA0141, .NET for Android](https://learn.microsoft.com/en-us/dotnet/android/messages/xa0141)
- [Native Library Interop](https://learn.microsoft.com/dotnet/communitytoolkit/maui/native-library-interop)
- [Apple privacy manifest in .NET MAUI](https://learn.microsoft.com/dotnet/maui/ios/privacy-manifest)
- [Transition to 16 KB page sizes, Android Developers Blog](https://android-developers.googleblog.com/2025/07/transition-to-16-kb-page-sizes-android-apps-games-android-studio.html)
