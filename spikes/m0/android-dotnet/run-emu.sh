#!/bin/bash
# M0 spike: install an APK on the running emulator, launch it and wait for the BINDERY_M0 result line.
# Usage: run-emu.sh <apk> [serial]
set -euo pipefail
export PATH=$HOME/Library/Android/sdk/platform-tools:$PATH
APK="$1"; S=${2:+-s $2}
adb $S install -r -t "$APK" >/dev/null
adb $S logcat -c
adb $S shell am force-stop dev.bindery.spike.android
adb $S shell monkey -p dev.bindery.spike.android -c android.intent.category.LAUNCHER 1 >/dev/null 2>&1
for i in $(seq 1 90); do
  out=$(adb $S logcat -d -s BINDERY_M0:I AndroidRuntime:E DOTNET:E monodroid:E 2>/dev/null | grep -E 'RESULT|FATAL|Exception' || true)
  if [ -n "$out" ]; then echo "$out" | head -20; exit 0; fi
  sleep 1
done
echo "BINDERY_M0 RESULT: FAIL no result within 90s"; adb $S logcat -d | tail -40
