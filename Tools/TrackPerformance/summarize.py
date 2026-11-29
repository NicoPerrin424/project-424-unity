#!/usr/bin/env python3
"""Validate raw captures and summarize equally sampled circuit viewpoints."""
import argparse, csv, json, math, statistics
from pathlib import Path


def percentile(values, percent):
    values = sorted(values)
    index = (len(values) - 1) * percent / 100
    lo, hi = math.floor(index), math.ceil(index)
    return values[lo] + (values[hi] - values[lo]) * (index - lo)


def summarize(path):
    report = json.loads(path.read_text())
    assert report['complete'], f'Incomplete run: {path}'
    assert len(report['captures']) == 36, f'Expected 12 views x 3 repeats: {path}'
    assert report['vSync'] == 0 and report['msaa'] == 8 and report['quality'] == 0
    assert report['api'] == 'Metal'
    # Permit only isolated zero-counter transients. Keep their elapsed time in FPS.
    raw_frames=[f for c in report['captures'] for f in c['frames']]
    assert all(f['ms']>0 and f['width']==1280 and f['height']==720 for f in raw_frames)
    assert all(f[k]>=0 for f in raw_frames for k in ['draws','triangles','batches'])
    missing=[f for f in raw_frames if min(f['draws'],f['triangles'],f['batches'])==0]
    assert len(missing)<=3 and len(missing)<=len(raw_frames)*.0001, 'Too many frames lack drawing counters; repeat under stable window conditions.'
    rows = []
    for capture in report['captures']:
        frames = capture['frames']
        assert frames and all(f['width'] == 1280 and f['height'] == 720 for f in frames)
        rendered=[f for f in frames if min(f['draws'],f['triangles'],f['batches'])>0]
        assert len(frames)-len(rendered)<=1
        assert len(rendered)>=len(frames)*.995
        row = dict(repeat=capture['repeat'], view=capture['view'], frames=len(rendered), source_frames=len(frames), missing_counter_frames=len(frames)-len(rendered),
                   fps=len(rendered) * 1000 / sum(f['ms'] for f in frames),
                   p95_ms=percentile([f['ms'] for f in frames], 95),
                   p99_ms=percentile([f['ms'] for f in frames], 99))
        for key in ['draws', 'batches', 'setPass', 'triangles', 'vertices', 'mainMs', 'renderMs', 'cpuMs', 'gpuMs', 'gcBytes']:
            valid = [f[key] for f in rendered if f[key] >= 0]
            row[key] = statistics.mean(valid) if valid else None
        rows.append(row)
    views = []
    for view in range(12):
        samples = [r for r in rows if r['view'] == view]
        assert len(samples) == 3
        result = {'view': view}
        for key in rows[0]:
            if key not in ['repeat', 'view']:
                valid = [r[key] for r in samples if r[key] is not None]
                result[key] = statistics.mean(valid) if valid else None
        result['repeat_fps_min'] = min(r['fps'] for r in samples)
        result['repeat_fps_max'] = max(r['fps'] for r in samples)
        views.append(result)
    all_frames = [f for c in report['captures'] for f in c['frames']]
    result = {'path': str(path), 'track': report['track'], 'variant': report['variant'],
              'frames': len(all_frames)-len(missing), 'source_frames':len(all_frames), 'missing_counter_frames':len(missing), 'views': views,
              'equal_view_fps': statistics.mean(v['fps'] for v in views),
              'pooled_fps': (len(all_frames)-len(missing)) * 1000 / sum(f['ms'] for f in all_frames),
              'pooled_p95_ms': percentile([f['ms'] for f in all_frames], 95),
              'pooled_p99_ms': percentile([f['ms'] for f in all_frames], 99),
              'slowest_view_fps': min(v['fps'] for v in views),
              'repeat_fps': [statistics.mean(r['fps'] for r in rows if r['repeat'] == i) for i in range(3)],
              'max_allocated_mb': max(f['allocatedBytes'] for f in all_frames) / 1024**2,
              'environment': {k: report[k] for k in ['unity','gpu','cpu','api','quality','msaa','vSync','width','height','farClip','fov','shadowDistance','warmup','sample']},
              'scope': report['scope']}
    for key in ['draws','batches','setPass','triangles','vertices','mainMs','renderMs','cpuMs','gpuMs','gcBytes']:
        valid=[v[key] for v in views if v[key] is not None]
        result[key] = statistics.mean(valid) if valid else None
    path.with_suffix('.summary.json').write_text(json.dumps(result, indent=2))
    with path.with_suffix('.captures.csv').open('w') as out:
        writer=csv.DictWriter(out,fieldnames=rows[0].keys());writer.writeheader();writer.writerows(rows)
    return result


def main():
    parser=argparse.ArgumentParser();parser.add_argument('reports',nargs='+',type=Path)
    args=parser.parse_args()
    for path in args.reports:
        r=summarize(path)
        print(f"{r['track']} / {r['variant']}: {r['equal_view_fps']:.1f} FPS, slowest view {r['slowest_view_fps']:.1f}, p95 {r['pooled_p95_ms']:.2f} ms, draws {r['draws']:.1f}, triangles {r['triangles']:,.0f}, GPU {r['gpuMs']}, repeats {[round(f,1) for f in r['repeat_fps']]}")


if __name__ == '__main__': main()
