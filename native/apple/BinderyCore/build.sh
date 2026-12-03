#!/bin/bash
# Builds BinderyCore.xcframework (dynamic, library evolution) for iOS device and simulator.
# Usage: build.sh <Debug|Release> <output dir>
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
CONFIG="${1:-Release}"
OUT="${2:-$HERE/out}"
NAME=BinderyCore
MIN_IOS=15.0
WORK="$OUT/.work"
rm -rf "$WORK" "$OUT/$NAME.xcframework"; mkdir -p "$WORK"
if [ "$CONFIG" = "Debug" ]; then OPT=(-Onone -g); else OPT=(-O -g); fi
SOURCES=("$HERE"/Sources/*.swift)

for spec in "ios-arm64 iphoneos arm64-apple-ios" "ios-arm64-simulator iphonesimulator arm64-apple-ios-simulator"; do
  set -- $spec; slice=$1 sdk=$2 triple=$3
  target="${triple/apple-ios/apple-ios$MIN_IOS}"
  fw="$WORK/$slice/$NAME.framework"
  mkdir -p "$fw/Modules/$NAME.swiftmodule"
  xcrun --sdk "$sdk" swiftc "${OPT[@]}" -parse-as-library -swift-version 5 \
    -target "$target" -sdk "$(xcrun --sdk "$sdk" --show-sdk-path)" \
    -module-name "$NAME" -emit-library -enable-library-evolution \
    -emit-module-path "$fw/Modules/$NAME.swiftmodule/$triple.swiftmodule" \
    -emit-module-interface-path "$fw/Modules/$NAME.swiftmodule/$triple.swiftinterface" \
    -Xlinker -install_name -Xlinker "@rpath/$NAME.framework/$NAME" \
    -o "$fw/$NAME" "${SOURCES[@]}"
  rm -f "$fw/Modules/$NAME.swiftmodule/$triple.swiftmodule" # keep the stable .swiftinterface only (R4)
  if [ -d "$fw/$NAME.dSYM" ]; then mv "$fw/$NAME.dSYM" "$WORK/$slice/$NAME.framework.dSYM"; fi
  cat > "$fw/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleExecutable</key><string>$NAME</string>
<key>CFBundleIdentifier</key><string>dev.bindery.core</string>
<key>CFBundleName</key><string>$NAME</string>
<key>CFBundlePackageType</key><string>FMWK</string>
<key>CFBundleShortVersionString</key><string>1.0</string>
<key>CFBundleVersion</key><string>1</string>
<key>MinimumOSVersion</key><string>$MIN_IOS</string>
</dict></plist>
PLIST
done

ARGS=()
for slice in ios-arm64 ios-arm64-simulator; do
  ARGS+=(-framework "$WORK/$slice/$NAME.framework")
  [ -d "$WORK/$slice/$NAME.framework.dSYM" ] && ARGS+=(-debug-symbols "$WORK/$slice/$NAME.framework.dSYM")
done
xcodebuild -create-xcframework "${ARGS[@]}" \
  -output "$OUT/$NAME.xcframework" >/dev/null
rm -rf "$WORK"
echo "BinderyCore ($CONFIG) -> $OUT/$NAME.xcframework"
