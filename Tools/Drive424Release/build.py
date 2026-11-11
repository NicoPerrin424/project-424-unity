#!/usr/bin/env python3
"""Build selected circuit content and a minimal base from a temporary copy of the real project."""
import argparse
import base64
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
from frozen_source import read_manifest, verify_project_copy


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--workspace', type=Path)
    parser.add_argument('--source', type=Path, help='Unity source checkout; release tools stay in this repository')
    parser.add_argument('--snapshot-manifest', type=Path, help='Full-preparation frozen source manifest')
    parser.add_argument('--track', choices=['nordschleife','silverstone','le-mans'], default='nordschleife')
    parser.add_argument('--refresh-layout', action='store_true', help='Explicitly author the selected layout in the disposable copy')
    parser.add_argument('--platform', choices=['macos','windows'], default='macos')
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument('--base-only', action='store_true')
    mode.add_argument('--content-only', action='store_true')
    mode.add_argument('--settings-only', action='store_true', help='Export settings/competition without building content or a player')
    parser.add_argument('--output', type=Path)
    parser.add_argument('--runtime-data', type=Path, help='Reuse StreamingAssets/aa from a compatible same-platform player for a base-only build')
    parser.add_argument('--unity', default='/Applications/Unity/Hub/Editor/2021.3.45f2/Unity.app/Contents/MacOS/Unity')
    args = parser.parse_args()
    if args.runtime_data and not args.base_only:parser.error('--runtime-data requires --base-only')
    tool = Path(__file__).resolve().parent
    source = (args.source or tool.parent.parent).resolve()
    snapshot = None
    if args.snapshot_manifest:
        if args.snapshot_manifest.resolve().parent != source or tool != source/'Tools/Drive424Release':
            parser.error('Frozen builds must use the captured source and captured release tools together.')
        snapshot = read_manifest(args.snapshot_manifest.resolve())
    name = {'nordschleife':'Nordschleife','silverstone':'Silverstone','le-mans':'Le Mans'}[args.track]
    output = tool.parent.parent/'Builds/Drive424'/(name.replace(' ', '') + ('Windows' if args.platform == 'windows' else ''))
    if args.base_only: output = output/'BaseCandidate'
    if args.output:
        output = args.output.resolve()
        if not str(output).startswith('/private/tmp/drive424-') and tool.parent.parent/'Builds' not in output.parents:
            raise SystemExit('Output must be an owned Drive424 temporary directory or beneath Builds.')
    output.mkdir(parents=True, exist_ok=True)
    if shutil.disk_usage(source).free < 3 * 1024**3:
        raise SystemExit('At least 3 GiB free disk space is required before building.')
    workspace = args.workspace.resolve() if args.workspace else Path(tempfile.mkdtemp(prefix='drive424-release-', dir='/private/tmp'))
    if not str(workspace).startswith('/private/tmp/drive424-'):
        raise SystemExit('Use a disposable /private/tmp/drive424-* build workspace.')
    existing = (workspace/'Assets').exists()
    if existing:
        if not (workspace/'Drive424Audit.txt').exists() and not (workspace/'.drive424-build-copy').exists():
            raise SystemExit('Refusing to alter a project that is not an owned build/audit copy.')
    else:
        workspace.mkdir(parents=True, exist_ok=True)
        for folder in ['Assets','Packages','ProjectSettings','Library']:
            subprocess.run(['/bin/cp','-cR',str(source/folder),str(workspace/folder)],check=True,timeout=120)
    if snapshot:
        stamp = workspace/'.drive424-frozen-source.json'
        if existing:
            verified = json.loads(stamp.read_text()) if stamp.is_file() else {}
            if verified.get('snapshotId') != snapshot['id'] or verified.get('initialSourceCopyVerified') is not True:
                raise SystemExit('Workspace belongs to a different frozen source snapshot.')
        else:
            verify_project_copy(workspace, snapshot)
            stamp.write_text(json.dumps({'snapshotId': snapshot['id'], 'initialSourceCopyVerified': True})+'\n')
        (output/'source-inputs.json').write_text(json.dumps({'snapshotId': snapshot['id'], 'source': str(source),
            'workspace': str(workspace), 'initialSourceCopyVerified': True}, indent=2)+'\n')
    if (source/'Tools/LeMansGeometry').is_dir():
        shutil.copytree(source/'Tools/LeMansGeometry', workspace/'Tools/LeMansGeometry', dirs_exist_ok=True)
    (workspace/'.drive424-build-copy').write_text(str(source))
    manifest = workspace/'Packages/manifest.json'
    packages = json.loads(manifest.read_text())
    packages['dependencies']['com.unity.addressables'] = '1.21.21'
    manifest.write_text(json.dumps(packages, indent=2)+'\n')
    shutil.copytree(tool/'Unity', workspace/'Assets/Drive424Release', dirs_exist_ok=True)
    shutil.copytree(tool.parent.parent/'Assets/Features/Drive424 Content', workspace/'Assets/Features/Drive424 Content', dirs_exist_ok=True)
    timing_key = tool/'timing-capture-public-key.json'
    timing_asset = workspace/'Assets/Resources/Drive424TimingCapturePublicKey.json'
    if args.platform == 'windows' and timing_key.is_file():
        if timing_key.stat().st_size > 1024:
            raise SystemExit('Oversized timing capture public key.')
        value = json.loads(timing_key.read_text())
        if not isinstance(value, dict) or set(value) != {'modulus', 'exponent'} or value['exponent'] != 'AQAB':
            raise SystemExit('Invalid timing capture public key.')
        modulus = base64.b64decode(value['modulus'], validate=True)
        if len(modulus) != 256 or modulus[0] < 128 or base64.b64encode(modulus).decode() != value['modulus']:
            raise SystemExit('Timing capture requires its dedicated RSA-2048 public key.')
        timing_asset.parent.mkdir(parents=True, exist_ok=True)
        timing_asset.write_text(json.dumps(value))
    else:
        timing_asset.unlink(missing_ok=True)
    pair_tuning=workspace/'Assets/StreamingAssets/Drive424PairPid.json'
    pair_defaults=source/'ProjectSettings/Drive424ClonePid.json'
    pair_tuning.parent.mkdir(parents=True,exist_ok=True)
    if pair_defaults.is_file():
        if pair_defaults.stat().st_size>8192:raise SystemExit('Pair tuning exceeds its limit.')
        shutil.copy2(pair_defaults,pair_tuning)
    else:pair_tuning.unlink(missing_ok=True)
    if not args.base_only and not args.settings_only:
        identity = workspace/'Assets/AddressableAssetsData'
        if identity.exists(): shutil.rmtree(identity)
        shutil.copytree(tool/'Addressables', identity)
        if args.track != 'nordschleife':
            # Stable per-circuit identities; shared car groups retain their exact GUIDs.
            pins = json.loads((tool/(args.track+'-addressables.json')).read_text())
            for asset in identity.rglob('*'):
                if asset.is_file():
                    text = asset.read_text()
                    for old,new in pins.items():text = text.replace(old,new)
                    asset.write_text(text.replace('nordschleife',args.track))
    environment = dict(os.environ, DRIVE424_TRACK=args.track, DRIVE424_REFRESH_LAYOUT='yes' if args.refresh_layout else 'no', DRIVE424_BUILD_OUTPUT=str(output), DRIVE424_SETTINGS_OUTPUT=str(output/'Settings/car-settings.json'))
    if args.runtime_data:environment['DRIVE424_RUNTIME_DATA'] = str(args.runtime_data.resolve())
    method = ('Perrinn.Drive424.EditorTools.Drive424CarSettingsExporter.Export' if args.settings_only
              else 'Drive424ReleaseBuilder.BuildBaseOnly' if args.base_only
              else 'Drive424ReleaseBuilder.BuildContentOnly' if args.content_only
              else 'Drive424ReleaseBuilder.Build')
    result = subprocess.run([args.unity,'-batchmode','-nographics','-forgetProjectPath','-projectPath',str(workspace),'-buildTarget','StandaloneWindows64' if args.platform == 'windows' else 'StandaloneOSX',
        '-executeMethod',method,'-quit','-logFile',str(output/'build.log')],env=environment,timeout=900)
    print('Unity build exit:', result.returncode, '; workspace:', workspace)
    if result.returncode:
        raise SystemExit('Build failed; inspect ' + str(output/'build.log'))
    if args.settings_only:
        for name in ('car-settings.json', 'competition.json'):
            print((output/'Settings'/name).read_text())
        return
    if not args.base_only:
        evidence = output/'BuildEvidence'
        evidence.mkdir(exist_ok=True)
        layout = workspace/('Assets/Features/Drive424 Content/'+name+' Content Layout.asset')
        shutil.copy2(layout, evidence/layout.name)
        state_target = 'Windows' if args.platform == 'windows' else 'OSX'
        for relative in ['Library/com.unity.addressables/buildlayout.json', 'Assets/AddressableAssetsData/'+state_target+'/addressables_content_state.bin']:
            artifact = workspace/relative
            if not artifact.is_file(): raise SystemExit('Missing Addressables evidence: '+relative)
            shutil.copy2(artifact, evidence/artifact.name)
    print((output/'build-report.json').read_text())


if __name__ == '__main__': main()
