import hashlib, pathlib, sys, os, tempfile, shutil
from pathlib import Path
OFFSETS = (0x848, 0x84c)
KNOWN = {'73e0bc8585d4f91bedea8ff98123e623f22fadc665d3484c99f1bdb82967164b': '5b2a327a03d4c12788e13a1ab8b8bc8a033eaf023e6da77cc32c3ec4c6455f23', '885fe930e175c2d7f8db4d2398b3875dfb8c0d96dd0f24b794ce92a8224861d4': '16d9f71f2c320df803caee651a1c162149573b3e3befde268047cca31efbb79e'}
LEGACY = {'f744fb7857b4da6d0fbabd757d7e35c0471735abeea9cb3acd9858f37490a7c6': '73e0bc8585d4f91bedea8ff98123e623f22fadc665d3484c99f1bdb82967164b', '90f80e1adc98e239d35a2e3ec914b5a42076033cb515f06385c849d241f1bb1b': '885fe930e175c2d7f8db4d2398b3875dfb8c0d96dd0f24b794ce92a8224861d4'}

FP16 = {'5b2a327a03d4c12788e13a1ab8b8bc8a033eaf023e6da77cc32c3ec4c6455f23': '022cb2a4f260fa7a104fd7fc21d2b93e57a366ef3df833bf9802299d139932e3', '16d9f71f2c320df803caee651a1c162149573b3e3befde268047cca31efbb79e': 'bb2111886782bf2ea8bb3d31ea34cf9cc651ba6905b397a06c1d3b2bf66c0d29'}

def digest(b): return hashlib.sha256(b).hexdigest()
def main():
    if len(sys.argv)!=3 or sys.argv[1] not in ('patch','restore','check','fp16','hdr10'):
        raise SystemExit('Usage: python3 hdr_patch.py patch|restore|check|fp16|hdr10 GAME_DIR')
    mode=sys.argv[1]; p=Path(sys.argv[2])/'NuclearOption_Data/globalgamemanagers'
    b=p.read_bytes(); h=digest(b); backup=p.with_name(p.name+'.xdr-original')
    if h in FP16.values():
        base = next(k for k,v in FP16.items() if v==h)
    else: base=h
    if h in LEGACY: raise SystemExit("Restore alpha.5 with its original patcher first.")
    if base not in KNOWN and base not in KNOWN.values(): raise SystemExit('Unknown asset hash; refusing to modify. Game update or different build.')
    ORIGINAL, PATCHED = next((a,c) for a,c in KNOWN.items() if base in (a,c))
    print('HDR permission candidate:', [b[i] for i in OFFSETS], 'SHA256:',h)
    if mode=='check': return
    if mode in ('fp16','hdr10'):
        if base != PATCHED: raise SystemExit('Apply patch first')
        if not backup.exists() or digest(backup.read_bytes())!=ORIGINAL: raise SystemExit('Backup mismatch')
        out=bytearray(b); out[0x850]=int(mode=='fp16')
        expected=FP16[PATCHED] if mode=='fp16' else PATCHED
    elif mode=='patch':
        if base==PATCHED: print('Already patched'); return
        if backup.exists():
            if digest(backup.read_bytes())!=ORIGINAL: raise SystemExit('Backup mismatch')
        else:
            with backup.open('xb') as f: f.write(b)
        out=bytearray(b); 
        for i in OFFSETS: out[i]=1
        expected=PATCHED
    else:
        if h==ORIGINAL: print('Already original'); return
        out=backup.read_bytes(); expected=ORIGINAL
    if digest(out)!=expected: raise SystemExit('Output verification failed')
    fd,tmp=tempfile.mkstemp(dir=p.parent,prefix='.xdr-')
    try:
        with os.fdopen(fd,'wb') as f: f.write(out); f.flush(); os.fsync(f.fileno())
        shutil.copymode(p,tmp); os.replace(tmp,p)
    finally:
        if os.path.exists(tmp): os.unlink(tmp)
    if digest(p.read_bytes())!=expected: raise SystemExit('Final verification failed')
    print(mode,'verified; only candidate bytes differ from original')
if __name__=='__main__': main()
