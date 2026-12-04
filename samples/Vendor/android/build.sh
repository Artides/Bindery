#!/bin/bash
# Builds the stand-in Android vendor SDKs used by the Greeter sample:
#   ../out/android/contoso-analytics.aar   an AAR (manifest + classes)
#   ../out/android/contoso-crypto.jar      a plain JAR
# They are then imported with: bindery add android --aar <path> / --jar <path>
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
OUT="$HERE/../out/android"
cd "$HERE"
./gradlew -q --console=plain :analytics:assembleRelease :crypto:jar
mkdir -p "$OUT"
cp analytics/build/outputs/aar/analytics-release.aar "$OUT/contoso-analytics.aar"
cp crypto/build/libs/contoso-crypto.jar "$OUT/contoso-crypto.jar"
ls -l "$OUT"
