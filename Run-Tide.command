#!/bin/bash
set -eu
cd "$(dirname "$0")"
if [ -x ../.dotnet/dotnet ]; then
    export DOTNET_ROOT="$(cd ../.dotnet && pwd)"
    export PATH="$DOTNET_ROOT:$PATH"
fi
dotnet build backend/Tide.csproj
exec dotnet backend/bin/Debug/net10.0/Tide.dll desktop
