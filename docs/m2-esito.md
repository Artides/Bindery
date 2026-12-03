# Bindery — Esito di M2 (comunicazione completa iOS)

3 dicembre 2026. Ambiente come in [m0-esito.md](m0-esito.md); simulatore iPhone Duo, iOS 27.2.

## Criteri (§7, M2)

Ogni criterio è un self-test di `samples/Greeter/Shared/SelfTests.cs`. Gira sia nell'app .NET for iOS sia nell'app MAUI, in Debug e in Release (`TrimMode=full`): `samples/Greeter/run-sim.sh <Debug|Release> <App|MauiApp>`.

| Criterio | Self-test | Esito |
| --- | --- | --- |
| 1.000 eventi completi e in ordine | `stream-1000-in-order` | **PASS**, con `EventBufferCapacity` ≥ 1.000 (vedi sotto) |
| La cancellazione ferma il flusso nativo | `stream-cancel-stops-native`, `stream-early-exit-stops-native` | **PASS**: `onTermination(.cancelled)` scatta in Swift sia con il token sia con un `break` |
| Un errore nativo chiude il flusso con l'eccezione corrispondente | `stream-error` | **PASS**: `NativeServiceException("streamFailed")` dopo i 3 elementi |
| Il token cancellato arriva all'handler Swift; `OperationCanceledException` in C# | `cancel-reaches-handler` | **PASS** |
| 100 richieste concorrenti, ciascuna con la sua risposta | `concurrency` | **PASS** (100 `Greet` + 2.000 `Add`) |
| Servizio inverso chiamato da Swift durante una richiesta, con risultato o errore tipizzato | `reverse-service` | **PASS**: risultato, `NativeServiceException("negative")` attraverso C# → Swift → C#, 50 chiamate parallele |
| View controller presentato tramite il contesto, da app MAUI e da app .NET for iOS | `present-view-controller` | **PASS** in entrambe |
| Hook di apertura URL consegnato; nell'app MAUI senza codice | `system-url`, `open-url` | **PASS**: l'URL aperto da iOS passa per `scene:openURLContexts:`. Nell'app iOS c'è la riga dell'hook; nell'app MAUI non c'è codice e lo collega Bindery.Maui. Controprova: con `BinderyMauiAutoRegister=false` il test fallisce |
| `[MainThread]` eseguito sul main thread | `main-thread` | **PASS**; il metodo non annotato non gira sul main thread |
| Chiudere il contenitore DI con richieste pendenti dà `ObjectDisposedException` | `dispose-fails-pending` | **PASS** (anche nei unit test) |
| 100.000 messaggi senza crescita della memoria oltre soglia | `memory-100k-messages` | **PASS**: soglie 4 MB per l'heap gestito e 32 MB per il footprint del processo (`task_vm_info.phys_footprint`, .NET e Swift insieme). Misurati: circa 0 KB gestiti e 1,5 MB di footprint |
| Test Swift di codifica e decodifica per ogni riga della tabella dei tipi | `native/apple/BinderyCore/run-tests.sh` | **PASS**, 71 controlli, inclusa una DTO completa scritta come la scrive il codec C#. Il test è eseguito anche da `dotnet test` su macOS |

Unit test .NET: 79 (`dotnet test --solution Bindery.Tests.slnf`). NativeAOT `ios-arm64` dell'app di esempio: nessun avviso.

## Implementazione

- **Lifecycle senza nuove funzioni C.** Gli inoltri dell'host (`BinderyLifecycle.OpenUrlAsync`, `OpenUrlContexts`, `RegisteredForRemoteNotificationsAsync`, `FailedToRegister…`, `ReceivedRemoteNotificationAsync`) sono richieste al servizio riservato `bindery/lifecycle`, gestito dal core Swift. Gli osservatori `BinderyLifecycleObserver` sono chiamati sul main thread. La superficie C resta `bnd_initialize` / `bnd_send`.
- **Eventi prima del contenitore.** Un URL a freddo può arrivare prima che esista il messenger: `BinderyLifecycle` ne conserva fino a 32 (scartando i più vecchi) e li consegna dopo la registrazione dei moduli.
- **Bindery.Maui senza codice.** Il pacchetto aggiunge all'app, con i target `buildTransitive`, un module initializer che abilita l'integrazione. `AddBindery()`, chiamato da `Add<Pacchetto>()`, registra allora una `LifecycleEventRegistration` di MAUI (`SceneWillConnect` per l'URL a freddo, `SceneOpenUrl`). Non usa reflection. In alternativa: `BinderyMauiAutoRegister=false` e `builder.UseBindery()`.
- **Contesto UI.** `BinderyContext.present(_:animated:)` e `dismiss(_:animated:)` si aggiungono a `activeScene`, `keyWindow` e `topViewController`.
- **Correzione nel core Swift.** Il task di una richiesta in arrivo ora è registrato sotto lock prima di partire: prima una richiesta molto veloce poteva lasciare una voce orfana, e una `cancel` poteva non trovare il task.

## Punti da decidere

1. **Eventi persi con produttori veloci.** §4.3 prevede un buffer di 64 elementi con scarto del più vecchio; il criterio M2 chiede 1.000 eventi completi. In Release un produttore Swift che emette 1.000 elementi di seguito ne perdeva 16. Le due regole si contraddicono per i produttori a raffica. Per ora vale §4.3, con due aggiunte: un avviso su `ILogger` al primo scarto di ogni flusso, e l'esempio che imposta `EventBufferCapacity = 2048`. **Proposta:** una contropressione vera, cioè crediti dal lato .NET (`ack` ogni N eventi) e il produttore Swift/Kotlin che sospende `yield` quando i crediti finiscono. Lo scarto resterebbe una scelta per i flussi di stato (sensori, posizione). È un cambiamento del protocollo, da fare prima di M4 per non implementarlo due volte.
2. **Push in MAUI.** MAUI 11 non espone eventi di lifecycle per le notifiche push su iOS (solo `SceneOpenUrl`, `SceneWillConnect`, `OpenUrl`). Con Bindery.Maui gli URL non richiedono codice; le push restano una riga per hook nell'`AppDelegate` (`MauiUIApplicationDelegate`).
3. **`simctl openurl` su iOS 27** mostra la conferma "Aprire in …?" e non è automatizzabile. Il self-test apre l'URL dall'app stessa con `UIApplication.OpenUrl`, che passa dallo stesso `scene:openURLContexts:` senza conferma.

## Comandi

```sh
export DEVELOPER_DIR=/Applications/Xcode_27.2.app/Contents/Developer
dotnet test --solution Bindery.Tests.slnf            # unit test .NET + test Swift del codec
samples/Greeter/run-sim.sh Release App               # app .NET for iOS
samples/Greeter/run-sim.sh Release MauiApp           # app MAUI con Bindery.Maui
```
