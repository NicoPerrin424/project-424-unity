"""Plan or prepare local Drive 424 candidates; never package, install or publish."""
import argparse
import json
import os
from pathlib import Path
import shlex
import signal
import subprocess
import sys
from frozen_source import MANIFEST, freeze, verify_snapshot
from build import verify_prepared_addressables

TRACKS = ('nordschleife', 'silverstone', 'le-mans')
PREVIEW_TRACKS = (*TRACKS, 'goodwood')
PLATFORMS = ('macos', 'windows')


def arguments(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--path', required=True, choices=('full', 'base', 'content', 'settings', 'editor'))
    parser.add_argument('--tracks', nargs='+', choices=PREVIEW_TRACKS, default=list(TRACKS))
    parser.add_argument('--platforms', nargs='+', choices=PLATFORMS, default=list(PLATFORMS))
    parser.add_argument('--output', type=Path, help='New /private/tmp/drive424-* candidate directory')
    parser.add_argument('--source', type=Path)
    parser.add_argument('--unity', type=Path)
    for platform in PLATFORMS:
        parser.add_argument('--' + platform + '-workspace', type=Path,
                            help='Existing owned prepared snapshot (required for base-only)')
        parser.add_argument('--' + platform + '-runtime-data', type=Path,
                            help='Compatible same-platform StreamingAssets/aa for base-only')
    parser.add_argument('--execute', action='store_true', help='Run the printed plan; default is read-only preview')
    args = parser.parse_args(argv)
    if len(set(args.tracks)) != len(args.tracks) or len(set(args.platforms)) != len(args.platforms):
        parser.error('Select each circuit/platform only once.')
    if args.path == 'editor':
        if any((args.output, args.source, args.unity)) or any(
                getattr(args, platform + suffix) for platform in PLATFORMS
                for suffix in ('_workspace', '_runtime_data')):
            parser.error('Editor-only changes have no candidate outputs or build inputs.')
        return args
    if not args.output:
        parser.error('--output is required for candidate preparation.')
    args.output = args.output.resolve()
    # Check the first component below /private/tmp, not a string prefix on a deeper path.
    if args.output.parent != Path('/private/tmp') or not args.output.name.startswith('drive424-'):
        parser.error('Use a new direct /private/tmp/drive424-* candidate directory.')
    if args.output.exists():
        parser.error('Candidate output already exists; keep it and choose a new directory.')
    for platform in PLATFORMS:
        workspace = getattr(args, platform + '_workspace')
        runtime_data = getattr(args, platform + '_runtime_data')
        if (workspace or runtime_data) and (args.path != 'base' or platform not in args.platforms):
            parser.error('Prepared workspaces/runtime data apply only to selected base-only platforms.')
        if args.path == 'base' and platform in args.platforms:
            if not workspace:
                parser.error('--' + platform + '-workspace is required for base-only preparation.')
            workspace = workspace.resolve()
            if not str(workspace).startswith('/private/tmp/drive424-') or not (workspace / 'Assets').is_dir():
                parser.error('Base-only requires an existing disposable prepared project.')
            if not any((workspace / marker).is_file() for marker in ('.drive424-build-copy', 'Drive424Audit.txt')):
                parser.error('Base-only workspace is missing its ownership marker.')
            if not (workspace / 'Assets/AddressableAssetsData').is_dir():
                parser.error('Base-only workspace is missing prepared Addressables settings.')
            verify_prepared_addressables(workspace)
            setattr(args, platform + '_workspace', workspace)
            if runtime_data and not all((runtime_data / name).is_file() for name in ('settings.json', 'catalog.json')):
                parser.error('Runtime data requires settings.json and catalog.json; the builder also verifies platform compatibility.')
    return args


def plan(args, tool):
    """At most six sequential Unity invocations; a full release builds one base/platform."""
    steps = []
    if args.path == 'editor':
        return steps
    # Settings/competition exports are platform independent; export each circuit just once.
    platforms = args.platforms[:1] if args.path == 'settings' else args.platforms
    for platform in platforms:
        workspace = (getattr(args, platform + '_workspace') if args.path == 'base'
                     else args.output / 'workspaces' / platform)
        tracks = args.tracks[:1] if args.path == 'base' else args.tracks
        for index, track in enumerate(tracks):
            mode = ('full' if index == 0 else 'content') if args.path == 'full' else args.path
            output = args.output / ('settings' if mode == 'settings' else platform) / (
                'base' if mode == 'base' else track)
            frozen = args.output / 'source' if args.path == 'full' else None
            builder = frozen / 'Tools/Drive424Release/build.py' if frozen else tool / 'build.py'
            command = [sys.executable, '-B', str(builder), '--platform', platform,
                       '--track', track, '--workspace', str(workspace), '--output', str(output)]
            if mode != 'full':
                command.append('--' + mode + '-only')
            if frozen:
                command.extend(['--source', str(frozen), '--snapshot-manifest', str(frozen / MANIFEST)])
            for flag in (('unity',) if frozen else ('source', 'unity')):
                value = getattr(args, flag)
                if value:
                    command.extend(['--' + flag, str(value.resolve())])
            runtime_data = getattr(args, platform + '_runtime_data')
            if runtime_data:
                command.extend(['--runtime-data', str(runtime_data.resolve())])
            steps.append({'mode': mode, 'platform': platform, 'track': track,
                          'output': str(output), 'command': command})
    return steps


def run_command(command, check, timeout):
    # Own a process group so cancellation also stops the builder's Unity child.
    process = subprocess.Popen(command, start_new_session=True)
    try:
        code = process.wait(timeout=timeout)
    except BaseException:
        try:
            os.killpg(process.pid, signal.SIGTERM)
            process.wait(timeout=5)
        except ProcessLookupError:
            pass
        except subprocess.TimeoutExpired:
            os.killpg(process.pid, signal.SIGKILL)
            process.wait(timeout=5)
        raise
    if check and code:
        raise subprocess.CalledProcessError(code, command)


def execute(steps, output, run=None, freeze_from=None):
    run = run or run_command
    output.mkdir(parents=True, exist_ok=False)
    evidence = {'steps': steps, 'completed': 0}
    receipt = output / 'preparation.json'
    receipt.write_text(json.dumps(evidence, indent=2) + '\n')
    snapshot = None
    if freeze_from:
        snapshot = freeze(*freeze_from, output / 'source')
        evidence['snapshotId'] = snapshot['id']
        receipt.write_text(json.dumps(evidence, indent=2) + '\n')
    for step in steps:
        # build.py bounds Unity to 900s and each of four copy operations to 120s.
        # This outer ceiling also bounds preparation overhead. No retries or parallel Editors.
        run(step['command'], check=True, timeout=1500)
        evidence['completed'] += 1
        receipt.write_text(json.dumps(evidence, indent=2) + '\n')
    if snapshot:
        verify_snapshot(output / 'source', snapshot)
        evidence['snapshotVerifiedAfterBuilds'] = True
        receipt.write_text(json.dumps(evidence, indent=2) + '\n')


def main(argv=None):
    args = arguments(argv)
    tool = Path(__file__).resolve().parent
    steps = plan(args, tool)
    if not steps:
        print('Editor-only: no packaged simulation candidate is required. Run the affected Editor checks.')
        return
    if args.path == 'full':
        print('Capture and verify one frozen source tree before either platform starts: ' + str(args.output/'source'), flush=True)
    for step in steps:
        print(shlex.join(step['command']), flush=True)
    if args.path in ('full', 'base'):
        for step in steps:
            if step['mode'] in ('full', 'base'):
                print('Shared ' + step['platform'] + ' packaging --build-root: ' + step['output'])
    if args.path == 'settings':
        print('Settings exports only: combine with verified compatible content before publisher preview; do not publish this directory as a complete release.')
    if args.execute:
        capture = ((args.source or tool.parent.parent).resolve(), tool) if args.path == 'full' else None
        execute(steps, args.output, freeze_from=capture)
    else:
        print('Preview only. Add --execute to prepare local candidates.')


if __name__ == '__main__':
    def terminate(signum, frame):
        raise SystemExit(128 + signum)
    signal.signal(signal.SIGTERM, terminate)
    main()
