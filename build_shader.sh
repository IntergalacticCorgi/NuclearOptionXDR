#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
UNITY="${UNITY:-/Applications/Unity/Hub/Editor/6000.3.28f1/Unity.app/Contents/MacOS/Unity}"
[ -x "$UNITY" ]
rm -f BundleOutput/xdrrepair xdrrepair
"$UNITY" -batchmode -quit -projectPath "$PWD/ShaderProject" -buildTarget Win64 -executeMethod BuildRepair.Run -logFile "$PWD/shader-build.log" || { tail -n 80 shader-build.log; exit 1; }
[ -f BundleOutput/xdrrepair ]
if grep -Ei 'Shader error|error CS[0-9]' shader-build.log; then exit 1; fi
python3 validate_bundle.py shader-build.log
cp BundleOutput/xdrrepair xdrrepair
