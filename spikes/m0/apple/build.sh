#!/bin/bash
# M0 spike: builds BinderyCore and SpikeModule as dynamic frameworks and wraps them in XCFrameworks.
# Usage: build.sh [Debug|Release]
set -euo pipefail
cd "$(dirname "$0")"
CONFIG="${1:-Release}"
OUT="$PWD/out"
rm -rf "$OUT"; mkdir -p "$OUT"

if [ "$CONFIG" = "Debug" ]; then OPT=(-Onone -g); else OPT=(-O); fi

plist() { # name
cat <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleExecutable</key><string>$1</string>
<key>CFBundleIdentifier</key><string>dev.bindery.spike.$1</string>
<key>CFBundleName</key><string>$1</string>
<key>CFBundlePackageType</key><string>FMWK</string>
<key>CFBundleShortVersionString</key><string>0.0.1</string>
<key>CFBundleVersion</key><string>1</string>
<key>MinimumOSVersion</key><string>15.0</string>
</dict></plist>
EOF
}

build_fw() { # name src slice sdk triple extra...
  local name=$1 src=$2 slice=$3 sdk=$4 triple=$5; shift 5
  local fw="$OUT/$slice/$name.framework"
  local mod=${triple/15.0/}
  mkdir -p "$fw/Modules/$name.swiftmodule"
  xcrun --sdk "$sdk" swiftc "${OPT[@]}" -parse-as-library -swift-version 5 \
    -target "$triple" -sdk "$(xcrun --sdk "$sdk" --show-sdk-path)" \
    -module-name "$name" -emit-library -enable-library-evolution \
    -emit-module-path "$fw/Modules/$name.swiftmodule/$mod.swiftmodule" \
    -emit-module-interface-path "$fw/Modules/$name.swiftmodule/$mod.swiftinterface" \
    -Xlinker -install_name -Xlinker "@rpath/$name.framework/$name" \
    "$@" -o "$fw/$name" "$src"
  plist "$name" > "$fw/Info.plist"
}

for pair in "ios-arm64 iphoneos arm64-apple-ios15.0" "ios-arm64-simulator iphonesimulator arm64-apple-ios15.0-simulator"; do
  set -- $pair
  slice=$1 sdk=$2 triple=$3
  build_fw BinderyCore BinderyCore/BinderyCore.swift "$slice" "$sdk" "$triple"
  build_fw SpikeModule SpikeModule/SpikeModule.swift "$slice" "$sdk" "$triple" \
    -F "$OUT/$slice" -I "$OUT/$slice/BinderyCore.framework/Modules" -framework BinderyCore \
    -Xlinker -rpath -Xlinker @executable_path/Frameworks -Xlinker -rpath -Xlinker @loader_path/..
done

for name in BinderyCore SpikeModule; do
  xcodebuild -create-xcframework \
    -framework "$OUT/ios-arm64/$name.framework" \
    -framework "$OUT/ios-arm64-simulator/$name.framework" \
    -output "$OUT/$name.xcframework" >/dev/null
done
echo "Built $CONFIG: $OUT/BinderyCore.xcframework $OUT/SpikeModule.xcframework"
