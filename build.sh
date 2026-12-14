#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
GAME="$(cd "${1:?Supply the Nuclear Option game directory}" && pwd)"
MANAGED="$(find "$GAME" -type f -name UnityEngine.CoreModule.dll -print -quit)"
[ -n "$MANAGED" ] || { echo 'Unity managed assembly not found'; exit 1; }
[ -f "$GAME/BepInEx/core/BepInEx.dll" ] || { echo 'Install BepInEx 5 Mono first'; exit 1; }
[ -f "$(dirname "$MANAGED")/UnityEngine.dll" ] || { echo "UnityEngine.dll missing from game Managed directory"; exit 1; }
[ -f "$GAME/BepInEx/core/0Harmony.dll" ] || { echo 'Harmony DLL missing'; exit 1; }
CFG="$GAME/BepInEx/config/local.nuclearoption.xdr.cfg"
if [ -f "$CFG" ]; then
    awk '/^\[Calibration\]/{n++} END{if(n>1) print "WARNING: duplicate Calibration sections; edit config before launching"}' "$CFG"
fi
rm -rf bin obj
dotnet build XDR.csproj -c Release "-p:GameDir=$GAME" "-p:ManagedDir=$(dirname "$MANAGED")"
mkdir -p "$GAME/BepInEx/plugins/NuclearOptionXDR"
cp bin/Release/netstandard2.1/NuclearOptionXDR.dll "$GAME/BepInEx/plugins/NuclearOptionXDR/"

if [ -f xdrshader ]; then cp xdrshader "$GAME/BepInEx/plugins/NuclearOptionXDR/"; fi
cmp bin/Release/netstandard2.1/NuclearOptionXDR.dll "$GAME/BepInEx/plugins/NuclearOptionXDR/NuclearOptionXDR.dll"
echo "Installed XDR 1.0.3 in $GAME/BepInEx/plugins/NuclearOptionXDR"
find "$GAME/BepInEx/plugins" -iname "*XDR*.dll"
