#!/usr/bin/env python3
"""Run explicitly selected tracks serially with owned-process lifetime bounds."""
import argparse, os, plistlib, signal, subprocess, sys
from pathlib import Path

parser=argparse.ArgumentParser()
parser.add_argument('--measure',type=Path,help='Optional client-web scripts/measure.mjs path')
parser.add_argument('--app',type=Path,required=True)
parser.add_argument('--output',type=Path,required=True)
parser.add_argument('--tracks',nargs='+',choices=['silverstone','le-mans','spa','nordschleife'],required=True)
args=parser.parse_args();assert len(args.tracks)==len(set(args.tracks)) and len(args.tracks)<=4
app=args.app.resolve();output=args.output.resolve();output.mkdir(parents=True,exist_ok=True)
exe=app/'Contents/MacOS'/plistlib.loads((app/'Contents/Info.plist').read_bytes())['CFBundleExecutable']
assert exe.is_file()
root=Path(__file__).resolve().parents[2]
for track in args.tracks:
 report=output/(track+'.json');assert not report.exists(),f'Existing report: {report}'
 command=[str(exe),'-track',track,'-trackReport',str(report),'-screen-width','1280','-screen-height','720','-screen-fullscreen','0','-logFile',str(report.with_suffix('.log'))]
 if args.measure:command=['node',str(args.measure.resolve()),'verify','--check',track+'-benchmark','--release','track-performance','--',*command]
 with report.with_suffix('.stdout.log').open('w') as stream:
  process=subprocess.Popen(command,stdout=stream,stderr=subprocess.STDOUT,start_new_session=True)
  try:
   result=process.wait(timeout=330)
   if result:raise subprocess.CalledProcessError(result,command)
  finally:
   if process.poll() is None:
    os.killpg(process.pid,signal.SIGTERM)
    try:process.wait(timeout=2)
    except subprocess.TimeoutExpired:os.killpg(process.pid,signal.SIGKILL);process.wait(timeout=2)
 subprocess.run([sys.executable,str(root/'Tools/TrackPerformance/summarize.py'),str(report)],check=True,cwd=root)
 print('COMPLETED',track,flush=True)
