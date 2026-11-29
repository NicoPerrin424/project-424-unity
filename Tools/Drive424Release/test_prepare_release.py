import hashlib
"""Local release selection and sequencing; no Unity, packaging or cloud access."""
import contextlib
import io
import json
import signal
import shutil
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch

import prepare_release
import build
from frozen_source import MANIFEST, freeze, read_manifest, verify_project_copy, verify_snapshot


class PreparationTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix='drive424-plan-', dir='/private/tmp')
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name).resolve()
        self.output = self.root.with_name(self.root.name + '-candidate')
        self.addCleanup(lambda: shutil.rmtree(self.output, ignore_errors=True))
        self.tool = Path(__file__).resolve().parent

    def test_prepared_workspace_removes_only_retired_feature_scripts(self):
        relative=Path('Assets/Features/Drive424 Content')
        source=self.root/'source';workspace=self.root/'workspace'
        origin=source/relative;target=workspace/relative
        origin.mkdir(parents=True);target.mkdir(parents=True)
        (origin/'Clone.cs').write_text('current model')
        (origin/'Clone.cs.meta').write_text('guid: retained')
        (target/'OldPid.cs').write_text('retired')
        (target/'OldPid.cs.meta').write_text('guid: retired')
        (target/'Clone.cs').write_text('old copy')
        (target/'Car.asset').write_text('preserved configuration')
        build.sync_drive424_scripts(source,workspace)
        self.assertFalse((target/'OldPid.cs').exists())
        self.assertFalse((target/'OldPid.cs.meta').exists())
        self.assertEqual((target/'Clone.cs').read_text(),'current model')
        self.assertEqual((target/'Clone.cs.meta').read_text(),'guid: retained')
        self.assertEqual((target/'Car.asset').read_text(),'preserved configuration')

    def args(self, path, *extra):
        return prepare_release.arguments(['--path', path, '--output', str(self.output), *extra])

    def test_player_audio_rejects_muted_disabled_or_unknown_settings_without_modifying_them(self):
        settings = self.root/'ProjectSettings/AudioManager.asset'
        settings.parent.mkdir()
        for volume, disabled in [('0', '0'), ('1', '1'), ('nan', '0'), ('invalid', '0'), ('-1', '0')]:
            text = f'AudioManager:\n  m_Volume: {volume}\n  m_DisableAudio: {disabled}\n'
            settings.write_text(text)
            with self.assertRaisesRegex(SystemExit, 'Refusing a silent release'):
                build.verify_release_audio(self.root)
            self.assertEqual(settings.read_text(), text)
        settings.write_text('AudioManager:\n')
        with self.assertRaises(SystemExit):
            build.verify_release_audio(self.root)
        for volume in ['1', '0.5']:
            settings.write_text(f'AudioManager:\n  m_Volume: {volume}\n  m_DisableAudio: 0\n')
            build.verify_release_audio(self.root)

    def test_full_builds_one_base_per_platform_and_keeps_each_circuit_output(self):
        steps = prepare_release.plan(self.args('full'), self.tool)
        self.assertEqual(len(steps), 8)
        for platform in prepare_release.PLATFORMS:
            selected = [step for step in steps if step['platform'] == platform]
            self.assertEqual([step['mode'] for step in selected], ['full', 'content', 'content', 'content'])
            self.assertEqual([step['track'] for step in selected], list(prepare_release.TRACKS))
            workspaces = {step['command'][step['command'].index('--workspace') + 1] for step in selected}
            self.assertEqual(workspaces, {str(self.output/'workspaces'/platform)})
        self.assertEqual(len({step['output'] for step in steps}), 8)
        for step in steps:
            command = step['command']
            self.assertEqual(command[2], str(self.output/'source/Tools/Drive424Release/build.py'))
            self.assertEqual(command[command.index('--source')+1], str(self.output/'source'))
            self.assertEqual(command[command.index('--snapshot-manifest')+1], str(self.output/'source'/MANIFEST))

    def test_selected_first_circuit_owns_shared_base(self):
        steps = prepare_release.plan(self.args('full', '--platforms', 'windows',
                                              '--tracks', 'le-mans', 'silverstone'), self.tool)
        self.assertEqual([(s['track'], s['mode']) for s in steps],
                         [('le-mans', 'full'), ('silverstone', 'content')])
        self.assertEqual(steps[0]['output'], str(self.output/'windows/le-mans'))

    def test_content_never_builds_a_player_and_settings_export_once_per_track(self):
        steps = prepare_release.plan(self.args('content'), self.tool)
        self.assertEqual(len(steps), 8)
        self.assertTrue(all('--content-only' in step['command'] for step in steps))
        steps = prepare_release.plan(self.args('settings'), self.tool)
        self.assertEqual(len(steps), 4)
        self.assertTrue(all('--settings-only' in step['command'] for step in steps))
        self.assertEqual({s['output'] for s in steps},
                         {str(self.output/'settings'/track) for track in prepare_release.TRACKS})

    def prepared(self, platform):
        workspace = self.root/platform
        (workspace/'Assets/AddressableAssetsData').mkdir(parents=True)
        shutil.copytree(self.tool/'Addressables', workspace/'Assets/AddressableAssetsData', dirs_exist_ok=True)
        (workspace/'ProjectSettings').mkdir()
        (workspace/'ProjectSettings/EditorBuildSettings.asset').write_text(
            'EditorBuildSettings:\n  m_configObjects:\n'
            '    com.unity.addressableassets: {fileID: 11400000, guid: '
            '39cb4b34e94614ac4a28d27fd6bf7005, type: 2}\n')
        (workspace/'.drive424-build-copy').write_text('owned-test-snapshot')
        return workspace

    def test_missing_or_mismatched_registration_fails_before_candidate_creation(self):
        workspace = self.prepared('macos')
        settings = workspace/'ProjectSettings/EditorBuildSettings.asset'
        original = settings.read_text()
        for text in ('EditorBuildSettings: {}\n', original.replace('39cb4b34', '00000000')):
            settings.write_text(text)
            with self.assertRaisesRegex(SystemExit, 'Addressables registration/settings'):
                self.args('base', '--platforms', 'macos', '--macos-workspace', str(workspace))
            self.assertEqual(settings.read_text(), text)
            self.assertFalse(self.output.exists())

    def test_direct_base_builder_rejects_unregistered_workspace_without_starting_unity(self):
        workspace = self.prepared('macos')
        (workspace/'ProjectSettings/EditorBuildSettings.asset').write_text('EditorBuildSettings: {}\n')
        with patch('sys.argv', ['build', '--base-only', '--workspace', str(workspace),
                                '--output', str(self.output)]), \
                patch('build.shutil.disk_usage') as disk, patch('build.subprocess.run') as run:
            disk.return_value.free = 4 * 1024**3
            with self.assertRaisesRegex(SystemExit, 'Addressables registration/settings'):
                build.main()
            run.assert_not_called()

    def test_invalid_runtime_data_fails_in_both_entry_points_before_copying_or_creating_output(self):
        workspace = self.prepared('macos')
        for case in ('missing-directory', 'missing-settings', 'missing-catalog',
                     'empty-settings', 'empty-catalog', 'oversized-settings', 'oversized-catalog',
                     'directory-as-catalog'):
            runtime = self.root/case
            if case != 'missing-directory':
                runtime.mkdir()
                for name in ('settings', 'catalog'):
                    path = runtime/(name+'.json')
                    if case == 'missing-'+name:
                        continue
                    if case == 'directory-as-'+name:
                        path.mkdir()
                    else:
                        path.write_text('' if case == 'empty-'+name else '{}')
                        if case == 'oversized-'+name:
                            with path.open('ab') as stream:
                                stream.truncate(1024 * 1024 + 1)
            for direct in (False, True):
                with self.subTest(case=case, direct=direct), patch('build.subprocess.run') as run:
                    with self.assertRaisesRegex(SystemExit, 'Runtime data requires'):
                        if direct:
                            with patch('sys.argv', ['build', '--base-only', '--workspace', str(workspace),
                                                    '--runtime-data', str(runtime), '--output', str(self.output)]):
                                build.main()
                        else:
                            self.args('base', '--platforms', 'macos', '--macos-workspace', str(workspace),
                                      '--macos-runtime-data', str(runtime))
                    run.assert_not_called()
                    self.assertFalse(self.output.exists())

    def test_valid_runtime_data_is_preserved_and_forwarded_to_the_builder(self):
        workspace = self.prepared('macos')
        runtime = self.root/'runtime';runtime.mkdir()
        settings = runtime/'settings.json';settings.write_text('{}')
        catalog = runtime/'catalog.json';catalog.write_bytes(b' ' * (1024 * 1024))
        build.verify_runtime_data(runtime)  # Presence/size only; Unity validates the contents.
        steps = prepare_release.plan(self.args('base', '--platforms', 'macos',
            '--macos-workspace', str(workspace), '--macos-runtime-data', str(runtime)), self.tool)
        command = steps[0]['command']
        self.assertEqual(command[command.index('--runtime-data')+1], str(runtime.resolve()))
        self.assertEqual(settings.read_text(), '{}')
        self.assertEqual(catalog.read_bytes(), b' ' * (1024 * 1024))
        self.assertFalse(self.output.exists())

    def test_prepared_settings_must_match_default_object(self):
        workspace = self.prepared('macos')
        default = workspace/'Assets/AddressableAssetsData/DefaultObject.asset'
        default.write_text(default.read_text().replace('65563c76', '00000000'))
        with self.assertRaisesRegex(SystemExit, 'Addressables registration/settings'):
            build.verify_prepared_addressables(workspace)

    def test_base_uses_prepared_workspaces_once_per_platform(self):
        mac = self.prepared('macos')
        windows = self.prepared('windows')
        steps = prepare_release.plan(self.args('base', '--macos-workspace', str(mac),
                                              '--windows-workspace', str(windows)), self.tool)
        self.assertEqual(len(steps), 2)
        self.assertTrue(all('--base-only' in s['command'] for s in steps))
        self.assertEqual([s['output'] for s in steps],
                         [str(self.output/platform/'base') for platform in prepare_release.PLATFORMS])

    def test_invalid_inputs_fail_before_running_or_creating_output(self):
        invalid = [('base',), ('full', '--tracks', 'silverstone', 'silverstone'),
                   ('full', '--platforms', 'macos', 'macos'),
                   ('content', '--macos-runtime-data', str(self.root)),
                   ('base', '--macos-workspace', str(self.root))]
        with contextlib.redirect_stderr(io.StringIO()):
            for values in invalid:
                with self.subTest(values=values), self.assertRaises(SystemExit):
                    self.args(*values)
        self.assertFalse(self.output.exists())

    def test_preview_and_editor_path_have_no_side_effects(self):
        with patch('prepare_release.subprocess.run') as run, contextlib.redirect_stdout(io.StringIO()):
            prepare_release.main(['--path', 'full', '--output', str(self.output)])
            prepare_release.main(['--path', 'editor', '--execute'])
            run.assert_not_called()
        self.assertFalse(self.output.exists())

    def test_timeout_cancels_owned_builder_and_unity_process_group(self):
        with patch('prepare_release.subprocess.Popen') as popen, patch('prepare_release.os.killpg') as kill:
            process = popen.return_value
            process.pid = 12345
            process.wait.side_effect = [subprocess.TimeoutExpired('builder', 1500), 0]
            with self.assertRaises(subprocess.TimeoutExpired):
                prepare_release.run_command(['builder'], check=True, timeout=1500)
            popen.assert_called_once_with(['builder'], start_new_session=True)
            kill.assert_called_once_with(12345, signal.SIGTERM)

    def test_process_exit_failure_is_reported_without_retry(self):
        with patch('prepare_release.subprocess.Popen') as popen:
            popen.return_value.wait.return_value = 2
            with self.assertRaises(subprocess.CalledProcessError):
                prepare_release.run_command(['builder'], check=True, timeout=1500)
            self.assertEqual(popen.call_count, 1)

    def test_execute_stops_on_first_failure_and_retains_completed_evidence(self):
        steps = prepare_release.plan(self.args('full'), self.tool)
        calls = []

        def run(command, **kwargs):
            self.assertEqual(kwargs, {'check': True, 'timeout': 1500})
            calls.append(command)
            if len(calls) == 2:
                raise subprocess.CalledProcessError(1, command)

        with self.assertRaises(subprocess.CalledProcessError):
            prepare_release.execute(steps, self.output, run=run)
        self.assertEqual(len(calls), 2)
        evidence = json.loads((self.output/'preparation.json').read_text())
        self.assertEqual(evidence['completed'], 1)
        self.assertEqual(evidence['steps'], steps)
        # Never overwrite a completed or failed candidate on a second invocation.
        with self.assertRaises(FileExistsError):
            prepare_release.execute(steps, self.output, run=run)


class FrozenSourceTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix='drive424-freeze-test-', dir='/private/tmp')
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name).resolve()
        self.source = self.root/'project'
        self.invoker = self.root/'invoker'
        self.tool = self.invoker/'Tools/Drive424Release'
        for path in ('Assets/Resources', 'Packages', 'ProjectSettings', 'Library', 'Tools/LeMansGeometry'):
            (self.source/path).mkdir(parents=True)
        self.asset = self.source/'Assets/Resources/settings.asset'
        self.asset.write_text('original tuning')
        self.tool.mkdir(parents=True)
        (self.tool/'build.py').write_text('captured builder')
        shared = self.invoker/'Assets/Features/Drive424 Content'
        shared.mkdir(parents=True)
        (shared/'runtime.cs').write_text('invoking runtime')
        self.snapshot = self.root/'snapshot'

    def copy(self, source, destination):
        destination.parent.mkdir(parents=True, exist_ok=True)
        shutil.copytree(source, destination)

    def capture(self, copy=None):
        return freeze(self.source, self.tool, self.snapshot, copy=copy or self.copy)

    def test_both_platforms_keep_captured_assets_and_tools_after_live_edits(self):
        manifest = self.capture()
        self.asset.write_text('later live tuning')
        (self.tool/'build.py').write_text('later live builder')
        (self.invoker/'Assets/Features/Drive424 Content/runtime.cs').write_text('later live runtime')
        for platform in ('macos', 'windows'):
            workspace = self.root/platform
            for name in ('Assets', 'Packages', 'ProjectSettings'):
                self.copy(self.snapshot/name, workspace/name)
            verify_project_copy(workspace, manifest)
            self.assertEqual((workspace/'Assets/Resources/settings.asset').read_text(), 'original tuning')
            self.assertEqual((workspace/'Assets/Features/Drive424 Content/runtime.cs').read_text(), 'invoking runtime')
        self.assertEqual((self.snapshot/'Tools/Drive424Release/build.py').read_text(), 'captured builder')
        verify_snapshot(self.snapshot, manifest)
        self.assertEqual(read_manifest(self.snapshot/MANIFEST)['id'], manifest['id'])

    def test_capture_rejects_live_changes_before_any_build(self):
        def changing_copy(source, destination):
            self.copy(source, destination)
            if source.name == 'Library':
                self.asset.write_text('changed during capture')
        with self.assertRaisesRegex(ValueError, 'changed during snapshot capture'):
            self.capture(copy=changing_copy)
        self.assertFalse((self.snapshot/MANIFEST).exists())

    def test_snapshot_and_workspace_corruption_are_detected(self):
        manifest = self.capture()
        (self.snapshot/'Assets/Resources/settings.asset').write_text('changed snapshot')
        with self.assertRaisesRegex(ValueError, 'Frozen source changed'):
            verify_snapshot(self.snapshot, manifest)
        workspace = self.root/'macos'
        for name in ('Assets', 'Packages', 'ProjectSettings'):
            self.copy(self.snapshot/name, workspace/name)
        with self.assertRaisesRegex(ValueError, 'does not match'):
            verify_project_copy(workspace, manifest)

    def test_full_execution_records_one_snapshot_even_when_live_source_changes(self):
        output = self.root.with_name(self.root.name+'-candidate')
        self.addCleanup(lambda: shutil.rmtree(output, ignore_errors=True))
        args = prepare_release.arguments(['--path', 'full', '--source', str(self.source), '--output', str(output)])
        steps = prepare_release.plan(args, self.tool)
        calls = []

        def run(command, **kwargs):
            calls.append(command)
            self.asset.write_text('live edit during step '+str(len(calls)))
            self.assertEqual(Path(command[2]).read_text(), 'captured builder')
            self.assertEqual((output/'source/Assets/Resources/settings.asset').read_text(), 'original tuning')

        with patch('prepare_release.freeze', side_effect=lambda source, tool, dest: freeze(source, tool, dest, copy=self.copy)):
            prepare_release.execute(steps, output, run=run, freeze_from=(self.source, self.tool))
        evidence = json.loads((output/'preparation.json').read_text())
        self.assertEqual(len(calls), 8)
        self.assertEqual(evidence['completed'], 8)
        self.assertTrue(evidence['snapshotVerifiedAfterBuilds'])
        self.assertEqual(evidence['snapshotId'], read_manifest(output/'source'/MANIFEST)['id'])


class SettingsBuildTests(unittest.TestCase):
    def test_settings_mode_exports_without_replacing_layout_or_requiring_build_report(self):
        with tempfile.TemporaryDirectory(prefix='drive424-settings-test-', dir='/private/tmp') as folder:
            root = Path(folder).resolve()
            workspace = root/'workspace'
            layout = workspace/'Assets/AddressableAssetsData'
            layout.mkdir(parents=True)
            sentinel = layout/'retained.asset'
            sentinel.write_text('retained layout')
            (workspace/'.drive424-build-copy').write_text('owned')
            (workspace/'Packages').mkdir()
            (workspace/'Packages/manifest.json').write_text('{"dependencies":{}}')
            output = root/'candidate'
            calls = []

            def unity(command, **kwargs):
                calls.append(command)
                self.assertEqual(command[command.index('-executeMethod') + 1],
                                 'Perrinn.Drive424.EditorTools.Drive424CarSettingsExporter.Export')
                self.assertIn('-forgetProjectPath', command)
                self.assertEqual(kwargs['timeout'], 900)
                self.assertEqual(kwargs['env']['DRIVE424_TRACK'], 'silverstone')
                settings = output/'Settings'
                settings.mkdir()
                for name in ('car-settings.json', 'competition.json'):
                    (settings/name).write_text('{}')
                return subprocess.CompletedProcess(command, 0)

            argv = ['build.py', '--settings-only', '--track', 'silverstone',
                    '--workspace', str(workspace), '--source', str(root), '--output', str(output)]
            with patch('sys.argv', argv), patch('build.shutil.copytree'), patch('build.subprocess.run', side_effect=unity), contextlib.redirect_stdout(io.StringIO()):
                build.main()
            self.assertEqual(len(calls), 1)
            self.assertEqual(sentinel.read_text(), 'retained layout')
            self.assertFalse((output/'BuildEvidence').exists())
            self.assertFalse((output/'Player').exists())


if __name__ == '__main__':
    unittest.main()


class SpaGeometryTests(unittest.TestCase):
    def test_restore_checks_chunk_hashes_guids_and_preserves_local_edits(self):
        import gzip
        from spa_geometry import restore, PATHS
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder); directory=root/'Tools/SpaGeometry'; directory.mkdir(parents=True)
            entries=[]
            for i, path in enumerate(sorted(PATHS)):
                payload=(b'original geometry '+bytes([i]))*20
                name=Path(path).name+'.part01.gz'
                (directory/name).write_bytes(gzip.compress(payload))
                entries.append(dict(path=path, archives=[name], size=len(payload),
                    sha256=hashlib.sha256(payload).hexdigest(), metadata='fileFormatVersion: 2\nguid: '+str(i+1)*32+'\n'))
            (directory/'manifest.json').write_text(json.dumps(dict(files=entries)))
            restore(root); restore(root)
            for entry in entries:
                self.assertEqual(hashlib.sha256((root/entry['path']).read_bytes()).hexdigest(),entry['sha256'])
                self.assertEqual((root/(entry['path']+'.meta')).read_text(),entry['metadata'])
            altered=root/entries[0]['path'];altered.write_bytes(b'local edits')
            with self.assertRaisesRegex(ValueError,'preserved'):restore(root)
            self.assertEqual(altered.read_bytes(),b'local edits')

    def test_oversized_expansion_fails_before_an_asset_or_metadata_becomes_visible(self):
        import gzip
        from spa_geometry import restore, PATHS
        with tempfile.TemporaryDirectory() as folder:
            root=Path(folder);directory=root/'Tools/SpaGeometry';directory.mkdir(parents=True)
            entries=[]
            for i,path in enumerate(sorted(PATHS)):
                name=Path(path).name+'.part01.gz';(directory/name).write_bytes(gzip.compress(b'too long'))
                entries.append(dict(path=path,archives=[name],size=2,sha256='a'*64,
                    metadata='guid: '+str(i+1)*32+'\n'))
            (directory/'manifest.json').write_text(json.dumps(dict(files=entries)))
            with self.assertRaisesRegex(ValueError,'declared size'):restore(root)
            for path in PATHS:
                self.assertFalse((root/path).exists());self.assertFalse((root/(path+'.meta')).exists())
