#!/bin/bash
# Builds the two stand-in vendor SDKs used by the Greeter sample:
#   out/ContosoAnalytics.xcframework  dynamic, with PrivacyInfo.xcprivacy
#   out/ContosoCrypto.xcframework     static, no privacy manifest
# They are then imported with: bindery add ios --xcframework out/<name>.xcframework
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
OUT="$HERE/out"
MIN_IOS=15.0
: "${DEVELOPER_DIR:=/Applications/Xcode_27.2.app/Contents/Developer}"; export DEVELOPER_DIR

build() { # name linkage
  local name=$1 linkage=$2 work="$OUT/.work/$1" args=()
  rm -rf "$work" "$OUT/$name.xcframework"; mkdir -p "$work"
  for spec in "ios-arm64 iphoneos arm64-apple-ios" "ios-arm64-simulator iphonesimulator arm64-apple-ios-simulator"; do
    set -- $spec; local slice=$1 sdk=$2 triple=$3
    local fw="$work/$slice/$name.framework"
    mkdir -p "$fw/Modules/$name.swiftmodule"
    local kind=(-emit-library -Xlinker -install_name -Xlinker "@rpath/$name.framework/$name")
    [ "$linkage" = static ] && kind=(-emit-library -static)
    xcrun --sdk "$sdk" swiftc -O -parse-as-library -swift-version 5 -enable-library-evolution \
      -target "${triple/apple-ios/apple-ios$MIN_IOS}" -sdk "$(xcrun --sdk "$sdk" --show-sdk-path)" \
      -module-name "$name" "${kind[@]}" \
      -emit-module-interface-path "$fw/Modules/$name.swiftmodule/$triple.swiftinterface" \
      -emit-module-path "$work/$slice/$name.swiftmodule" \
      -o "$fw/$name" "$HERE/$name"/*.swift
    [ -f "$HERE/$name/PrivacyInfo.xcprivacy" ] && cp "$HERE/$name/PrivacyInfo.xcprivacy" "$fw/"
    cat > "$fw/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleExecutable</key><string>$name</string>
<key>CFBundleIdentifier</key><string>com.contoso.$(echo "$name" | tr '[:upper:]' '[:lower:]')</string>
<key>CFBundleName</key><string>$name</string>
<key>CFBundlePackageType</key><string>FMWK</string>
<key>CFBundleShortVersionString</key><string>1.0</string>
<key>CFBundleVersion</key><string>1</string>
<key>MinimumOSVersion</key><string>$MIN_IOS</string>
</dict></plist>
PLIST
    args+=(-framework "$fw")
  done
  xcodebuild -create-xcframework "${args[@]}" -output "$OUT/$name.xcframework" >/dev/null
  echo "$OUT/$name.xcframework ($linkage)"
}

build ContosoAnalytics dynamic
build ContosoCrypto static
rm -rf "$OUT/.work"
