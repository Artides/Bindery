#!/bin/bash
# Build the packages used by the samples. The default feed is configured in samples/nuget.config.
set -euo pipefail
cd "$(dirname "$0")/../.."
FEED="$PWD/artifacts/packages"
dotnet pack src/Bindery/Bindery.csproj -c Release -o "$FEED" -nologo
dotnet pack samples/Greeter/Contoso.Greeter -c Release -o "$FEED" -nologo
if [[ $# -ne 0 ]]; then
  mkdir -p "$1"
  cp "$FEED"/{Bindery.Native,Contoso.Greeter}.*.nupkg "$1/"
fi
ls "$FEED"
