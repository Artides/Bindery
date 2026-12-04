#!/bin/bash
# Runs the Kotlin codec tests on the JVM against the Engine's golden models (tests/Bindery.Engine.Tests/Golden/kotlin).
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
if [ -z "${ANDROID_HOME:-}" ]; then
  for d in "$HOME/Library/Android/sdk" "$HOME/Android/Sdk"; do [ -d "$d" ] && export ANDROID_HOME="$d" && break; done
fi
cd "$HERE"
./gradlew -q --console=plain :bindery-core:testDebugUnitTest --rerun-tasks
n=$(grep -ho 'tests="[0-9]*"' bindery-core/build/test-results/testDebugUnitTest/*.xml | grep -o '[0-9]*' | paste -sd+ - | bc)
echo "$n kotlin codec tests passed"
