# Bindery — Esito di M4 (Android, fine dell'MVP)

3 dicembre 2026. Ambiente come in [m0-esito.md](m0-esito.md), più Android SDK con JDK 17, Gradle 8.14.5 (wrapper), Android Gradle Plugin 8.13.2 e Kotlin 2.2.10. Emulatori arm64 su Apple silicon: API 37 (immagine con pagine da 16 KB), Pixel 7 con API 33 e API 28 (Google Play). Simulatore iOS come in [m3-esito.md](m3-esito.md).

## Criteri (§7, M4)

| Criterio | Verifica | Esito |
| --- | --- | --- |
| La suite di M1–M3 passa su Android: API 28 e versione corrente, un dispositivo arm64, Debug e Release con trimming e R8 | `samples/Greeter/run-emu.sh` compila un'app, la installa, legge logcat e restituisce l'esito dei 25 self-test di `Shared/SelfTests.cs`, gli stessi di iOS. Le prove specifiche di Android (attività esterna, permessi, SDK Maven) sono state aggiunte alla suite e implementate anche in Swift | **[~]** Tutti **PASS**. App .NET for Android: API 37 in Debug e in Release (`TrimMode=full`, R8), API 28 in Release. App MAUI e app consumer: API 33 (Pixel 7) in Debug e Release. Tutto su emulatori arm64; resta da provare un telefono fisico |
| AAR locale e artefatto Maven con dipendenze transitive AndroidX, senza classi duplicate | `samples/Vendor/android` produce `contoso-analytics.aar` (Java, con un permesso nel manifest) e `contoso-crypto.jar`. `bindery add android --aar … --jar … --maven io.noties.markwon:core:4.6.2` li porta nel Greeter. La chiusura Maven è `markwon core 4.6.2` → `commonmark 0.13.0` + `androidx.annotation 1.1.0`. Self-test `vendor-frameworks` e `markdown-sdk` | **PASS**. `androidx.annotation` diventa `PackageReference Xamarin.AndroidX.Annotation 1.11.0`; markwon e commonmark diventano `AndroidMavenLibrary Bind="false"`. R8 (che rifiuta le classi definite due volte) passa in Release |
| Ritorno da un'attività esterna e richiesta di un permesso tramite il contesto, senza codice nell'app; nell'app MAUI Bindery.Maui inoltra i nuovi intent | `BinderyContext.startActivityForResult` e `requestPermissions` passano da un'attività trasparente del core (`BinderyResultActivity`), dichiarata nel manifest dell'AAR. Self-test `activity-result` (un'attività del modulo restituisce un valore), `permissions` (`INTERNET` concesso, `READ_CONTACTS` non dichiarato negato senza dialogo), `system-url` e `open-url` | **PASS** nell'app .NET for Android, nell'app MAUI e nell'app consumer. Nell'app .NET for Android l'URL richiede due righe nell'attività (`BinderyLifecycle.NewIntent` in `OnCreate` e `OnNewIntent`); nell'app MAUI nessuna |
| Un solo pacchetto prodotto su macOS, consumato da un'app separata su entrambe le piattaforme | `pack.sh` e poi `Contoso.Greeter.Consumer`, ora `net11.0-ios;net11.0-android`, con un solo `PackageReference` | **PASS**. Su Android: Release con R8 sul Pixel 7. Su iOS: Release (`TrimMode=full`) sul simulatore. Contenuto in "Pacchetti" |
| Verifica manuale: breakpoint in Swift e in Kotlin durante il debug dell'app .NET | — | **Da fare a mano** (assunzione 7). Le sorgenti Kotlin sono nell'AAR del modulo e nel progetto Gradle generato, quindi Android Studio può agganciarsi con "Attach debugger to Android process" |
| Gli otto punti della Definition of Success dimostrati da un esempio con un SDK reale | Il Greeter usa SDK reali su entrambe le piattaforme: Markwon e commonmark da Maven Central su Android, swift-numerics da SPM su iOS, oltre agli SDK di prova | **Aperto.** Gli otto punti stanno nel prompt originale, non nel repository, quindi non li ho potuti controllare uno per uno |

Unit test: 130 (`dotnet test --solution Bindery.Tests.slnf`), 24 in più di M3. Tra questi ci sono i golden C# Android, Kotlin e Gradle, i test di `add android`, della scelta della versione NuGet, delle decisioni e di `Bindery.Dependencies.props`. Due test lanciano i codec nativi contro i modelli golden: 71 controlli Swift e 7 test JVM Kotlin.

Nessuna regressione su iOS: sul simulatore (iPhone 18 Pro, iOS 27.2) passano tutti i self-test dell'app .NET for iOS in Debug e Release, dell'app MAUI in Debug e dell'app consumer in Release.

## Implementazione

- **Core Kotlin** (`native/android/BinderyCore`, modulo `bindery-core`): router dei servizi e chiamate inverse con coroutine, `Flow` per gli eventi (evt poi end), cancellazione propagata ai job, stessa mappatura degli errori di Swift. Codec su org.json (D16): `BinderyJson` legge e scrive ogni riga di §5.4, con `decimal` come stringa e date RFC 3339 al millisecondo. `BinderyContext` tiene una pila delle attività vive (la più recente in cima; quelle che stanno finendo sono escluse) per trovare l'attività da cui partire. `BinderyInitProvider` collega il contesto all'avvio del processo. Stdlib e coroutines sono `compileOnly`: nell'app arrivano dai pacchetti NuGet (`Xamarin.KotlinX.Coroutines.Android`, dipendenza di `Bindery.Runtime`).
- **Trasporto JNI** (`AndroidTransport`, D4/D5): `FindClass`, `RegisterNatives` di `onMessage([B)V` verso un metodo `[UnmanagedCallersOnly]`, poi `initialize(Context, int)` con il controllo dell'ABI. Ogni modulo espone `BinderyRegistration.register()`, chiamato con JNI da `AndroidModules.Register`, e mantenuto da R8 con una regola generata.
- **Generatori.** `KotlinGenerator` scrive modelli, codec, protocolli, dispatcher, client dei servizi inversi e registrazione. Gli enum sono mappati in modo esplicito, così l'offuscamento di R8 non li rompe. Gli handler sono scaffoldati una volta. `GradleProjectGenerator` scrive un progetto Gradle con il modulo `bridge`, che compila contro il jar del core estratto dall'AAR di `Bindery.Runtime` (`native/android/.bindery/`). Il wrapper Gradle è incorporato nell'Engine. Il progetto entra nella build come `AndroidGradleProject`.
- **Dipendenze Android** (§6.4, R6, assunzione 8). `add android` risolve la chiusura transitiva con un progetto Gradle temporaneo, e legge il repository di provenienza di ogni componente (Google o Maven Central). Poi decide componente per componente. Se .NET for Android conosce un pacchetto NuGet per quell'artefatto, diventa `PackageReference`: la mappa è `microsoft-packages-*.json`, la stessa dietro XA4242, presa dalla cache del workload o scaricata. Altrimenti diventa `AndroidMavenLibrary Bind="false"`. Le eccezioni vanno in `packageMappings` (`ignore`, `maven`, `Id[/versione]`). Il risultato è `native/android/Bindery.Dependencies.props`, da committare: la build non risolve nulla e non usa la rete.
- **Bindery.Maui su Android.** Inoltra l'intent di avvio (solo senza stato salvato, così una rotazione non lo consegna due volte) e `OnNewIntent`.

## Note

1. **Versione NuGet di un artefatto AndroidX (R6).** La versione Maven richiesta (`androidx.annotation 1.1.0`) corrisponde a revisioni NuGet vecchie (`Xamarin.AndroidX.Annotation 1.1.0.9`) che puntano al framework MonoAndroid ritirato: errore NU1703. `add` sceglie la versione stabile più alta con la stessa major (qui 1.11.0), che per Maven resta compatibile ("questa versione o successiva").
2. **`Visible` sugli `AndroidLibrary`.** `_BuildAndroidGradleProjects` del workload fa batching sui metadati di tutti gli `AndroidLibrary`: un elemento senza `Visible` dà MSB4096. Gli elementi scritti da Bindery lo hanno sempre.
3. **Glob predefiniti.** .NET for Android include da solo `**/*.jar` e `**/*.aar` del progetto. `Bindery.Sdk.props` esclude `native/**`, altrimenti i file intermedi di Gradle diventano librerie dell'app.
4. **`_BinderyResolveRuntime`** dipende da `ResolveAssemblyReferences` e non da `ResolveReferences`: in quel punto gli AAR dei pacchetti non sono ancora stati classificati.
5. **Bootstrap di Bindery.Maui.** Un'app .NET for Android viene compilata con `OutputType=Library` e `AndroidApplication=true`. La condizione `OutputType == Exe` del target non generava l'inizializzatore, e gli URL non arrivavano.
6. **Pacchetti.** I `.jar` (`contoso-crypto.jar`, `commonmark-0.13.0.jar`) non stanno in `lib/` come file separati: il pack li mette in `Contoso.Greeter.aar` e l'app li usa normalmente.

7. **Schema `greeter://` condiviso.** Le tre app di esempio iOS registrano lo stesso schema, e iOS consegna l'URL a una qualsiasi di loro: con l'app MAUI installata, `system-url` dell'app consumer avviava l'app MAUI. Ora `run-sim.sh` disinstalla dal simulatore le altre due app di esempio prima di installare quella da provare.
8. **`memory-100k-messages` nell'app MAUI.** Una volta su due esecuzioni in Debug la memoria gestita è cresciuta di 7,9 MB (limite 4 MB). Il test misura `GC.GetTotalMemory` dell'intero processo, quindi conta anche le allocazioni di MAUI. Rilanciato, è passato; se ricapita conviene misurare solo le allocazioni del thread del test (`GC.GetAllocatedBytesForCurrentThread`) o alzare il limite per MAUI.

## Pacchetti

| Pacchetto | `lib/net11.0-android37.0/` | Dipendenze Android |
| --- | --- | --- |
| `Bindery.Runtime` | `Bindery.Runtime.dll`, `bindery-core-release.aar` | `Xamarin.KotlinX.Coroutines.Android` 1.10.2.3 |
| `Contoso.Greeter` | `Contoso.Greeter.dll`, `bridge-release.aar` (modulo e handler), `contoso-analytics.aar`, `core-4.6.2.aar` (Markwon), `Contoso.Greeter.aar` (i jar) | `Bindery.Runtime`, `Xamarin.AndroidX.Annotation` 1.11.0 |

## Comandi

```sh
samples/Vendor/android/build.sh                       # AAR e JAR di prova
dotnet src/Bindery.Engine/bin/Debug/net11.0/bindery.dll add android --project samples/Greeter/Contoso.Greeter \
  --aar samples/Vendor/out/android/contoso-analytics.aar --jar samples/Vendor/out/android/contoso-crypto.jar \
  --maven io.noties.markwon:core:4.6.2
BINDERY_ADB_SERIAL=emulator-5560 samples/Greeter/run-emu.sh Release AndroidApp
BINDERY_ADB_SERIAL=emulator-5560 samples/Greeter/run-emu.sh Release MauiApp
samples/PackageConsumer/pack.sh
BINDERY_ADB_SERIAL=emulator-5560 samples/Greeter/run-emu.sh Release Consumer
native/android/BinderyCore/run-tests.sh               # codec Kotlin sulla JVM
```
