"""Release-mode packaging guards and nested Mac signing; no Unity or cloud calls."""
import contextlib
import io
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch

import package_macos
import package_windows
from player_build import verify_release_player


class ReleasePlayerTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory(prefix='drive424-player-mode-')
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.config = self.root/'boot.config'

    def test_release_configuration_allows_normal_runtime_settings(self):
        for text in ('hdr-display-enabled=0\nxrsdk-pre-init-library=OculusXRPlugin\n',
                     'player-connection-mode=None\nplayer-connection-debug=0\nwait-for-native-debugger=0\n'):
            self.config.write_text(text, encoding='utf-8-sig')
            verify_release_player(self.root)
            self.assertEqual(self.config.read_text(encoding='utf-8-sig'), text)

    def test_development_connection_debugging_and_duplicate_overrides_are_rejected(self):
        for text in ('player-connection-mode=Listen', 'player-connection-mode=Connect',
                     'player-connection-mode=unknown', 'player-connection-debug=1',
                     'wait-for-native-debugger=1',
                     'player-connection-mode=Listen\nplayer-connection-mode=None'):
            with self.subTest(text=text):
                self.config.write_text(text)
                with self.assertRaisesRegex(ValueError, 'Rebuild the base'):
                    verify_release_player(self.root)
                self.assertEqual(self.config.read_text(), text)

    def test_missing_and_oversized_configuration_fail_closed(self):
        with self.assertRaisesRegex(ValueError, 'boot.config'):
            verify_release_player(self.root)
        self.config.write_text('x' * (64 * 1024 + 1))
        with self.assertRaisesRegex(ValueError, '64 KiB'):
            verify_release_player(self.root)

    def test_both_packagers_reject_development_bases_before_creating_output_or_running_tools(self):
        for platform, module, data in (
                ('macos', package_macos, 'Player/Drive424.app/Contents/Resources/Data'),
                ('windows', package_windows, 'Player/Drive424_Data')):
            root = self.root/platform
            config = root/data/'boot.config'
            config.parent.mkdir(parents=True)
            config.write_text('player-connection-mode=Listen\n')
            output = root/'candidate'
            args = ['package', '--build-root', str(root), '--output', str(output)]
            if platform == 'windows':
                args += ['--python-zip', 'unused.zip', '--makensis', 'unused']
            with self.subTest(platform=platform), patch('sys.argv', args), \
                    patch('sys.platform', 'darwin'), patch.object(module.subprocess, 'run') as run, \
                    contextlib.redirect_stdout(io.StringIO()):
                with self.assertRaisesRegex(ValueError, 'Development player'):
                    module.main()
                run.assert_not_called()
                self.assertFalse(output.exists())


class MacSigningTests(unittest.TestCase):
    def test_player_is_signed_and_verified_before_launcher_using_the_same_identity(self):
        app = Path('/candidate/Drive 424.app')
        player = app/'Contents/Resources/Base/Drive424.app'
        for identity in (None, 'Developer ID Application: Example (ABCDEFGHIJ)'):
            with self.subTest(identity=identity), patch('package_macos.subprocess.run') as run:
                package_macos.sign_payload(app, identity)
                calls = [call.args[0] for call in run.call_args_list]
                self.assertEqual([command[-1] for command in calls],
                                 [str(player), str(player), str(app), str(app)])
                for command in calls[::2]:
                    self.assertEqual(command[command.index('--sign')+1], identity or '-')
                    self.assertEqual('--timestamp' in command, bool(identity))
                self.assertTrue(all('--verify' in command and '--strict' in command
                                    for command in calls[1::2]))
                self.assertTrue(all(call.kwargs['check'] for call in run.call_args_list))

    def test_invalid_nested_player_stops_before_launcher_signing(self):
        app = Path('/candidate/Drive 424.app')
        with patch('package_macos.subprocess.run', side_effect=[None, subprocess.CalledProcessError(1, 'codesign')]) as run:
            with self.assertRaises(subprocess.CalledProcessError):
                package_macos.sign_payload(app)
            self.assertEqual(run.call_count, 2)
            self.assertTrue(all(call.args[0][-1].endswith('/Base/Drive424.app') for call in run.call_args_list))


if __name__ == '__main__':
    unittest.main()
