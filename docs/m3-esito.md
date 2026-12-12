# Bindery — Esito di M3 (dipendenze e packaging iOS)

> Resoconto storico delle verifiche. Per il flusso corrente, vedi il [README](../README.md).

3 dicembre 2026. Ambiente come in [m0-esito.md](m0-esito.md); simulatore iPhone 18 Pro, iOS 27.2 (vedi sotto per l'iPhone Duo).

## Criteri (§7, M3)

| Criterio | Verifica | Esito |
| --- | --- | --- |
| Uso di XCFramework statici e dinamici e prodotti SwiftPM | `samples/Vendor` produce due SDK di prova: `ContosoAnalytics` (dinamico, con privacy manifest) e `ContosoCrypto` (statico, senza). Self-test `vendor-frameworks` e `swift-package` | **PASS** nell'app .NET for iOS (Debug e Release), nell'app MAUI e nell'app consumer. `ContosoCrypto` è linkato dentro `ContosoGreeter.framework`; `ContosoAnalytics.framework` è incorporato nell'app; `RealModule` è compilato da Xcode e fissato da `Package.resolved` |
| Un’app separata consuma il pacchetto di integrazione | La verifica usa un feed locale e una cache NuGet separata | **[~]** Simulatore: tutti i self-test **PASS**, in Debug e in Release con `TrimMode=full`. Dispositivo: compila per `ios-arm64` (slice iOS device, framework incorporati); l'esecuzione resta una verifica manuale |
| Il privacy manifest del modulo è nel bundle dell'app compilata | `Frameworks/ContosoGreeter.framework/PrivacyInfo.xcprivacy` e `Frameworks/ContosoAnalytics.framework/PrivacyInfo.xcprivacy` nell'app da sorgenti e nell'app consumer | **PASS** |
| `dotnet pack` su Linux fallisce con BND3002 | `dotnet pack … -p:BinderyHostIsMac=false` | **[~]** BND3002, nessun pacchetto prodotto; la build solo `net11.0` passa. Verificato simulando l'host, non su una macchina Linux reale |

Unit test: 106 (`dotnet test --solution Bindery.Tests.slnf`), più i 71 controlli Swift. NativeAOT `ios-arm64` dell'app di esempio con le dipendenze vendor: nessun avviso. Nessuna regressione dei self-test di M1 e M2.

## Implementazione

- **XCFramework vendor.** `XcframeworkInfo` legge `Info.plist` (slice device e simulatore) e il primo binario (archivio `!<arch>` o Mach-O `MH_DYLIB`). I framework statici si linkano nel modulo; quelli dinamici l'Engine li scrive in `obj/…/bindery/native-references.txt`, e i target li aggiungono come `NativeReference` nel sidecar `.resources` del pacchetto, dopo `_BuildXcodeProjects`: il batching di quel target esige che ogni `NativeReference` abbia i metadati dei suoi elementi. Avvisi: BND4003 per una slice mancante, BND4005 per un privacy manifest assente.
- **Swift Package.** Il generatore del progetto Xcode, già pronto da M1, ora è verificato. Xcode scrive `project.xcworkspace/xcshareddata/swiftpm/Package.resolved`, che va committato insieme al `.xcodeproj`.
- **BND3002 anticipato.** Il controllo ora gira nel build esterno, prima di `DispatchToInnerBuilds`. Prima la build iOS interna falliva con BND3001 e BND3002 non compariva mai.

## Note

1. **Simulatore iPhone Duo.** Dopo un alert "Aprire in …?" rimasto aperto, il simulatore iPhone Duo (due display) di iOS 27.2 smette di inoltrare lo stdout dell'app a `simctl launch --console-pty`, e l'app non termina. Sullo schermo i test risultano passati. `run-sim.sh` ora sceglie il più recente iPhone non Duo; `BINDERY_SIM_UDID` permette di scegliere un simulatore preciso.

## Ripetere le verifiche con la versione corrente

```sh
samples/Vendor/build.sh                               # ricostruisce gli XCFramework di prova
samples/PackageConsumer/pack.sh                       # pacchetti in artifacts/packages
samples/Greeter/run-sim.sh Release App                # sample con dipendenze vendor e SPM
samples/Greeter/run-sim.sh Release Consumer           # app separata con il solo PackageReference
```
