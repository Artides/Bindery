# Bindery — Esito di M0 (spike interop)

> Resoconto storico delle verifiche. Per il flusso corrente, vedi il [README](../README.md).

3 dicembre 2026. Codice usa e getta in `spikes/m0/`.

## Decisione

**Si prosegue.** D1–D5 sono confermate senza modifiche. La sola correzione riguarda il packaging (assunzione 3 / R2): il target di packaging crea il sidecar `.resources` invocando il task del workload.

## Ambiente

| Componente | Versione |
| --- | --- |
| .NET SDK | 11.0.100, workload `ios` 27.2.11039, `android` 37.2.31 |
| Xcode | 27.2 (`DEVELOPER_DIR=/Applications/Xcode_27.2.app/...`); 27.1 è rifiutato dal workload |
| Swift | 6.4.2 |
| Android | AGP 8.9.1, Gradle 8.11.1, Kotlin 2.0.21, JDK 21 |
| Simulatore | iOS 27.0, iPhone 18 Pro |
| Emulatori | API 28 (arm64), API 37 (arm64, pagine da 16 KB) |

## Criteri

Ogni prova: 10.000 messaggi C# → nativo → C#, dimensione casuale 0–4 KB, metà con risposta dal main thread e metà da un thread in background, confronto byte per byte.

| Criterio | Esito |
| --- | --- |
| iOS Debug, simulatore (CoreCLR, interprete) | **PASS**, 132 ms |
| iOS Release, simulatore (CoreCLR, ReadyToRun, `TrimMode=full`) | **PASS**, 107 ms, nessun avviso di trimming |
| iOS NativeAOT, dispositivo (`ios-arm64`, `PublishAot`) | **Compila e linka**: eseguibile unico di 2,5 MB con i due framework. Nessun dispositivo collegato: **esecuzione da verificare a mano**. |
| Callback `[UnmanagedCallersOnly]` da main thread e da thread in background | **PASS** su tutte le configurazioni (5.000 + 5.000, `wrongThread=0`) |
| Due framework Swift (core e modulo); il modulo si registra nel core con una funzione C | **PASS** |
| Class library non-binding impacchettata con `dotnet pack` e consumata da un'app separata | **PASS dopo correzione** (vedi sotto); build con il solo `PackageReference`, output nativi locali rimossi |
| Variante statica | Non provata: la dinamica funziona |
| Android Debug, API 28 e API 37 (CoreCLR + JIT) | **PASS**, 810 ms e 1.017 ms |
| Android Release, trimming completo + R8, API 28 e API 37 | **PASS**; R8 conserva il bridge grazie al `proguard.txt` dell'AAR |
| Android NativeAOT (best effort), API 37 | **PASS**, `dynamicCode=False` |

## Assunzioni

| # | Esito |
| --- | --- |
| 1 | Vera: `LibraryImport("@rpath/BinderyCore.framework/BinderyCore")` si risolve con CoreCLR. Con NativeAOT il nome è risolto in modo lazy (verificato nel binario). |
| 2 | Vera: `JniNativeMethod(byte* name, byte* signature, IntPtr fn)` più `RegisterNatives(JniObjectReference, ReadOnlySpan<JniNativeMethod>)`. Nella callback la transizione si fa con `JniEnvironment.BeginMarshalMethod`/`EndMarshalMethod`. |
| 3 | **Falsa.** `_CreateBindingResourcePackage` è collegato solo ai binding project (`IsBindingProject`) e dipende da `_ExpandNativeReferences`, che in una libreria senza RID fallisce. Soluzione: un target proprio, dopo `CoreCompile`, che chiama il task `CreateBindingResourcePackage`. Il target di pack del workload (`_IncludeBindingResourcesInNuGetPackage`) include poi il `.resources.zip` per ogni progetto, e l'app lo espande da `ProjectReference` o `PackageReference`. |
| 4 | Vera: `@c public func` esporta il simbolo C in Swift 6.4. |
| 5 | Stdlib vera (`Xamarin.Kotlin.StdLib`). Coroutines da verificare in M4. |
| 6 | Vera. |
| 7, 8 | Fuori da M0 (M4). |

## Note per M1

- **Xcode.** `doctor` deve leggere la versione richiesta dal workload; in CI va impostato `DEVELOPER_DIR`.
- **Nomi dei P/Invoke.** L'SDK iOS interpreta i nomi di libreria nella forma `X.framework/X` e aggiunge `-framework X` al link: senza il `.resources` corretto il link fallisce con `framework 'X' not found`. È la diagnostica da intercettare con BND3xxx.
- **Moduli Swift.** I file `.swiftmodule` nel framework usano il target triple senza la versione minima (`arm64-apple-ios`, `arm64-apple-ios-simulator`).
- **NativeAOT su iOS** si ottiene solo con `dotnet publish` per un RID dispositivo. `dotnet build -p:PublishAot=true` sul simulatore resta CoreCLR, con il solo feature switch `IsDynamicCodeSupported=false`. Il test in CI di NativeAOT richiede quindi un dispositivo, oppure si limita alla compilazione e al link.
- **App Android in Debug.** Il fast deployment non mette le assembly nell'APK: i test automatici usano `EmbedAssembliesIntoApk=true` oppure il target `Install`.
- **TrimMode e NativeAOT.** Impostare `TrimMode` insieme a `PublishAot` produce un avviso del workload iOS: i template di Bindery non devono impostarlo.
