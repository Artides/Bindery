#!/bin/bash
# Builds a Greeter sample app for Android, runs its self-tests on an emulator or device and exits with their result.
# Usage: run-emu.sh [Debug|Release] [AndroidApp|MauiApp|Consumer] [extra dotnet build args...]
#   BINDERY_ADB_SERIAL picks the device (default: the first one adb lists).
set -euo pipefail
cd "$(dirname "$0")"
CONFIG="${1:-Debug}"; shift || true
APP_NAME="${1:-AndroidApp}"; shift || true
case "$APP_NAME" in
  MauiApp)  PROJECT=Contoso.Greeter.MauiApp; PACKAGE=dev.bindery.samples.greeter.maui ;;
  Consumer) PROJECT=../PackageConsumer/Contoso.Greeter.Consumer; PACKAGE=dev.bindery.samples.greeter.consumer ;;
  *)        PROJECT=Contoso.Greeter.AndroidApp; PACKAGE=dev.bindery.samples.greeter ;;
esac
ADB="${ANDROID_HOME:-$HOME/Library/Android/sdk}/platform-tools/adb"
SERIAL=${BINDERY_ADB_SERIAL:-$("$ADB" devices | awk 'NR>1 && $2=="device" {print $1; exit}')}
[ -n "$SERIAL" ] || { echo "no Android device or emulator"; exit 2; }
A=("$ADB" -s "$SERIAL")

[ "$APP_NAME" = Consumer ] || dotnet build ../../src/Bindery.Engine -c "$CONFIG" -nologo -v q
dotnet build "$PROJECT" -c "$CONFIG" -f net11.0-android -nologo -v q -p:EmbedAssembliesIntoApk=true "$@"
APK=$(ls "$PROJECT"/bin/"$CONFIG"/net11.0-android*/*-Signed.apk | head -1)
"${A[@]}" uninstall "$PACKAGE" >/dev/null 2>&1 || true
"${A[@]}" install -r -t "$APK" >/dev/null
"${A[@]}" logcat -c
"${A[@]}" shell am start -W -n "$PACKAGE/$("${A[@]}" shell cmd package resolve-activity --brief "$PACKAGE" | tail -1 | cut -d/ -f2)" >/dev/null

LOG=$(mktemp)
for _ in $(seq 1 180); do
  "${A[@]}" logcat -d -v raw -s DOTNET:I AndroidRuntime:E Bindery:* >"$LOG" 2>/dev/null || true
  grep -q -E 'BINDERY_TEST RESULT|FATAL EXCEPTION' "$LOG" && break
  sleep 1
done
"${A[@]}" shell am force-stop "$PACKAGE" || true
grep -E 'BINDERY_TEST|FATAL|Exception|Bindery' "$LOG" | head -80 || cat "$LOG"
grep -q 'BINDERY_TEST RESULT: PASS' "$LOG"
