import copy
import hashlib
import json
from pathlib import Path
import tempfile
import unittest
from release_store import ReleaseStore


class VersionDatesTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix='drive424-version-dates-')
        self.root = Path(self.temp.name)
        self.path = self.root / 'release.json'
        settings = json.dumps({'schemaVersion': 1, 'carId': '424', 'settingsVersion': 1, 'reverseGearLimiter': 0.06}).encode()
        self.payloads = [('v1/catalog.json', b'{}', 'session-424-nordschleife'),
                         ('v1/circuit.bundle', b'circuit', 'nordschleife-geometry'),
                         ('v1/car.bundle', b'car', 'car-424-geometry'),
                         ('car/car-settings.json', settings, 'car-424-settings')]
        files = {}
        for path, data, owner in self.payloads:
            sha = hashlib.sha256(data).hexdigest()
            target = 'data' if path.startswith('car/') else 'StandaloneOSX'
            files[path] = {'size': len(data), 'sha256': sha, 'object': f'drive-424/releases/{owner}/{sha}/{target}/{path.split("/")[-1] if target == "data" else path}'}
        self.versions = {key: {'id': digit * 64, 'publishedAt': '2026-11-05T23:30:00.000Z'}
                         for key, digit in [('circuit', '1'), ('carModel', '2'), ('carSettings', '3')]}
        self.config = {'schemaVersion': 2, 'contentApi': 2, 'settingsFile': 'car/car-settings.json',
                       'bucket': 'perrinn-d5fc1.appspot.com', 'prefix': 'drive-424/releases/nordschleife/' + 'a' * 20 + '/StandaloneOSX',
                       'id': 'a' * 20, 'version': 1, 'track': 'nordschleife', 'platform': 'macos',
                       'files': files, 'contentVersions': self.versions}
        self.store = self.open(self.config)

    def tearDown(self):
        self.temp.cleanup()

    def open(self, config):
        self.path.write_text(json.dumps(config))
        return ReleaseStore(self.path, self.root / 'Data')

    def install(self):
        for index, (_, data, _) in enumerate(self.payloads):
            self.store.receive(index, 0, data)
        self.store.install()

    def test_atomic_receipt_and_status_retain_each_part_publication(self):
        self.assertEqual(self.store.status()['installedContentVersions'], {})
        self.install()
        receipt = self.store.read_receipt()
        self.assertEqual(receipt['contentVersions'], self.versions)
        self.assertEqual(self.store.status()['installedContentVersions'], self.versions)
        self.assertEqual(self.store.status()['state'], 'ready')
        self.assertEqual(self.open(self.config).status()['installedContentVersions'], self.versions)

    def test_failed_update_preserves_old_dates_then_settings_only_update_retains_unchanged_parts(self):
        self.install()
        receipt = self.store.receipt.read_bytes()
        update = copy.deepcopy(self.config)
        update['id'] = 'b' * 20
        update['version'] = 2
        data = json.dumps({'schemaVersion': 1, 'carId': '424', 'settingsVersion': 2, 'reverseGearLimiter': 0.07}).encode()
        sha = hashlib.sha256(data).hexdigest()
        update['files']['car/car-settings.json'] = {'size': len(data), 'sha256': sha,
            'object': f'drive-424/releases/car-424-settings/{sha}/data/car-settings.json'}
        update['contentVersions']['carSettings'] = {'id': '4' * 64, 'publishedAt': '2026-11-07T01:00:00.000Z'}
        current = self.open(update)
        current.receive(3, 0, data[:10])
        with self.assertRaises(ValueError):current.install()
        self.assertEqual(current.receipt.read_bytes(), receipt)
        self.assertEqual(current.status()['installedContentVersions'], self.versions)
        current.receive(3, 0, data)
        current.install()
        self.assertEqual(current.status()['installedContentVersions'], update['contentVersions'])
        self.assertEqual(current.status()['installedContentVersions']['circuit'], self.versions['circuit'])
        self.assertEqual(current.status()['installedContentVersions']['carModel'], self.versions['carModel'])

    def test_old_receipts_and_configs_need_no_migration_or_download(self):
        del self.config['contentVersions']
        self.store = self.open(self.config)
        self.install()
        self.assertNotIn('contentVersions', self.store.read_receipt())
        self.assertEqual(self.store.status()['installedContentVersions'], {})
        self.config['contentVersions'] = self.versions
        current = self.open(self.config)
        self.assertEqual(current.status()['state'], 'ready')
        self.assertEqual(current.status()['missingFiles'], [])

    def test_invalid_metadata_is_optional_and_cannot_invalidate_an_installation(self):
        self.config['contentVersions'] = {'circuit': {'id': '1' * 64, 'publishedAt': '2026-02-31T00:00:00Z'},
            'carModel': {'id': '<script>'}, 'other': {'id': '2' * 64}}
        self.store = self.open(self.config)
        self.install()
        self.assertEqual(self.store.status()['state'], 'ready')
        self.assertEqual(self.store.status()['installedContentVersions'], {'circuit': {'id': '1' * 64}})
