"""Enable HDR on supported game builds, retaining the original asset backup."""
import sys
import subprocess
from pathlib import Path

def main():
    if len(sys.argv) > 2:
        raise SystemExit('Usage: python setup_hdr.py [GAME_DIR]')
    game = Path(sys.argv[1]) if len(sys.argv) == 2 else Path.home() / 'Library/Application Support/CrossOver/Bottles/Steam/drive_c/Program Files (x86)/Steam/steamapps/common/Nuclear Option'
    for mode in ('patch', 'fp16'):
        subprocess.run([sys.executable, str(Path(__file__).with_name('hdr_patch.py')), mode, str(game)], check=True)
    print('FP16 HDR setup complete.')

if __name__ == '__main__':
    main()
