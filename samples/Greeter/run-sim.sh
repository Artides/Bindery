#!/bin/bash
# Builds a Greeter sample app, runs its self-tests on an iOS simulator and exits with their result.
# Usage: run-sim.sh [Debug|Release] [App|MauiApp] [extra dotnet build args...]
set -euo pipefail
cd "$(dirname "$0")"
CONFIG="${1:-Debug}"; shift || true
APP_NAME="${1:-App}"; shift || true
PROJECT="Contoso.Greeter.$APP_NAME"
BUNDLE_ID=$([ "$APP_NAME" = MauiApp ] && echo dev.bindery.samples.greeter.maui || echo dev.bindery.samples.greeter)
: "${DEVELOPER_DIR:=/Applications/Xcode_27.2.app/Contents/Developer}"; export DEVELOPER_DIR

dotnet build ../../src/Bindery.Engine -c "$CONFIG" -nologo -v q
dotnet build "$PROJECT" -c "$CONFIG" -f net11.0-ios -r iossimulator-arm64 -nologo -v q "$@"
APP=$(ls -d "$PROJECT"/bin/"$CONFIG"/net11.0-ios/iossimulator-arm64/*.app | head -1)
DEV=$(xcrun simctl list devices available -j | python3 -c '
import json,sys
d=json.load(sys.stdin)["devices"]
print(next(x["udid"] for k,v in sorted(d.items(), reverse=True) if "iOS" in k for x in v if x["name"].startswith("iPhone")))')
xcrun simctl boot "$DEV" 2>/dev/null || true
xcrun simctl bootstatus "$DEV" -b >/dev/null
xcrun simctl install "$DEV" "$APP"

LOG=$(mktemp)
xcrun simctl launch --console-pty --terminate-running-process "$DEV" "$BUNDLE_ID" --exit >"$LOG" 2>&1 || true
grep -E 'BINDERY_TEST|Unhandled|Exception' "$LOG" || cat "$LOG"
grep -q 'BINDERY_TEST RESULT: PASS' "$LOG"
