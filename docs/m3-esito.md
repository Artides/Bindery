# Bindery — Esito di M3 (dipendenze e packaging iOS)

3 dicembre 2026. Ambiente come in [m0-esito.md](m0-esito.md); simulatore iPhone 18 Pro, iOS 27.2 (vedi sotto per l'iPhone Duo).

## Criteri (§7, M3)

| Criterio | Verifica | Esito |
| --- | --- | --- |
| `bindery add ios` importa un XCFramework statico e uno dinamico, usati dall'handler; una dipendenza SPM viene risolta e compilata | `samples/Vendor` produce due SDK di prova: `ContosoAnalytics` (dinamico, con privacy manifest) e `ContosoCrypto` (statico, senza). Sono stati aggiunti al Greeter con `bindery add ios --xcframework … --xcframework … --spm https://github.com/apple/swift-numerics --version 1.1.1 --product RealModule`. Self-test `vendor-frameworks` e `swift-package` | **PASS** nell'app .NET for iOS (Debug e Release), nell'app MAUI e nell'app consumer. `ContosoCrypto` è linkato dentro `ContosoGreeter.framework`; `ContosoAnalytics.framework` è incorporato nell'app; `RealModule` è compilato da Xcode e fissato da `Package.resolved` |
| `dotnet pack` produce un pacchetto; un'app separata con il solo `PackageReference`, senza CLI, compila e funziona su simulatore e dispositivo | `samples/PackageConsumer/pack.sh` crea `Bindery.Runtime`, `Bindery.Sdk`, `dotnet-bindery` e `Contoso.Greeter` in `artifacts/packages`. `Contoso.Greeter.Consumer` ha un solo `PackageReference` all'integrazione, una cache NuGet propria e nessun file della repo | **[~]** Simulatore: tutti i self-test **PASS**, in Debug e in Release con `TrimMode=full`. Dispositivo: compila per `ios-arm64` (slice iOS device, framework incorporati); l'esecuzione resta una verifica manuale |
| `init`, `generate`, `sync`, `add`, `doctor` come Global Tool e Local Tool, con le opzioni comuni | `dotnet tool install dotnet-bindery --tool-path …` e un tool manifest locale (`dotnet bindery …`), tutti e due dal feed locale | **PASS**. `--project`/`-p`, `--framework`/`-f`, `--configuration`/`-c`, `--platform`, `--verbose`/`-v`, `--output`/`-o` (directory del C# generato per `generate`, file del rapporto per `sync`) |
| `--dry-run` non scrive alcun file | `generate --dry-run` sul Greeter: nessun file del progetto con data successiva all'avvio; unit test `DryRunWritesNothing` per `init` e `add` (confronto dell'albero prima e dopo) | **PASS**. Con `--dry-run` la CLI non fa restore e non compila i progetti referenziati: un progetto mai ripristinato dà un errore esplicito |
| `sync` confronta i contratti con git, segnala breaking change e handler da aggiornare; i file utente restano identici | `sync --base <commit di M1>` sul Greeter: 18 cambiamenti, 0 breaking, l'elenco dei metodi da implementare in `GreeterService.swift`. Un cambio del tipo di ritorno di `AddAsync` dà BND5007 e, con `--fail-on-breaking`, exit code 1. L'hash dell'handler è stato controllato prima e dopo. 10 unit test di `ContractDiff` più un test end-to-end su un repository git temporaneo | **PASS** |
| `doctor` segnala con BND5xxx l'assenza di Xcode, workload o JDK | Unit test con `IDoctorProbe` finto: BND5002 (Xcode assente), BND5006 (versione sbagliata, con il `DEVELOPER_DIR` da usare), BND5003 (workload), BND5004 (JDK assente, 1.8 o 11), BND5005 (Android SDK). Sulla macchina reale segnala davvero BND5006 con l'Xcode 27.1 predefinito | **PASS** |
| Il privacy manifest del modulo è nel bundle dell'app compilata | `Frameworks/ContosoGreeter.framework/PrivacyInfo.xcprivacy` e `Frameworks/ContosoAnalytics.framework/PrivacyInfo.xcprivacy` nell'app da sorgenti e nell'app consumer | **PASS** |
| `dotnet pack` su Linux fallisce con BND3002 | `dotnet pack … -p:BinderyHostIsMac=false` | **[~]** BND3002, nessun pacchetto prodotto; la build solo `net11.0` passa. Verificato simulando l'host, non su una macchina Linux reale |

Unit test: 106 (`dotnet test --solution Bindery.Tests.slnf`), più i 71 controlli Swift. NativeAOT `ios-arm64` dell'app di esempio con le dipendenze vendor: nessun avviso. Nessuna regressione dei self-test di M1 e M2.

## Implementazione

- **Comandi.** `generate` e `sync` hanno una forma interna (con `--project-dir`, da un response file MSBuild) e una forma CLI. La forma CLI lancia con `dotnet msbuild` i target `BinderyCliGenerate` / `BinderyCliSync` del progetto, così vede gli stessi sorgenti, riferimenti ed Engine della build; il response file sta in una cartella temporanea. `init` crea `bindery.json`, lo scheletro `native/` e `native/.gitignore`, e stampa i passi successivi; non tocca i file esistenti. `add android` risponde che arriverà con M4.
- **`sync` senza snapshot.** I contratti alla revisione sono letti con `git ls-tree` / `git show` (solo `.cs` e `bindery.json`, esclusi `obj/`, `bin/`, `native/`), senza toccare l'albero di lavoro. I sorgenti generati da MSBuild in `obj/` (global using, assembly info) sono riusati dalla versione corrente. Le due IR sono confrontate da `ContractDiff`. È breaking tutto ciò che rompe un peer compilato con il contratto precedente: un servizio o un metodo rimosso, una firma cambiata (il `CancellationToken` non conta, perché non viaggia), una proprietà obbligatoria aggiunta o rimossa, qualsiasi cambio di tipo di una proprietà (nullabilità compresa: una DTO può viaggiare nei due versi), un membro di enum aggiunto o rimosso.
- **XCFramework vendor.** `XcframeworkInfo` legge `Info.plist` (slice device e simulatore) e il primo binario (archivio `!<arch>` o Mach-O `MH_DYLIB`). I framework statici si linkano nel modulo; quelli dinamici l'Engine li scrive in `obj/…/bindery/native-references.txt`, e i target li aggiungono come `NativeReference` nel sidecar `.resources` del pacchetto, dopo `_BuildXcodeProjects`: il batching di quel target esige che ogni `NativeReference` abbia i metadati dei suoi elementi. Avvisi: BND4003 per una slice mancante, BND4005 per un privacy manifest assente.
- **Swift Package.** Il generatore del progetto Xcode, già pronto da M1, ora è verificato. Xcode scrive `project.xcworkspace/xcshareddata/swiftpm/Package.resolved`, che va committato insieme al `.xcodeproj`.
- **Packaging.** `src/Bindery.Sdk/Bindery.Sdk.csproj` impacchetta `build/` e pubblica l'Engine in `tools/`, il percorso predefinito di `BinderyEngineCommand`. `dotnet-bindery` è l'Engine con `PackAsTool`. Nel pacchetto di integrazione, l'Engine referenziato dal sample ha `PrivateAssets="all"`, quindi l'unica dipendenza è `Bindery.Runtime`.
- **BND3002 anticipato.** Il controllo ora gira nel build esterno, prima di `DispatchToInnerBuilds`. Prima la build iOS interna falliva con BND3001 e BND3002 non compariva mai.

## Note

1. **Simulatore iPhone Duo.** Dopo un alert "Aprire in …?" rimasto aperto, il simulatore iPhone Duo (due display) di iOS 27.2 smette di inoltrare lo stdout dell'app a `simctl launch --console-pty`, e l'app non termina. Sullo schermo i test risultano passati. `run-sim.sh` ora sceglie il più recente iPhone non Duo; `BINDERY_SIM_UDID` permette di scegliere un simulatore preciso.
2. **Versione fissa `0.1.0-dev`.** Per non usare bit vecchi, l'app consumer e le prove del tool usano una cache NuGet propria. `pack.sh` svuota quella dell'app consumer.

## Comandi

```sh
export DEVELOPER_DIR=/Applications/Xcode_27.2.app/Contents/Developer
samples/Vendor/build.sh                               # ricostruisce gli XCFramework di prova
samples/Greeter/run-sim.sh Release App                # sample da sorgenti, con dipendenze vendor e SPM
samples/PackageConsumer/pack.sh                       # pacchetti in artifacts/packages
samples/Greeter/run-sim.sh Release Consumer           # app separata con il solo PackageReference
dotnet tool install dotnet-bindery --tool-path /tmp/bt --add-source artifacts/packages --version 0.1.0-dev
/tmp/bt/bindery doctor
/tmp/bt/bindery sync -p samples/Greeter/Contoso.Greeter --base HEAD~1
```
