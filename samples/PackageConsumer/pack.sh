#!/bin/bash
# Packs Bindery.Runtime, Bindery.Sdk, dotnet-bindery and the Contoso.Greeter integration package into
# artifacts/packages, and empties the consumer's private package cache so it sees the new bits.
set -euo pipefail
cd "$(dirname "$0")/../.."
case "$(xcodebuild -version 2>/dev/null | head -1)" in
  "Xcode 27.2"*) ;;
  *) echo "pack.sh: Xcode 27.2 is required; select it or export DEVELOPER_DIR" >&2; exit 2 ;;
esac
OUT=artifacts/packages
rm -rf "$OUT" artifacts/consumer-packages
for p in src/Bindery.Runtime src/Bindery.Sdk src/Bindery.Engine samples/Greeter/Contoso.Greeter; do
  dotnet pack "$p" -c Release -o "$OUT" -nologo -v q
done
ls "$OUT"
