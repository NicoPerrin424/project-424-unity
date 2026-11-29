"""Pinned circuit/settings data with bounded migration and shared immutable object reuse."""
import hashlib
from datetime import datetime
import json
import math
import os
from pathlib import Path
import re
import shutil
from lap_store import competition_definition

CHUNK = 1024 * 1024
LIMIT = 2 * 1024**3
CONTENT_OWNERS = frozenset(('nordschleife', 'car-424-geometry', 'car-424-textures',
    'nordschleife-geometry', 'nordschleife-textures', 'session-424-nordschleife'))


def valid_cloud_object(path, name, platform="macos", track="nordschleife"):
    if track not in ('nordschleife', 'silverstone', 'le-mans', 'spa-francorchamps', 'goodwood'):return False
    owners = ('car-424-geometry', 'car-424-textures', track, track+'-geometry', track+'-textures', 'session-424-'+track)
    if path == 'car/car-settings.json':
        return bool(re.fullmatch(r'drive-424/releases/car-424-settings/[a-f0-9]{20,64}/data/car-settings\.json', name))
    match = re.fullmatch(r'drive-424/releases/([a-z0-9-]+)/[a-f0-9]{20,64}/(StandaloneOSX|StandaloneWindows64)/(v1/[^/]+)', name)
    return bool(match and match[1] in owners and match[2] == ('StandaloneWindows64' if platform == 'windows' else 'StandaloneOSX') and match[3] == path
        and (path != 'v1/catalog.json' or match[1] in (track, 'session-424-'+track)))


class ReleaseStore:
    def __init__(self, config, root):
        self.config = config if isinstance(config, dict) else json.loads(Path(config).read_text())
        item = self.config
        self.schema = item.get('schemaVersion', 1)
        if self.schema not in (1, 2) or item['track'] not in ('nordschleife', 'silverstone', 'le-mans', 'spa-francorchamps', 'goodwood') or item['platform'] not in ('macos','windows') or not re.fullmatch('[a-f0-9]{20}', item['id']):
            raise ValueError('Unsupported circuit release.')
        if type(item['version']) is not int or not 1 <= item['version'] <= 1000000:
            raise ValueError('Invalid release version.')
        if self.schema == 2 and (item.get('contentApi') != 2 or item.get('settingsFile') != 'car/car-settings.json'):
            raise ValueError('Unsupported content API or settings contract.')
        if item['track']!='nordschleife' and self.schema!=2:raise ValueError('Additional circuits require the settings content API.')
        if item['track'] == 'goodwood':
            if item.get('previewAdmin') is not True:
                raise ValueError('Goodwood requires a private admin preview.')
        elif 'previewAdmin' in item:
            raise ValueError('Unexpected preview audience.')
        if 'competition' in item:competition_definition(item['competition'],item['track'])
        self.files = list(item['files'].items())
        if not 1 <= len(self.files) <= 64 or any(type(file['size']) is not int for _, file in self.files) or sum(file['size'] for _, file in self.files) > LIMIT:
            raise ValueError('Circuit exceeds its agreed file/byte budget.')
        for path, file in self.files:
            allowed = bool(re.fullmatch(r'v1/(?:catalog\.json|[a-zA-Z0-9_-]+\.bundle)', path)) or (self.schema == 2 and path == 'car/car-settings.json')
            if not allowed or not re.fullmatch('[a-f0-9]{64}', file['sha256']) or not 0 < file['size'] <= LIMIT:
                raise ValueError('Invalid circuit file.')
            if self.schema == 2 and not valid_cloud_object(path, file.get('object', ''), item['platform'], item['track']):
                raise ValueError('Unexpected cloud object.')
        if self.schema == 2 and ('car/car-settings.json' not in item['files'] or item['files']['car/car-settings.json']['size'] > 16384):
            raise ValueError('Missing or oversized car settings.')
        self.root = Path(root)
        self.content = self.root/'Content'/item['id']
        self.content.mkdir(parents=True, exist_ok=True)
        self.objects = self.root/'Objects'
        if self.schema == 2:self.objects.mkdir(exist_ok=True)
        self.receipt = self.root/('installed.json' if item['track'] == 'nordschleife' else 'installed-'+item['track']+'.json')
        self.verified = {}
        self.adoption_attempted = set()
        previous = self.read_receipt()
        self.legacy_id = previous['id'] if previous and previous.get('schemaVersion', 1) == 1 else None

    def read_receipt(self):
        try:
            if self.receipt.stat().st_size > 16384:return {}
            item = json.loads(self.receipt.read_text())
            if not isinstance(item, dict) or not re.fullmatch('[a-f0-9]{20}', item.get('id', '')) or type(item.get('version')) is not int or not 1 <= item['version'] <= 1000000:return {}
            if item.get('schemaVersion', 1) not in (1, 2):return {}
            return item
        except (OSError, ValueError, TypeError):return {}

    def path(self, index):
        return self.objects/self.files[index][1]['sha256'] if self.schema == 2 else self.content/self.files[index][0]

    @staticmethod
    def hash(source):
        digest = hashlib.sha256()
        while data := source.read(CHUNK):digest.update(data)
        return digest.hexdigest()

    def adopt_legacy(self, index):
        if self.schema != 2 or not self.legacy_id or index in self.adoption_attempted:return
        self.adoption_attempted.add(index)
        path, expected = self.files[index]
        source = self.root/'Content'/self.legacy_id/path
        try:
            if source.stat().st_size != expected['size']:return
            with source.open('rb') as content:
                if self.hash(content) != expected['sha256']:return
            os.link(source, self.path(index))
            stat = self.path(index).stat()
            self.verified[index] = (stat.st_size, stat.st_mtime_ns, stat.st_ctime_ns)
        except OSError:return

    def valid(self, index):
        path = self.path(index)
        if not path.exists():self.adopt_legacy(index)
        try:
            stat = path.stat()
            expected = self.files[index][1]
            if stat.st_size != expected['size']:return False
            stamp = (stat.st_size, stat.st_mtime_ns, stat.st_ctime_ns)
            if self.verified.get(index) == stamp:return True
            with path.open('rb') as source:
                if self.hash(source) != expected['sha256']:return False
            self.verified[index] = stamp
            return True
        except OSError:return False

    @staticmethod
    def content_versions(value):
        result = {}
        if not isinstance(value, dict):return result
        for key in ('circuit', 'carModel', 'carSettings'):
            entry = value.get(key)
            if not isinstance(entry, dict) or not isinstance(entry.get('id'), str) or not re.fullmatch('[a-f0-9]{64}', entry['id']):continue
            result[key] = {'id': entry['id']}
            date = entry.get('publishedAt')
            if isinstance(date, str) and re.fullmatch(r'\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,9})?Z', date):
                try:
                    if datetime.fromisoformat(date.replace('Z', '+00:00')).year >= 2020:result[key]['publishedAt'] = date
                except ValueError:pass
        return result

    def status(self):
        missing = [index for index in range(len(self.files)) if not self.valid(index)]
        installed = self.read_receipt()
        ready = not missing and installed.get('id') == self.config['id']
        if self.schema == 2:
            ready = ready and installed.get('schemaVersion') == 2 and installed.get('contentApi') == 2 and installed.get('files') == self.file_hashes()
        return {'track': self.config['track'], 'platform': self.config['platform'], 'state': 'ready' if ready else 'update-required' if installed else 'not-installed',
            'installedVersion': installed.get('version', 0), 'latestVersion': self.config['version'], 'releaseId': self.config['id'],
            'installedContentVersions': self.content_versions(installed.get('contentVersions')),
            'remainingBytes': sum(self.files[index][1]['size'] for index in missing), 'missingFiles': missing}

    def receive(self, index, offset, data):
        if not 0 <= index < len(self.files) or not 0 < len(data) <= CHUNK:raise ValueError('Invalid circuit chunk.')
        path = self.path(index)
        file = self.files[index][1]
        if offset < 0 or offset + len(data) > file['size']:raise ValueError('Invalid circuit offset.')
        if self.schema == 2 and self.valid(index):return {'receivedBytes': file['size']}
        partial = path.with_suffix(path.suffix+'.part')
        path.parent.mkdir(parents=True, exist_ok=True)
        if offset == 0:
            if shutil.disk_usage(self.root).free < file['size'] + 128*1024**2:raise OSError('Not enough free disk space for this circuit.')
            partial.write_bytes(b'')
        if not partial.is_file() or partial.stat().st_size != offset:raise ValueError('Circuit transfer offset mismatch.')
        with partial.open('ab') as output:output.write(data)
        if partial.stat().st_size == file['size']:
            with partial.open('rb') as source:
                if self.hash(source) != file['sha256']:
                    partial.unlink();raise ValueError('Circuit content verification failed.')
            partial.replace(path)
            stat = path.stat()
            self.verified[index] = (stat.st_size, stat.st_mtime_ns, stat.st_ctime_ns)
        return {'receivedBytes': offset+len(data)}

    @staticmethod
    def parse_settings(raw):
        def unique(pairs):
            result = {}
            for key, value in pairs:
                if key in result:raise ValueError('Duplicate settings field.')
                result[key] = value
            return result
        if len(raw) > 16384:raise ValueError('Oversized settings.')
        item = json.loads(raw, object_pairs_hook=unique)
        if not isinstance(item, dict) or set(item) != {'schemaVersion', 'carId', 'settingsVersion', 'reverseGearLimiter'}:
            raise ValueError('Unsupported settings fields.')
        if type(item['schemaVersion']) is not int or item['schemaVersion'] != 1 or item['carId'] != '424' or type(item['settingsVersion']) is not int or not 1 <= item['settingsVersion'] <= 1000000:
            raise ValueError('Incompatible car settings.')
        value = item['reverseGearLimiter']
        if type(value) not in (int, float) or not math.isfinite(value) or not 0 <= value <= 1:raise ValueError('Car setting outside its supported range.')
        return item

    def settings(self):
        if self.schema != 2:return None
        index = next(index for index, (path, _) in enumerate(self.files) if path == self.config['settingsFile'])
        if not self.valid(index):raise ValueError('Verified settings are required.')
        return self.parse_settings(self.path(index).read_bytes())

    def file_hashes(self):return [file['sha256'] for _, file in self.files]

    def install(self):
        if self.status()['missingFiles']:raise ValueError('Download the complete release before installing.')
        receipt = {'id': self.config['id'], 'version': self.config['version']}
        if self.schema == 2:
            self.settings()
            for index, (path, _) in enumerate(self.files):
                view = self.content/path
                view.parent.mkdir(parents=True, exist_ok=True)
                temporary = view.with_suffix(view.suffix+'.linktmp')
                temporary.unlink(missing_ok=True)
                os.link(self.path(index), temporary)
                temporary.replace(view)
                stat = self.path(index).stat()
                self.verified[index] = (stat.st_size, stat.st_mtime_ns, stat.st_ctime_ns)
            receipt.update(schemaVersion=2, contentApi=2, files=self.file_hashes())
            previous = self.read_receipt()
            if previous and previous.get('schemaVersion', 1) == 1:
                backup = self.root/('installed-v1.backup.json' if self.config['track'] == 'nordschleife' else 'installed-'+self.config['track']+'-v1.backup.json')
                if not backup.exists():
                    with backup.open('xb') as output:output.write(self.receipt.read_bytes())
        versions = self.content_versions(self.config.get('contentVersions'))
        if versions:receipt['contentVersions'] = versions
        temporary = self.receipt.with_suffix('.tmp')
        temporary.write_text(json.dumps(receipt))
        temporary.replace(self.receipt)
        return self.status()
