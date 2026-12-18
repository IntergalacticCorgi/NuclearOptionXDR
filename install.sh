#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
GAME="$(cd "${1:-$HOME/Library/Application Support/CrossOver/Bottles/Steam/drive_c/Program Files (x86)/Steam/steamapps/common/Nuclear Option}" && pwd)"
MANAGED="$GAME/NuclearOption_Data/Managed"
DEST="$GAME/BepInEx/plugins/NuclearOptionXDR"
[ -f "$MANAGED/UnityEngine.CoreModule.dll" ] && [ -f "$GAME/BepInEx/core/BepInEx.dll" ]

[ -s xdrrepair ] || [ -s "$DEST/xdrrepair" ] || { echo "No existing shader bundle; run bash build_shader.sh first"; exit 1; }
rm -rf bin obj
dotnet build XDR.csproj -c Release "-p:GameDir=$GAME" "-p:ManagedDir=$MANAGED"
DLL=bin/Release/netstandard2.1/NuclearOptionXDR.dll
[ -s "$DLL" ]
python3 - "$DLL" <<'PYVERIFY'
import sys
from pathlib import Path
data = Path(sys.argv[1]).read_bytes()
marker = b"1.1.0"
if marker not in data and marker.decode().encode("utf-16le") not in data:
    sys.exit("Expected v1.1.0 version marker missing from compiled DLL")
PYVERIFY
mkdir -p "$DEST"
find "$GAME/BepInEx/plugins" -type f -iname "*xdr*.dll" ! -path "$DEST/NuclearOptionXDR.dll" -print | while IFS= read -r duplicate; do echo "WARNING: possible duplicate XDR plugin: $duplicate"; done
if [ -f "$DEST/NuclearOptionXDR.dll" ]; then cp -p "$DEST/NuclearOptionXDR.dll" "$DEST/NuclearOptionXDR.dll.backup-$(date +%Y%m%d-%H%M%S)"; fi
cp "$DLL" "$DEST/"
if [ -f xdrrepair ]; then cp xdrrepair "$DEST/"; fi
cmp "$DLL" "$DEST/NuclearOptionXDR.dll"
if [ -f xdrrepair ]; then cmp xdrrepair "$DEST/xdrrepair"; fi
shasum -a 256 "$DEST/NuclearOptionXDR.dll" "$DEST/xdrrepair"
echo 'Installed v1.1.0 (expected BepInEx version 1.1.0); asset patch unchanged.'  
