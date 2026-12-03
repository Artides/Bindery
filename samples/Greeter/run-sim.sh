#!/bin/bash
# Builds Contoso.Greeter.App, runs its self-tests on an iOS simulator and exits with their result.
# Usage: run-sim.sh [Debug|Release] [extra dotnet build args...]
set -euo pipefail
cd "$(dirname "$0")"
CONFIG="${1:-Debug}"; shift || true
: "${DEVELOPER_DIR:=/Applications/Xcode_27.2.app/Contents/Developer}"; export DEVELOPER_DIR
dotnet build ../../src/Bindery.Engine -c "$CONFIG" -nologo -v q
dotnet build Contoso.Greeter.App -c "$CONFIG" -r iossimulator-arm64 -nologo -v q "$@"
APP=$(ls -d Contoso.Greeter.App/bin/"$CONFIG"/net11.0-ios/iossimulator-arm64/*.app | head -1)
DEV=$(xcrun simctl list devices available -j | python3 -c '
import json,sys
d=json.load(sys.stdin)["devices"]
print(next(x["udid"] for k,v in sorted(d.items(), reverse=True) if "iOS" in k for x in v if x["name"].startswith("iPhone")))')
xcrun simctl boot "$DEV" 2>/dev/null || true
xcrun simctl bootstatus "$DEV" -b >/dev/null
xcrun simctl install "$DEV" "$APP"
OUT=$(xcrun simctl launch --console-pty --terminate-running-process "$DEV" dev.bindery.samples.greeter --exit 2>&1 | tee /dev/stderr | grep -E 'BINDERY_TEST' || true)
grep -q 'BINDERY_TEST RESULT: PASS' <<<"$OUT"
