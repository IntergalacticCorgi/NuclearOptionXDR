#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
UNITY="${UNITY:-/Applications/Unity/Hub/Editor/2022.3.62f2/Unity.app/Contents/MacOS/Unity}"
[ -x "$UNITY" ] || { echo 'Unity missing'; exit 1; }
echo "Preparing Unity shader build (see shader-build.log for progress)"
rm -rf ShaderProject/Library BundleOutput
rm -f xdrshader
"$UNITY" -batchmode -quit -projectPath "$PWD/ShaderProject" -buildTarget Win64 -executeMethod BuildXDR.Run -logFile "$PWD/shader-build.log"
echo "Unity finished; validating shader bundle"
if grep -Ei 'module AssetBundle is disabled|Shader error|error CS[0-9]' shader-build.log; then echo 'Build rejected; see shader-build.log'; exit 1; fi
grep -q 'XDR BUILD VALIDATED' shader-build.log || { echo 'Editor validation failed; see shader-build.log'; exit 1; }
cp BundleOutput/xdrshader xdrshader
[ "$(head -c 7 xdrshader)" = UnityFS ] || { echo 'Invalid bundle header'; exit 1; }
bash build.sh "$@"
GAME="${1:?Supply the Nuclear Option game directory}"
cmp xdrshader "$GAME/BepInEx/plugins/NuclearOptionXDR/xdrshader"
shasum -a 256 xdrshader "$GAME/BepInEx/plugins/NuclearOptionXDR/xdrshader"
