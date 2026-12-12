# Bindery — Esito di M1 (fetta verticale iOS)

> Resoconto storico delle verifiche. Per il flusso corrente, vedi il [README](../README.md).

3 dicembre 2026. Ambiente come in [m0-esito.md](m0-esito.md).

## Criteri (§7, M1)

| Criterio | Esito |
| --- | --- |
| Da un clone pulito (`obj/`, `bin/`, `Generated/`, `.bindery/` rimossi) `dotnet build` genera Swift e C#, archivia il framework con Xcode, impacchetta `Contoso.Greeter.resources.zip` e compila l'app; il proxy restituisce il valore dell'handler | **PASS** (`samples/Greeter/run-sim.sh`) |
| Cambiare la firma di un metodo fa fallire la build nella compilazione Swift | **PASS**: `GreeterService.swift:6:13: error: type 'GreeterService' does not conform to protocol 'GreeterServiceProtocol'` |
| Errore dell'handler → `NativeServiceException` con stesso codice e dettagli; stub → `NativeMethodNotImplementedException` | **PASS** (self-test `typed-error`, `not-implemented`) |
| BND1001 per un tipo non supportato, BND1003 per un metodo sincrono | **PASS** (unit test, con file e riga nel formato MSBuild) |
| Unit test: codec per ogni tipo dell'MVP, protocollo, correlazione, IR, codice generato contro file di riferimento | **PASS**, 72 test (`dotnet test --solution Bindery.Tests.slnf`) |
| `PublishAot` + `TrimMode=full` senza avvisi | **PASS**: Release simulatore con `TrimMode=full` (self-test verdi) e NativeAOT `ios-arm64` senza avvisi, nessun assembly IL nel bundle. Esecuzione su dispositivo da verificare a mano (nessun dispositivo collegato) |
| BND3001 sul target iOS fuori da macOS | **PASS** simulato con `-p:BinderyHostIsMac=false`; il target `net11.0` resta compilabile |

Self-test sul simulatore (Debug e Release): `greet`, `add`, `typed-error`, `not-implemented`, `echo-all-types` (tutti i tipi dell'MVP, valori limite inclusi), `cancelled-before-send`, `concurrency` (2.000 chiamate parallele).

## Correzioni e scelte emerse

- **Glob MSBuild e `.xcodeproj`.** I glob trovano solo file: il progetto Xcode si individua da `*.xcodeproj/project.pbxproj`.
- **Solo arm64.** BinderyCore e i moduli generati hanno slice arm64 (dispositivo e simulatore su Apple silicon). Il `Bindery.xcconfig` generato fissa `ARCHS = arm64`; il RID `iossimulator-x64` non è supportato.
- **Scene lifecycle.** Con l'SDK iOS 27 un'app senza `UIApplicationSceneManifest` non compila (MT7199): l'app di esempio usa `SceneDelegate`.
- **Contenitore DI.** Nel framework condiviso ci sono solo le astrazioni: l'app aggiunge `Microsoft.Extensions.DependencyInjection`.
- **`PublishAot` da riga di comando.** Come proprietà globale arriva, durante il restore, ai target `net11.0` delle librerie multi-target (NETSDK1203). Va messo nel progetto dell'app (l'esempio usa `-p:SampleAot=true`). L'Engine ignora comunque `RuntimeIdentifier`, `PublishAot`, `SelfContained` e `TrimMode` globali.
- **`Generated/` dopo un clone.** Se manca `Generated/BinderyRegistration.swift` lo stamp in `obj/` viene invalidato e la generazione riparte. Il `.gitignore` copre `**/native/**/Generated/`.
- **`dotnet test`.** L'SDK 11 richiede Microsoft.Testing.Platform (`global.json`). Sulla soluzione intera il comando chiede un dispositivo per ogni progetto con TFM mobile, anche se non è un test: i test si lanciano con `Bindery.Tests.slnf`.
- **Aprire il `.xcodeproj` in Xcode** funziona senza build; per compilarlo in Xcode serve prima una `dotnet build`, che estrae `BinderyCore.xcframework` in `native/apple/.bindery/`.

## Comandi

```sh
export DEVELOPER_DIR=/Applications/Xcode_27.2.app/Contents/Developer
dotnet build Bindery.slnx
dotnet test --solution Bindery.Tests.slnf
samples/Greeter/run-sim.sh Debug      # oppure Release
dotnet publish samples/Greeter/Contoso.Greeter.App -c Release -r ios-arm64 -p:SampleAot=true -p:EnableCodeSigning=false
```
