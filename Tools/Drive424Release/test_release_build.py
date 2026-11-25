import copy
import unittest
from types import SimpleNamespace
from release_build import build_number, release_fingerprint


class ReleaseBuildTests(unittest.TestCase):
    def setUp(self):
        self.launcher = 'a' * 64
        self.configs = {track: {'platform': 'macos', 'track': track, 'id': 'b' * 20, 'version': 1,
                               'files': {'car/car-settings.json': {'size': 10, 'sha256': 'c' * 64, 'object': 'settings'},
                                         'v1/catalog.json': {'size': 20, 'sha256': 'd' * 64, 'object': track}}}
                        for track in ('nordschleife', 'silverstone', 'le-mans')}
        self.record = {'number': 42, 'launcherId': self.launcher,
                       'circuits': {track: release_fingerprint(config) for track, config in self.configs.items()}}
        for config in self.configs.values():
            config['build'] = copy.deepcopy(self.record)
        self.stores = {track: SimpleNamespace(config=config) for track, config in self.configs.items()}

    def test_every_regular_circuit_reports_the_same_offline_build(self):
        for track in self.stores:
            self.assertEqual(build_number(self.stores, self.launcher, track), 42)
        # The number is signed metadata, not part of the underlying content identity.
        self.assertEqual(release_fingerprint(self.configs['silverstone']), self.record['circuits']['silverstone'])

    def test_app_track_car_settings_or_partial_selection_cannot_claim_the_build(self):
        self.assertEqual(build_number(self.stores, 'e' * 64, 'nordschleife'), 0)
        for track in self.configs:
            for part in self.configs[track]['files']:
                with self.subTest(track=track, part=part):
                    old = self.configs[track]['files'][part]['sha256']
                    self.configs[track]['files'][part]['sha256'] = 'f' * 64
                    self.assertEqual(build_number(self.stores, self.launcher, 'nordschleife'), 0)
                    self.configs[track]['files'][part]['sha256'] = old
        partial = dict(self.stores); del partial['le-mans']
        self.assertEqual(build_number(partial, self.launcher, 'nordschleife'), 0)
        self.configs['silverstone']['build']['number'] = 43
        self.assertEqual(build_number(self.stores, self.launcher, 'nordschleife'), 0)

    def test_legacy_preview_and_invalid_numbers_remain_unknown(self):
        for value in (None, {}, {**self.record, 'number': True}, {**self.record, 'number': 0},
                      {**self.record, 'number': 1000000}, {**self.record, 'launcherId': None}):
            self.configs['nordschleife']['build'] = value
            self.assertEqual(build_number(self.stores, self.launcher, 'nordschleife'), 0)
        self.assertEqual(build_number(self.stores, self.launcher, 'goodwood'), 0)


if __name__ == '__main__':
    unittest.main()
