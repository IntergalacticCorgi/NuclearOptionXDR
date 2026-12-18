import re, sys
from pathlib import Path
s=Path(sys.argv[1]).read_text(errors='replace')
for name in ('Hidden/XDR/DirectLut',):
    blocks=re.findall(r'Serialized binary data for shader '+re.escape(name)+r' in [^\n]*\n([^\n]*(?:\n[ \t]+[^\n]*)*)',s)
    counts=[int(n.replace('.','').replace(',','')) for b in blocks for n in re.findall(r'd3d11 \(total internal programs: ([\d.,]+)',b)]
    if not counts or counts[-1]==0: sys.exit('XDR validation failed: '+name+' has no verified D3D11 programs')
    print(name, 'D3D11 programs:',counts[-1])
