#!/usr/bin/env python3
"""Export measured benchmark charts; run in the isolated plotting environment."""
import argparse, json
from pathlib import Path
import matplotlib
matplotlib.use('Agg')
import matplotlib.pyplot as plt

parser=argparse.ArgumentParser();parser.add_argument('--output',type=Path,required=True);parser.add_argument('summaries',nargs='+',type=Path)
args=parser.parse_args();data=[json.loads(p.read_text()) for p in args.summaries]
plt.rcParams.update({'font.family':'DejaVu Sans','font.size':10,'axes.spines.top':False,'axes.spines.right':False,'axes.edgecolor':'#ccd2d4','axes.labelcolor':'#38464b','text.color':'#24343a','xtick.color':'#38464b','ytick.color':'#38464b'})
colors=[{'silverstone':'#87979e','le-mans':'#687c94'}.get(d['track'],{'baseline':'#b57c62','split-200':'#749b8c','split-400':'#417d72'}.get(d['variant'],'#5b8c83')) for d in data]
labels=[{'silverstone':'Silverstone','le-mans':'Le Mans','spa':'Spa'}[d['track']]+'\n'+d['variant'] for d in data]
fig,axes=plt.subplots(2,2,figsize=(13,8.5));fig.patch.set_facecolor('#fafbfa')
metrics=[('equal_view_fps','Average FPS ↑',1,0),('pooled_p95_ms','95th percentile frame time (ms) ↓',1,2),('draws','Draw calls per frame ↓',1,0),('triangles','Submitted triangles per frame (millions) ↓',1e-6,2)]
for ax,(key,title,factor,decimals) in zip(axes.flat,metrics):
 vals=[d[key]*factor for d in data];ax.set_facecolor('#fafbfa');ax.bar(range(len(data)),vals,color=colors[:len(data)],width=.62)
 ax.set_title(title,loc='left',pad=20,fontweight='medium');ax.set_xticks(range(len(data)),labels);ax.set_ylim(0,max(vals)*1.22)
 ax.yaxis.grid(True,color='#e2e7e5',linewidth=.6);ax.set_axisbelow(True)
 for i,v in enumerate(vals):ax.text(i,v+max(vals)*.025,f'{v:,.{decimals}f}',ha='center',va='bottom')
fig.suptitle('Silverstone, Le Mans and Spa rendering',x=.07,ha='left',fontsize=19,fontweight='medium')
fig.text(.07,.915,'Apple M2 Max · Metal · 1280×720 · Fantastic / 8× MSAA · VSync off',fontsize=11,color='#5a696f')
fig.text(.07,.025,'12 fixed cockpit views × 3 passes. Shared car included; driving physics, HUD, mirrors and post effects excluded.\nThese are rendering measurements, not full driving or VR FPS. Triangle counts include shadow passes.',fontsize=9,color='#5a696f')
fig.tight_layout(rect=(.04,.075,.99,.9),h_pad=3,w_pad=3);args.output.parent.mkdir(parents=True,exist_ok=True)
fig.savefig(args.output,dpi=160,facecolor=fig.get_facecolor());fig.savefig(args.output.with_suffix('.svg'),facecolor=fig.get_facecolor())
fig,ax=plt.subplots(figsize=(12,4.8));fig.patch.set_facecolor('#fafbfa');ax.set_facecolor('#fafbfa')
for d,label,color in zip(data,labels,colors):ax.plot([v['view'] for v in d['views']],[v['fps'] for v in d['views']],marker='o',label=label.replace('\n',' / '),color=color)
ax.set_xticks(range(12));ax.set_xlabel('Equally spaced circuit viewpoint (locations differ between circuits)');ax.set_ylabel('FPS');ax.set_ylim(bottom=0);ax.grid(axis='y',color='#e2e7e5',linewidth=.6)
ax.set_title('Performance around each circuit',loc='left',pad=20);ax.legend(frameon=False,loc='upper center',bbox_to_anchor=(.5,-.16),ncol=4)
fig.tight_layout();fig.savefig(args.output.with_name('viewpoint-fps.png'),dpi=160,facecolor=fig.get_facecolor())
