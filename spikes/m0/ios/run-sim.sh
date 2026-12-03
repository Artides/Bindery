#!/bin/bash
# M0 spike: install and launch SpikeApp on a booted iOS simulator, streaming stdout.
# Usage: run-sim.sh <path to .app>
set -euo pipefail
APP="$1"
DEV=$(xcrun simctl list devices available -j | python3 -c '
import json,sys
d=json.load(sys.stdin)["devices"]
ids=[x["udid"] for k,v in d.items() if "iOS-27" in k for x in v if x["name"].startswith("iPhone")]
print(ids[0])')
xcrun simctl boot "$DEV" 2>/dev/null || true
xcrun simctl bootstatus "$DEV" -b >/dev/null
xcrun simctl install "$DEV" "$APP"
xcrun simctl launch --console-pty --terminate-running-process "$DEV" dev.bindery.spike.app 2>&1 | grep --line-buffered -E 'BINDERY_M0|Exception|error' || true
