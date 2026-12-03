#!/bin/bash
# Builds BinderyCore for the Mac and runs the Swift codec tests against the Engine's golden models.
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
GOLDEN="$HERE/../../../tests/Bindery.Engine.Tests/Golden/swift"
OUT="$(mktemp -d)"
trap 'rm -rf "$OUT"' EXIT
xcrun swiftc -parse-as-library -swift-version 5 -module-name BinderyCore -emit-library -enable-library-evolution \
  -emit-module -emit-module-path "$OUT/BinderyCore.swiftmodule" -Xlinker -install_name -Xlinker @rpath/libBinderyCore.dylib \
  -o "$OUT/libBinderyCore.dylib" "$HERE"/Sources/*.swift
xcrun swiftc -parse-as-library -swift-version 5 -module-name CodecTests -I "$OUT" -L "$OUT" -lBinderyCore -Xlinker -rpath -Xlinker "$OUT" \
  -o "$OUT/codec-tests" "$GOLDEN/BinderyModels.swift" "$HERE"/Tests/*.swift
"$OUT/codec-tests"
