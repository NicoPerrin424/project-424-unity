#!/usr/bin/env python3
"""Pack the two original Spa FBX files into lossless chunks below GitHub's file limit."""
import gzip
import hashlib
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
CHUNK = 64 * 1024 * 1024

def pack():
    files = []
    for name in ('Spa_Graphics.fbx', 'Spa_Physics.fbx'):
        source = ROOT / 'Assets/Locations/Spa/Geometry' / name
        if not 0 < source.stat().st_size <= 1024**3:
            raise ValueError('Unexpected model size: ' + name)
        archives = []
        digest = hashlib.sha256()
        with source.open('rb') as stream:
            for index in range(16):
                data = stream.read(CHUNK)
                if not data:
                    break
                digest.update(data)
                archive = f'{name}.part{index + 1:02}.gz'
                with (Path(__file__).parent / archive).open('wb') as output:
                    with gzip.GzipFile(filename='', fileobj=output, mode='wb', compresslevel=6, mtime=0) as compressed:
                        compressed.write(data)
                archives.append(archive)
            if stream.read(1):
                raise ValueError('Model exceeds the chunk ceiling')
        files.append({'path': source.relative_to(ROOT).as_posix(), 'archives': archives,
                      'size': source.stat().st_size, 'sha256': digest.hexdigest(),
                      'metadata': source.with_suffix('.fbx.meta').read_text()})
    manifest = {'sourceUrl': 'https://drive.google.com/file/d/1Asork_4i1lSpWwkMvMZHIg-ZvzqJw058/view',
                'sourceArchiveSha256': '2a47a880b2bffc5c2d848a653b4392b81dc07d54ab69cf6b40e3c899e592fe69',
                'files': files}
    (Path(__file__).parent / 'manifest.json').write_text(json.dumps(manifest, indent=2) + '\n')
    print('Packed', len(files), 'verified models into', sum(len(f['archives']) for f in files), 'archives.')

if __name__ == '__main__':
    pack()
