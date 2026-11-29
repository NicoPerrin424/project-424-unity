#!/usr/bin/env python3
"""Stage the diagnostic harness in an independent Unity project copy."""
import json, math, shutil
from pathlib import Path

root=Path(__file__).resolve().parents[2]
version=(root/'ProjectSettings/ProjectVersion.txt').read_text()
assert 'm_EditorVersion: 2021.3.45f2' in version, 'Use the repository Unity version.'
assert (root/'Assets/Locations/Spa/Editor/SpaGraphicsOptimization.cs').is_file(), 'The Spa optimization tool must be present.'
source=root/'Assets/Locations/Spa/centreline.json'
assert source.stat().st_size<4*1024*1024
points=json.loads(source.read_text())['points']
assert 100<=len(points)<=10000 and all(len(p)==3 and all(math.isfinite(v) for v in p) for p in points)
folder=root/'Assets/TrackPerformance';(folder/'Editor').mkdir(parents=True,exist_ok=True)
shutil.copy2(root/'Tools/TrackPerformance/TrackPerformanceRun.cs',folder/'TrackPerformanceRun.cs')
shutil.copy2(root/'Tools/TrackPerformance/TrackPerformanceBuild.cs',folder/'Editor/TrackPerformanceBuild.cs')
(folder/'spa-route.json').write_text(json.dumps({'points':[dict(zip(('x','y','z'),p)) for p in points]}))
audio=root/'ProjectSettings/AudioManager.asset'
lines=audio.read_text().splitlines()
lines=['  m_Volume: 0' if line.startswith('  m_Volume:') else line for line in lines]
audio.write_text('\n'.join(lines)+'\n')
print('Staged diagnostic-only sources and muted this copy:',root)
