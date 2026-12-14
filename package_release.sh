#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
DLL=bin/Release/netstandard2.1/NuclearOptionXDR.dll
[ -s "$DLL" ] && [ -s xdrshader ] && [ "$(head -c 7 xdrshader)" = UnityFS ] || { echo 'Build plugin and shader first'; exit 1; }
mkdir -p dist
python3 - <<'PY'
import json, hashlib, zipfile
from pathlib import Path
m=json.loads(Path('nomnom-template.json').read_text()); a=m['artifacts'][0]; out=Path('dist')/a['fileName']
with zipfile.ZipFile(out,'w',zipfile.ZIP_DEFLATED) as z:
 for src in ['bin/Release/netstandard2.1/NuclearOptionXDR.dll','xdrshader','LICENSE','README.md']:
  z.write(src,Path(src).name)
a['hash']='sha256:'+hashlib.sha256(out.read_bytes()).hexdigest()
Path('dist/NuclearOptionXDR.json').write_text(json.dumps(m,indent=2)+'\n')
print(out, a['hash'])
PY
