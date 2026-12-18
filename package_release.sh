#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")"
python3 - <<'PY'
import json, hashlib, zipfile
from pathlib import Path
m=json.loads(Path('nomnom-template.json').read_text()); a=m['artifacts'][0]
dll=Path('bin/Release/netstandard2.1/NuclearOptionXDR.dll'); bundle=Path('xdrrepair')
if not dll.is_file() or not bundle.is_file(): raise SystemExit('Build and install first')
if not dll.read_bytes().startswith(b'MZ') or not bundle.read_bytes().startswith(b'UnityFS'): raise SystemExit('Invalid build output')
if b'1.1.0' not in dll.read_bytes(): raise SystemExit('Version marker missing')
Path('dist').mkdir(exist_ok=True); out=Path('dist')/a['fileName']
with zipfile.ZipFile(out,'w',zipfile.ZIP_DEFLATED) as z:
    for src in [dll,bundle,*map(Path,['LICENSE','README.md','setup_hdr.py','setup_hdr.sh','hdr_patch.py','patch_hdr.sh'])]: z.write(src,src.name)
a['hash']='sha256:'+hashlib.sha256(out.read_bytes()).hexdigest()
Path('dist/NuclearOptionXDR.json').write_text(json.dumps(m,indent=2)+'\n')
print(out,a['hash'])
PY
