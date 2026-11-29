"""Signed content selection; no cloud calls or executable paths from the browser."""
import hashlib
import json
from pathlib import Path
import re
from release_store import ReleaseStore
from update_signature import verify

MAX_SELECTION = 244 * 1024


def content_message(platform, track, sequence, digest):
    if platform not in ('windows', 'macos') or track not in ('nordschleife', 'silverstone', 'le-mans', 'spa-francorchamps', 'goodwood'):
        raise ValueError('Invalid content target.')
    if type(sequence) is not int or not 0 < sequence <= 9007199254740991 or not re.fullmatch('[a-f0-9]{64}', digest):
        raise ValueError('Invalid content sequence or digest.')
    return f'Drive424Content/v1\n{platform}\n{track}\n{sequence}\n{digest}\n'.encode('ascii')


class ContentSelection:
    def __init__(self, root, platform, key):
        self.root = Path(root)
        self.path = self.root / 'selected-content.json'
        self.platform = platform
        self.key = key
        self.current = {}

    def validate(self, manifests):
        if not self.key or not isinstance(manifests, list) or not 1 <= len(manifests) <= 5:
            raise ValueError('Signed content selection is unavailable.')
        stores = {}; selected = {}
        for signed in manifests:
            if (not isinstance(signed, dict) or set(signed) != {'schemaVersion', 'sequence', 'manifest', 'signature'}
                    or signed['schemaVersion'] != 1 or not isinstance(signed['manifest'], str)
                    or len(signed['manifest'].encode()) > 48 * 1024):
                raise ValueError('Invalid signed manifest.')
            config = json.loads(signed['manifest']); track = config.get('track')
            if config.get('platform') != self.platform or track in stores:
                raise ValueError('Invalid content target.')
            digest = hashlib.sha256(signed['manifest'].encode()).hexdigest()
            payload = content_message(self.platform, track, signed['sequence'], digest)
            verify(self.key, payload, signed['signature'])
            previous = self.current.get(track)
            if previous and (signed['sequence'] < previous['sequence'] or
                    signed['sequence'] == previous['sequence'] and signed['manifest'] != previous['manifest']):
                raise ValueError('Older content cannot replace this selection.')
            if config.get('schemaVersion') != 2 or config.get('bucket') != 'perrinn-d5fc1.appspot.com':
                raise ValueError('Unsupported content manifest.')
            target = 'StandaloneWindows64' if self.platform == 'windows' else 'StandaloneOSX'
            if config.get('prefix') != f"drive-424/releases/{track}/{config.get('id')}/{target}":
                raise ValueError('Invalid manifest prefix.')
            store = ReleaseStore(config, self.root)
            if 'v1/catalog.json' not in config['files']:raise ValueError('Missing circuit catalog.')
            stores[track] = store; selected[track] = signed
        if any(track not in selected for track in self.current if track != "goodwood"):raise ValueError('An established circuit cannot be removed from the selection.')
        if 'nordschleife' not in stores:raise ValueError('Missing primary circuit.')
        return stores, selected

    def restore(self):
        if not self.path.exists():return None
        if self.path.stat().st_size > MAX_SELECTION:raise ValueError('Oversized saved content selection.')
        stores, selected = self.validate(json.loads(self.path.read_text()))
        self.current = selected
        return stores

    def save(self, selected):
        data = json.dumps([manifest for track, manifest in selected.items() if track != 'goodwood'], separators=(',', ':')).encode()
        if len(data) > MAX_SELECTION:raise ValueError('Oversized content selection.')
        temporary = self.path.with_suffix('.tmp')
        temporary.write_bytes(data); temporary.replace(self.path)
        self.current = selected
