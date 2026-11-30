#!/usr/bin/env python3
"""Run the local Spa replay investigation in a muted, disposable Unity project."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--source', type=Path, default=Path(__file__).resolve().parents[2])
    parser.add_argument('--fixture', type=Path, required=True, help='Anonymized D4R1 2026-11-30 12:17 Spa minute, kept outside Git')
    parser.add_argument('--output', type=Path, required=True, help='New directory for the snapshot and evidence')
    parser.add_argument('--unity', type=Path, default=Path('/Applications/Unity/Hub/Editor/2021.3.45f2/Unity.app/Contents/MacOS/Unity'))
    parser.add_argument('--capture', action='store_true', help='Enable graphics and four still captures; default measurements are headless')
    parser.add_argument('--packs', action='store_true', help='Also exercise two- and ten-car live mode with delayed/jittered/lost packets')
    parser.add_argument('--speed-trace', action='store_true', help='Trace physical speed and motor RPM with audio processing enabled and output muted')
    args = parser.parse_args()
    source, fixture, output = (p.expanduser().resolve() for p in (args.source, args.fixture, args.output))
    if output.exists():
        parser.error('--output must be a new directory; existing projects/evidence are never replaced')
    if not args.unity.is_file() or not fixture.is_file() or not source.is_dir():
        parser.error('Unity, source project and fixture must exist')
    if fixture.stat().st_size > 2 * 1024 * 1024:
        parser.error('Fixture exceeds 2 MiB')
    sys.path.insert(0, str(source / 'Tools/Drive424Release'))
    from frozen_source import freeze
    output.mkdir(parents=True, mode=0o700)
    snapshot = output / 'project'
    manifest = freeze(source, source / 'Tools/Drive424Release', snapshot)
    audio = snapshot / 'ProjectSettings/AudioManager.asset'
    audio.write_text(audio.read_text().replace('m_Volume: 1', 'm_Volume: 0'))
    shutil.copyfile(fixture, output / 'spa-1217-anonymized.bin')
    script = Path(__file__).with_name('Drive424SpaReplayDiagnosticTests.cs')
    shutil.copyfile(script, snapshot / 'Assets/Features/Drive424 Content/Editor' / script.name)
    if args.speed_trace:
        speed_script = Path(__file__).with_name('SpeedContinuityDiagnosticTests.cs')
        shutil.copyfile(speed_script, snapshot / 'Assets/Features/Drive424 Content/Editor' / speed_script.name)
    evidence = {'snapshot': manifest['id'], 'fixtureSha256': hashlib.sha256(fixture.read_bytes()).hexdigest(),
                'testSha256': hashlib.sha256(script.read_bytes()).hexdigest(), 'mode': 'production',
                'note': 'Uses the production shared clone path; future samples cannot renew accepted-reference freshness'}
    (output / 'inputs.json').write_text(json.dumps(evidence, indent=2) + '\n')
    env = dict(os.environ, SPA_REPLAY_DIAGNOSTIC=str(output), SPA_REPLAY_CAPTURE='1' if args.capture else '0')
    # Never inherit a native driving/replay handoff into this offline diagnostic.
    for key in list(env):
        if key.startswith('DRIVE424_'):
            del env[key]
    env.pop('SPA_REPLAY_INTERPOLATED', None)
    if args.speed_trace:
        env['SPEED_CONTINUITY_OUTPUT'] = str(output)
    if args.packs:
        env['SHARED_MOTION_OUTPUT'] = str(output)
    test_filter = 'Drive424SpaReplayDiagnosticTests'
    if args.packs:
        test_filter += ';Drive424NetworkRobustnessTests.TwoDriversWithJitterAndLoss;Drive424NetworkRobustnessTests.TenDriversWithJitterAndLoss'
    if args.speed_trace:
        test_filter += ';SpeedContinuityDiagnosticTests'
    command = [str(args.unity), '-batchmode', '-noaudio', '-forgetProjectPath', '-projectPath', str(snapshot),
               '-runTests', '-testPlatform', 'EditMode', '-testFilter', test_filter,
               '-testResults', str(output / 'results.xml'), '-logFile', str(output / 'unity.log')]
    if args.speed_trace:
        command.remove('-noaudio')
    if not args.capture:
        command.insert(2, '-nographics')
    try:
        result = subprocess.run(command, env=env, timeout=300)
    except subprocess.TimeoutExpired:
        print('Diagnostic exceeded five minutes; its runner was stopped. Evidence is retained.', file=sys.stderr)
        return 1
    print('Results:', output / 'results.xml')
    return result.returncode


if __name__ == '__main__':
    raise SystemExit(main())
