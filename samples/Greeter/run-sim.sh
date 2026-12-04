#!/bin/bash
# Builds a Greeter sample app, runs its self-tests on an iOS simulator and exits with their result.
# Usage: run-sim.sh [Debug|Release] [App|MauiApp|Consumer] [extra dotnet build args...]
#   Consumer: the separate app that uses the packages in artifacts/packages (run ../PackageConsumer/pack.sh first).
set -euo pipefail
cd "$(dirname "$0")"
CONFIG="${1:-Debug}"; shift || true
APP_NAME="${1:-App}"; shift || true
case "$APP_NAME" in
  MauiApp)  PROJECT=Contoso.Greeter.MauiApp; BUNDLE_ID=dev.bindery.samples.greeter.maui ;;
  Consumer) PROJECT=../PackageConsumer/Contoso.Greeter.Consumer; BUNDLE_ID=dev.bindery.samples.greeter.consumer ;;
  *)        PROJECT=Contoso.Greeter.App; BUNDLE_ID=dev.bindery.samples.greeter ;;
esac
# The iOS workload needs Xcode 27.2: the selected one (xcode-select) unless DEVELOPER_DIR says otherwise.
case "$(xcodebuild -version 2>/dev/null | head -1)" in
  "Xcode 27.2"*) ;;
  *) echo "run-sim.sh: Xcode 27.2 is required; select it or export DEVELOPER_DIR" >&2; exit 2 ;;
esac

[ "$APP_NAME" = Consumer ] || dotnet build ../../src/Bindery.Engine -c "$CONFIG" -nologo -v q
dotnet build "$PROJECT" -c "$CONFIG" -f net11.0-ios -r iossimulator-arm64 -nologo -v q "$@"
APP=$(ls -d "$PROJECT"/bin/"$CONFIG"/net11.0-ios/iossimulator-arm64/*.app | head -1)
# BINDERY_SIM_UDID picks a simulator; otherwise the newest single-display iPhone ("iPhone Duo" has two
# displays and, on iOS 27.2, stops forwarding the app's stdout after a pending "Open in…" alert).
DEV=${BINDERY_SIM_UDID:-$(xcrun simctl list devices available -j | python3 -c '
import json,sys
d=json.load(sys.stdin)["devices"]
print(next(x["udid"] for k,v in sorted(d.items(), reverse=True) if "iOS" in k for x in v if x["name"].startswith("iPhone") and "Duo" not in x["name"]))')}
xcrun simctl boot "$DEV" 2>/dev/null || true
xcrun simctl bootstatus "$DEV" -b >/dev/null
# All three samples register the greeter:// scheme and iOS delivers it to any one of them: remove the
# other two, or the system-url test may launch another sample instead of this one.
for other in dev.bindery.samples.greeter dev.bindery.samples.greeter.maui dev.bindery.samples.greeter.consumer; do
  [ "$other" = "$BUNDLE_ID" ] || xcrun simctl uninstall "$DEV" "$other" 2>/dev/null || true
done
xcrun simctl install "$DEV" "$APP"

LOG=$(mktemp)
xcrun simctl launch --console-pty --terminate-running-process "$DEV" "$BUNDLE_ID" --exit >"$LOG" 2>&1 || true
grep -E 'BINDERY_TEST|Unhandled|Exception' "$LOG" || cat "$LOG"
grep -q 'BINDERY_TEST RESULT: PASS' "$LOG"
