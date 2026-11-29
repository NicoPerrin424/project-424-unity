#!/usr/bin/env python3
"""Create the local benchmark report and matched-pose visual evidence."""
import base64, html, json, statistics
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

root=Path('PerformanceResults')
paths=[root/'split-400/silverstone.summary.json',root/'split-200/le-mans.summary.json',root/'baseline/spa.summary.json',root/'split-200/spa.summary.json',root/'split-400/spa.summary.json']
data=[json.loads(p.read_text()) for p in paths]
control=json.loads((root/'split-400/silverstone.summary.json').read_text())
initial=json.loads((root/'baseline/silverstone.summary.json').read_text())
original=data[2]
# Select the highest observed mean; repeat variation and the final control are reported.
chosen=max(data[3:],key=lambda d:d['equal_view_fps'])
variant=chosen['variant']
labels={'silverstone':'Silverstone','le-mans':'Le Mans','spa':'Spa'}
rows=[]
for d in data:
 rows.append('<tr>'+''.join(f'<td>{html.escape(s)}</td>' for s in [labels[d['track']],d['variant'],f"{d['equal_view_fps']:.1f}",f"{d['pooled_p95_ms']:.2f}",f"{d['pooled_p99_ms']:.2f}",f"{d['draws']:,.0f}",f"{d['batches']:,.0f}",f"{d['setPass']:,.0f}",f"{d['triangles']/1e6:.2f} M",f"{d['gpuMs']:.2f}",f"{d['max_allocated_mb']:.1f}"] )+'</tr>')
repeat_rows=''.join('<tr>'+''.join('<td>'+html.escape(v)+'</td>' for v in [labels[d['track']]+' / '+d['variant']]+[f'{v:.1f}' for v in d['repeat_fps']])+'</tr>' for d in data)
# These are actual player screenshots at identical camera poses, scaled only for this contact sheet.
font=ImageFont.load_default(size=19)
canvas=Image.new('RGB',(1280,1600),'#fafbfa');draw=ImageDraw.Draw(canvas)
draw.text((15,12),'Spa before',fill='#263a3a',font=font);draw.text((655,12),'Spa '+variant,fill='#263a3a',font=font)
for row,view in enumerate([0,3,6,9]):
 for col,(folder,prefix) in enumerate([('baseline','baseline'),(variant,variant)]):
  source=root/f'{folder}/spa-{prefix}-view-{view:02}.png'
  image=Image.open(source).convert('RGB');assert image.size==(1280,720)
  image=image.resize((640,360),Image.Resampling.LANCZOS)
  y=45+row*385;canvas.paste(image,(col*640,y));draw.text((15+col*640,y+361),f'View {view:02}',fill='#536663',font=font)
canvas.save(root/'spa-before-after.png')
def embed(path):return 'data:image/png;base64,'+base64.b64encode(path.read_bytes()).decode()
change=(chosen['equal_view_fps']/original['equal_view_fps']-1)*100
tri=(1-chosen['triangles']/original['triangles'])*100
drift=(control['equal_view_fps']/initial['equal_view_fps']-1)*100
raw_links=' · '.join(f'<a href="{html.escape(str(p.relative_to(root)).replace(".summary.json",".json"))}">{labels[d["track"]]} / {d["variant"]}</a>' for p,d in zip(paths,data))
page=f'''<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>Track rendering benchmark</title><style>body{{margin:40px auto;max-width:1240px;padding:0 20px;font:16px/1.55 system-ui;color:#263a3a;background:#fafbfa}}h1{{font-weight:500}}h2{{font-size:21px;font-weight:500;margin-top:40px}}a{{color:#356a60}}img{{display:block;width:100%;height:auto;margin:25px 0}}table{{border-collapse:collapse;font-size:13px;width:100%}}td,th{{padding:10px 9px;text-align:left;border-bottom:1px solid #dde4e1;white-space:nowrap}}th{{font-weight:500}}.scroll{{overflow:auto}}.meta{{color:#536663}}code{{font-size:13px}}</style>
<h1>Silverstone, Le Mans and Spa rendering</h1><p class="meta">29 November 2026 · Independent Unity 2021.3.45f2 copy · No main-checkout changes</p>
<p>The selected Spa candidate is <strong>{variant}</strong>: <strong>{chosen['equal_view_fps']:.0f} FPS</strong>, a {change:.0f}% gain over the original {original['equal_view_fps']:.0f} FPS. Submitted triangles fall by {tri:.0f}%. All track triangles and their attributes, materials and collision geometry are retained.</p>
<p>This is a rendering benchmark at fixed cockpit viewpoints. Driving physics, HUD, mirrors, post effects and external integrations are disabled equally. These figures do not predict full driving or VR FPS.</p>
<img src="{embed(root/'comparison.png')}" alt="Average FPS, frame time, draw calls and submitted triangles across the three tracks and Spa optimization stages">
<h2>Measured results</h2><div class="scroll"><table><tr><th>Track</th><th>Stage</th><th>FPS</th><th>P95 ms</th><th>P99 ms</th><th>Draws</th><th>Batches</th><th>SetPass</th><th>Triangles/frame</th><th>GPU ms</th><th>Allocated MiB</th></tr>{''.join(rows)}</table></div>
<p class="meta">FPS is the mean of twelve equally weighted viewpoint means. Frame-time percentiles pool all measured frames. Draws, batches, triangles and GPU times are equally weighted by viewpoint. Triangles include shadow passes and the shared car. Allocated memory is Unity's reported allocation, not total process RAM or complete GPU memory. Render-thread recorder samples returned zero and are not interpreted as zero rendering cost.</p>
<h2>Repeatability and limits</h2><div class="scroll"><table><tr><th>Track / stage</th><th>Pass 1 FPS</th><th>Pass 2 FPS</th><th>Pass 3 FPS</th></tr>{repeat_rows}</table></div>
<p>Final Silverstone control: {control['equal_view_fps']:.1f} FPS versus {initial['equal_view_fps']:.1f} initially ({drift:+.1f}% drift). The main Editor and normal desktop applications remained open. Viewpoints sample the circuit at twelve equal distances; this does not establish every corner's worst case. Windows, VR, multiplayer and complete driving remain separate acceptance checks.</p>
<h2>Method and scope</h2><p>Apple M2 Max, 30 GPU cores, 64 GB unified memory; native macOS development player with Metal; 1280×720; Fantastic quality; 8× MSAA; VSync disabled; 70° field of view; 1500 m far clip; 400 m shadow distance. Each track uses twelve fixed on-track viewpoints, three passes, two seconds of warm-up and three seconds of sampling per view, with a prior untimed traversal. A run is bounded to 300 seconds and 120,000 samples. Screenshots and their readback settle outside the sample windows. CPU/GPU timing streams can lag and are not additive.</p>
<p>Silverstone and Le Mans remain unchanged. Spa's 200 m stage partitions large source meshes without deleting or clipping triangles. The 400 m stage tests the CPU/draw-call tradeoff with fewer chunks. Mesh output is packed into assets below 90 MiB. Original FBX files remain intact. Spa's staged scene preserves the current timing, grid, surfaces and TV rig.</p>
<p>The small mean FPS difference between the 200 m and 400 m stages is within pass-to-pass variation. The 400 m candidate also reduces draw calls, chunk count and allocated memory, which supports choosing it without claiming a statistically proven FPS advantage over 200 m.</p>
<p>The initial copy inherited temporary Spa authoring requests. Regression checks exposed their effects; the helpers were disabled only in the copy, completed Spa authoring dependencies were copied in, and an exact inventory comparison confirmed the original rendering baseline remains applicable. Original and completed scene snapshots and failed setup checks remain in the evidence folder.</p>
<h2>Visual evidence</h2><p>Actual player renders at matched poses, before and after the selected split. All twelve full-size captures remain alongside the raw data.</p><img src="{embed(root/'spa-before-after.png')}" alt="Four matched cockpit views of Spa before and after spatial splitting">
<h2>Validation</h2><p>All 14 final focused checks passed, including rebuilding the scene with optimization retained, exact triangle attributes and materials, renderer settings, collision and driving behavior, timing, track limits, the surface repair and bounded generated-asset sizes. The three-track diagnostic player built successfully. Benchmark runtime code is unchanged across the measured stages; final Editor-only rebuild integration was checked separately.</p><h2>Evidence and handoff</h2><p>Raw frame reports: {raw_links}. Per-capture CSV and summary JSON files accompany each report. Build and test logs remain in the stage directories.</p><p>All changes remain in <code>{html.escape(str(Path.cwd()))}</code>. Transfer the scoped optimization tool and tests, then apply the chosen split to the latest main Spa scene so newer authoring work is preserved. Do not replace the whole checkout or copy diagnostic mute, player settings, benchmark scenes or inherited editor state into the main project.</p></html>'''
(root/'report.html').write_text(page)
(root/'selection.json').write_text(json.dumps({'selected':variant,'fps_gain_percent':change,'submitted_triangle_reduction_percent':tri,'silverstone_control_drift_percent':drift},indent=2))
print('Selected',variant,'FPS gain',round(change,1),'%', 'control drift',round(drift,1),'%')
