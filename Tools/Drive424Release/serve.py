#!/usr/bin/env python3
"""Paired local control for the fixed Drive 424 application on Mac and Windows."""
import argparse
import re
import hmac
import hashlib
from http.server import BaseHTTPRequestHandler,ThreadingHTTPServer
import json
import os
import sys
from pathlib import Path
import secrets
import select
import socket
import subprocess
import threading
import time
from urllib.parse import parse_qs,urlsplit
from release_store import ReleaseStore,CHUNK
from native_consent import ORIGINS, command as consent_command
from browser_approval import BrowserApproval, ORIGINS as REMEMBER_ORIGINS, fingerprint
from native_window import foreground
from launcher_version import launcher_id
from content_selection import ContentSelection, MAX_SELECTION
from release_build import build_number
from driver_appearance import appearance_arguments, validate_appearance, MAX_APPEARANCE
from launcher_update import LauncherUpdate
from reference_store import ReferenceStore
from pair_session import PairHandoff, ReplayHandoff, validate_pair, validate_replay
from setup_mailbox import SetupMailbox
from game_radio import GameRadio
from diagnostic_upload import DiagnosticUpload
MAX_REFERENCE=16*1024*1024+8192
from lap_store import LapStore, account_uid, competition_definition
from lap_package import LapValidationError, recording as lap_recording, package as lap_package


class Connection(ThreadingHTTPServer):
    daemon_threads=True
    allow_reuse_address=True
    def __init__(self,root,*,data=None,confirm=None,port=42485):
        self.root=Path(root)
        self.platform='windows' if sys.platform=='win32' else 'macos'
        default_data=Path(os.environ['LOCALAPPDATA'])/'PERRINN/Drive424' if self.platform=='windows' else Path.home()/'Library/Application Support/PERRINN/Drive424'
        self.store=ReleaseStore(self.root/('release-windows.json' if self.platform=='windows' else 'release.json'),data or default_data)
        self.stores={'nordschleife':self.store}
        for track in ('silverstone','le-mans','spa-francorchamps'):
            fallback=self.root/('release-'+track+('-windows' if self.platform=='windows' else '')+'.json')
            if fallback.is_file():self.stores[track]=ReleaseStore(fallback,data or default_data)
        for track,store in self.stores.items():
            if store.config['platform']!=self.platform or store.config['track']!=track:raise ValueError('Release does not match this computer or circuit.')
        self.updater=LauncherUpdate(self.root,data=self.store.root)
        self.content_selection=ContentSelection(self.store.root,self.platform,self.updater.key)
        restored=self.content_selection.restore()
        if restored:
            self.stores=restored;self.store=restored['nordschleife']
        self.references={}
        self.laps=LapStore()
        self.lap_lock=threading.Lock()
        self.active_track=None
        self.recording_drive=None
        self.setup_mailbox=None
        self.game_radio=None
        self.diagnostic_upload=None
        self.diagnostics_api=False
        self.radio_lock=threading.Lock();self.radio_wait_lock=threading.Lock()
        self.active_store=self.store
        self.player=self.root.parent/'Base/Drive424.exe' if self.platform=='windows' else self.root.parent.parent/'Builds/Drive424/Nordschleife/Player/Drive424.app/Contents/MacOS/Drive424'
        shared=self.root.parent.parent/'Builds/Drive424/Base/Player/Drive424.app/Contents/MacOS/Drive424'
        if self.platform=='macos' and shared.is_file():self.player=shared
        packaged=self.root.parent/'Base/Drive424.app/Contents/MacOS/Drive424'
        if self.platform=='macos' and packaged.is_file():self.player=packaged
        marker=(self.player.parent if self.platform=='windows' else self.player.parents[3])/'content-api.json'
        self.reference_benchmark_api=False
        try:
            base=json.loads(marker.read_text());self.appearance_api=base.get('driverAppearanceApi')==1;self.reference_api=base.get('referenceApi')==1
            self.reference_fallback_api=base.get('referenceFallbackApi')==1
            self.reference_benchmark_api=base.get('referenceBenchmarkApi')==1
            self.recording_session_api=base.get('recordingSessionApi')==2
            self.diagnostics_api=base.get('diagnosticsApi')==1
        except (OSError,ValueError):self.appearance_api=False;self.reference_api=False;self.reference_fallback_api=False;self.recording_session_api=False
        self.session_recovery_api=locals().get('base',{}).get('sessionRecoveryApi')==1
        self.session_api=locals().get('base',{}).get('liveSessionApi')==1
        self.pair_api=locals().get('base',{}).get('pairSessionApi')==1
        self.recording_replay_api=locals().get('base',{}).get('recordingReplayApi')==1
        self.car_setup_api=locals().get('base',{}).get('carSetupApi',0)
        if type(self.car_setup_api) is not int or self.car_setup_api not in (1,2,3,4,5,6,7,8):self.car_setup_api=0
        self.setup_menu_api=locals().get('base',{}).get('carSetupMenuApi')==1
        self.game_radio_api=locals().get('base',{}).get('gameRadioApi')==1
        self.pair_appearance_api=self.pair_api and locals().get('base',{}).get('pairAppearanceApi')==1
        self.reference_loaded=None
        try:self.launcher_id=launcher_id(self.root,self.platform,marker)
        except (OSError,ValueError):self.launcher_id=None
        self.process_watch=None;self.drive_expires_at=0;self.lap_watch=None
        self.process_lock=threading.Lock()
        self.defaults_lock=threading.Lock();self.setup_lock=threading.Lock();self.lock=threading.Lock();self.closing=threading.Event()
        self.token=None;self.origin=None;self.expires=0;self.approvals=[];self.app=None;self.pending=None;self.get_slots=threading.BoundedSemaphore(2);self.base_stamp=None
        self.browser_approval=BrowserApproval(self.store.root)
        self.approved_browser=None
        self.goodwood_owner=None
        self.manual_update_approved=False
        self.installer_secret=None
        self.confirm=confirm or self.native_confirm
        super().__init__(('127.0.0.1',port),Handler)

    def server_bind(self):
        if os.name=='nt':
            # Windows SO_REUSEADDR permits competing binds; keep one trusted connection.
            self.allow_reuse_address=False
            self.socket.setsockopt(socket.SOL_SOCKET,socket.SO_EXCLUSIVEADDRUSE,1)
        super().server_bind()

    def server_close(self):
        if self.diagnostic_upload:self.diagnostic_upload.close()
        if self.game_radio:self.game_radio.close()
        super().server_close()

    def native_confirm(self,handler,origin,remember_browser=False):
        args=consent_command(origin,simulation='drive424' if len(self.stores)>1 else 'nordschleife',
                             launcher_update=self.updater.available or remember_browser,remember_browser=remember_browser)
        process=subprocess.Popen(args,stdout=subprocess.PIPE,stderr=subprocess.PIPE)
        self.pending=process
        try:
            self.wait(handler,process,40)
            output,_=process.communicate(timeout=2)
            if process.returncode != 0:return False
            if remember_browser and output.strip()==b'remembered':return 'remembered'
            return output.strip()==b'approved'
        finally:self.stop(process);self.pending=None

    def approve(self,handler,origin,body):
        digest = None
        if body:
            if set(body) != {'browserKey'} or not self.can_remember(origin):
                raise ValueError('Invalid approval request.')
            digest = fingerprint(origin,body['browserKey'])
        remembered = digest is not None and self.browser_approval.accepts(digest)
        if not remembered:
            now = time.monotonic()
            self.approvals = [stamp for stamp in self.approvals if now-stamp < 60]
            if len(self.approvals) >= 3:return 429,'Wait a minute before connecting again.'
            self.approvals.append(now)
            decision = self.confirm(handler,origin,True) if digest is not None else self.confirm(handler,origin)
            if not decision or handler.cancelled():return 403,'Connection was not approved.'
            if decision == 'remembered' and digest is not None:
                self.browser_approval.remember(digest)
                remembered = True
        self.updater.cancel()
        if self.game_radio:self.game_radio.disable()
        self.goodwood_owner=None
        if not self.running():self.stores.pop('goodwood',None)
        self.laps.cache_key = None
        for reference in self.references.values():reference.selected = False
        self.approved_browser = digest if remembered else None
        self.manual_update_approved = digest is None
        self.process_watch = None
        self.lap_watch = None
        self.origin = origin
        self.expires = time.monotonic() + 1200
        self.token = secrets.token_urlsafe(32)
        return 200,None

    def can_remember(self,origin):
        return self.platform in ('windows', 'macos') and origin in REMEMBER_ORIGINS

    def running(self):return self.app is not None and self.app.poll() is None

    def issue_process_watch(self):
        now = int(time.time()*1000)
        if self.drive_expires_at > now and self.process_watch is None:
            self.process_watch = {'version': 1, 'token': secrets.token_urlsafe(32),
                'origin': self.origin, 'expiresAt': self.drive_expires_at,
                'until': time.monotonic() + (self.drive_expires_at-now)/1000}

    def accepts_process_watch(self, origin, authorization):
        watch = self.process_watch
        return (watch is not None and watch['origin'] == origin and time.monotonic() < watch['until']
                and int(time.time()*1000) < watch['expiresAt']
                and hmac.compare_digest(authorization, 'Bearer '+watch['token']))

    def process_status(self):
        # The owned process is independent of content verification and recording I/O.
        app = self.app
        running = app is not None and app.poll() is None
        result = {'version': 1, 'platform': self.platform,
                  'runningTrack': (self.active_track or 'nordschleife') if running else None}
        self.issue_process_watch()
        mailbox=getattr(self,'setup_mailbox',None)
        if running and mailbox:
            try:result['setupSavePending']=mailbox.read() is not None
            except (OSError,ValueError,TypeError,KeyError):result['setupSavePending']=False
        if self.process_watch is not None and int(time.time()*1000) < self.process_watch['expiresAt']:
            result['processWatch'] = {key:self.process_watch[key] for key in ('version','token','expiresAt')}
        return result
    def issue_lap_watch(self, owner):
        drive = self.recording_drive
        if not drive or owner != drive['accountUid']:return None
        if not self.lap_watch:
            if not self.running():return None
            self.lap_watch = dict(version=1, token=secrets.token_urlsafe(32), origin=self.origin,
                accountUid=owner, sessionId=drive['sessionId'], releaseId=drive['releaseId'],
                trackId=drive['trackId'], process=self.app, lastRunning=time.monotonic(), checked=0, result=None)
        return {key:self.lap_watch[key] for key in ('version','token','accountUid','sessionId','releaseId','trackId')}

    def accepts_lap_watch(self, origin, authorization):
        watch, drive = self.lap_watch, self.recording_drive
        if (not watch or not drive or watch['origin'] != origin
                or (watch['process'] is not self.app and not (self.app is None and watch['process'].poll() is not None))
                or any(watch[key] != drive[key] for key in ('accountUid','sessionId','releaseId','trackId'))
                or not hmac.compare_digest(authorization, 'Bearer '+watch['token'])):return False
        if self.running():
            watch['lastRunning'] = time.monotonic()
            return True
        return time.monotonic() < watch['lastRunning'] + 1200

    def live_laps(self, body, cancelled):
        watch = self.lap_watch
        if not watch or body != {'accountUid':watch['accountUid'], 'sessionId':watch['sessionId']}:
            raise ValueError('Invalid live lap request.')
        running = self.running()
        result = dict(version=1, runningTrack=watch['trackId'] if running else None)
        # Reuse bounded discovery; unchanged directory stamps never reread metadata.
        # Even a caller ignoring the website cadence cannot force repeated scans.
        if watch['result'] is None or time.monotonic() >= watch['checked'] + 5 or not running:
            competition = self.recording_drive['competition']['id']
            history = self.laps.history(watch['accountUid'], {watch['trackId']:competition}, cancelled,
                drive=(watch['sessionId'],watch['trackId'],watch['releaseId']))
            watch['result'] = dict(complete=history['complete'],
                drive={'sessionId':watch['sessionId'], 'releaseId':watch['releaseId'], 'lap':history['driveBest']}
                    if history.get('driveBest') else None)
            watch['checked'] = time.monotonic()
        return dict(result, **watch['result'])

    def base_compatible(self,track='nordschleife',store=None):
        if (store or self.selected(track)).schema == 1:return True
        marker=(self.player.parent if self.platform=='windows' else self.player.parents[3])/'content-api.json'
        assembly=self.player.parent/'Drive424_Data/Managed/Assembly-CSharp.dll' if self.platform=='windows' else self.player.parents[1]/'Resources/Data/Managed/Assembly-CSharp.dll'
        try:
            if marker.stat().st_size>1024:return False
            data=json.loads(marker.read_text())
            if data.get('contentApi')!=2 or data.get('settingsSchema')!=1:return False
            if track!='nordschleife' and (not isinstance(data.get('tracks'),list) or track not in data['tracks']):return False
            stat=assembly.stat();stamp=(stat.st_size,stat.st_mtime_ns,stat.st_ctime_ns,data.get('assemblySha256'))
            if self.base_stamp==stamp:return True
            with assembly.open('rb') as source:digest=self.store.hash(source)
            if digest!=data.get('assemblySha256'):return False
            self.base_stamp=stamp;return True
        except (OSError,ValueError):return False

    def selected(self,track):
        if not isinstance(track,str) or track not in self.stores:raise ValueError('Unknown circuit.')
        return self.stores[track]

    def status(self,track='nordschleife',owner=None,cancelled=lambda:False,lap_history=False,finished_drive_id=None):
        result=self.selected(track).status()
        result['baseCompatible']=self.base_compatible(track)
        result['runningTrack']=self.active_track if self.running() else None
        if self.running() and (self.active_track or 'nordschleife')==track:result['state']='running'
        if result.get('state')=='running' and self.reference_loaded is not None:result['referenceState']=self.reference_loaded
        if owner is not None and (not lap_history or result['runningTrack'] is None):
            competitions={name:competition_definition(store.config['competition'],name)['id'] for name,store in self.stores.items() if 'competition' in store.config}
            if lap_history:
                drive = self.recording_drive
                match = (drive is not None and owner == drive['accountUid'] and finished_drive_id == drive['sessionId']
                         and drive['trackId'] in competitions and competitions[drive['trackId']] == drive['competition']['id']
                         and self.stores[drive['trackId']].config['id'] == drive['releaseId'])
                scope = (drive['sessionId'], drive['trackId'], drive['releaseId']) if match else None
                history = self.laps.history(owner, competitions, cancelled, drive=scope)
                result['lapHistory'] = {key: value for key, value in history.items() if key != 'driveBest'}
                if finished_drive_id:
                    best = history.get('driveBest')
                    result['finishedDrive'] = {'sessionId': scope[0], 'releaseId': scope[2], 'lap': best} if best else None
            else:result['lapDiscovery']=self.laps.today(owner,competitions,cancelled)
        return result

    @staticmethod
    def stop(process):
        if process and process.poll() is None:
            process.terminate()
            try:process.wait(timeout=3)
            except subprocess.TimeoutExpired:process.kill();process.wait(timeout=3)

    def stop_simulation(self,track='nordschleife'):
        # The browser never supplies a PID, path or process name.
        if self.running() and (self.active_track or 'nordschleife')!=track:raise ValueError('Another circuit is running.')
        app=self.app
        self.stop(app)
        if self.game_radio:self.game_radio.close();self.game_radio=None
        self.app=None
        self.active_track=None
        self.reference_loaded=None
        return self.status(track)

    def wait(self,handler,process,seconds,until=None):
        deadline=time.monotonic()+seconds
        while process.poll() is None and not (until and until.exists()):
            if self.closing.is_set() or time.monotonic()>=deadline:raise TimeoutError('The simulation did not open in time. Try again.')
            readable,_,_=select.select([handler.connection],[],[],.1)
            if readable:
                if not handler.connection.recv(1,socket.MSG_PEEK):raise OSError('Cancelled.')
                raise ValueError('Unexpected connection data.')

    def launch(self,handler,track='nordschleife',owner=None,appearance=None,pair=None,replay_access=None,diagnostics=None):
        store=self.selected(track)
        if track == 'goodwood' and (owner is None or owner != self.goodwood_owner or pair is not None):
            raise ValueError('Goodwood is available only to its preview account.')
        if pair is not None:
            if not getattr(self,'pair_api',False):raise ValueError('Update Drive 424 for paired driving.')
            validate_pair(pair,owner,track)
            if pair['protocol']=='D4S1' and not getattr(self,'session_api',False):
                raise ValueError('Update Drive 424 for live sessions.')
            if pair.get('recovery') is not None and not self.session_recovery_api:
                raise ValueError('Update Drive 424 for automatic session recovery.')
        if appearance is not None:
            if not self.appearance_api:raise ValueError('Update Drive 424 to use driver appearance.')
            validate_appearance(appearance,owner)
            if ('carSetup' in appearance and getattr(self,'car_setup_api',0)<2
                    and any(appearance['carSetup'].get(k,d)!=d for k,d in [('tcSlipTarget',10),('tcStrength',100)])):
                raise ValueError('Update Drive 424 before applying traction control settings.')
            if ('carSetup' in appearance and getattr(self,'car_setup_api',0)<3
                    and any(appearance['carSetup'].get(k,d)!=d for k,d in [('brakingSlipTarget',10),('brakingStrength',100)])):
                raise ValueError('Update Drive 424 before applying braking slip control settings.')
            if appearance.get('carSetup',{}).get('defaults') is not None and getattr(self,'car_setup_api',0)<8:
                raise ValueError('Update the base for PERRINN defaults.')
            if ('carSetup' in appearance and getattr(self,'car_setup_api',0)<8
                    and any(appearance['carSetup'].get(k,d)!=d for k,d in [('flapPreload',456),('flapStiffness',.01),('flapDeflectionLimit',7)])):
                raise ValueError('Update Drive 424 before applying flap settings.')
            if ('carSetup' in appearance and getattr(self,'car_setup_api',0)<7
                    and any(appearance['carSetup'].get(k,d)!=d for k,d in
                            [('travelFront',65),('travelRear',90),('springFront',230),('springRear',200),
                             ('bumpStopFront',40),('bumpStopRear',40),('bumpRateFront',2),('bumpRateRear',2)])):
                raise ValueError('Update Drive 424 before applying suspension settings.')
            if 'carSetup' in appearance and not getattr(self,'car_setup_api',False):
                raise ValueError('Update Drive 424 to apply car setups.')
            if ('carSetup' in appearance and getattr(self,'car_setup_api',0)<5
                    and any(appearance['carSetup'].get(k,d)!=d for k,d in [('pushrodFront',40),('pushrodRear',55)])):
                raise ValueError('Update Drive 424 before applying pushrod shims.')
            if ('carSetup' in appearance and getattr(self,'car_setup_api',0)<4
                    and appearance['carSetup'].get('simulationVolume',100)!=100):
                raise ValueError('Update Drive 424 before applying simulation volume.')
        if self.running():raise ValueError('Close the simulation before changing it.')
        self.reference_loaded=None
        state=self.status(track)
        if state['state']!='ready':return state
        if not self.base_compatible(track):raise ValueError('A compatible base application is required.')
        if not self.player.is_file():raise ValueError('The Drive 424 base application is not installed.')
        self.recording_drive=None;self.lap_watch=None
        result=store.root/('opened.json' if track=='nordschleife' else 'opened-'+track+'.json');result.unlink(missing_ok=True)
        catalog=store.content/'v1/catalog.json'
        expected=store.config['files']['v1/catalog.json']['sha256']
        settings=store.settings()
        settings_arguments=['-drive424BuildNumber',str(build_number(self.stores,self.launcher_id,track))]
        if settings is not None:
            settings_path=store.content/store.config['settingsFile']
            settings_hash=store.config['files'][store.config['settingsFile']]['sha256']
            settings_arguments+=['-drive424Settings',str(settings_path),'-drive424SettingsSha256',settings_hash,'-drive424ReleaseVersion',str(store.config['version'])]
        reference_arguments=[]
        if 'competition' in store.config:
            if not self.reference_api:raise ValueError('Update the base application for compatible references.')
            reference=self.references.setdefault(track,ReferenceStore(store))
            reference_arguments=reference.launch_arguments()
        session_arguments=[]
        context=None
        # Unity verifies driver appearance against the account in this session.
        if owner is not None:
            if not self.recording_session_api:
                raise ValueError('Update the Drive 424 base application to record this circuit.')
            context=LapStore.session(store.config,owner)
            session_path=store.root/'recording-session.json'
            session_bytes=json.dumps(context,separators=(',',':')).encode()
            if len(session_bytes)>16384:raise ValueError('Recording session exceeds its limit.')
            temporary=session_path.with_suffix('.tmp');temporary.write_bytes(session_bytes);temporary.replace(session_path)
            session_arguments=['-drive424Session',str(session_path),'-drive424SessionSha256',hashlib.sha256(session_bytes).hexdigest()]
        presentation_arguments=[]
        handoff=None
        replay_handoff=None
        if replay_access is not None:
            if not getattr(self,'recording_replay_api',False):raise ValueError('Update Drive 424 for replay.')
            validate_replay(replay_access,owner,track)
        try:
            if pair is not None:handoff=PairHandoff(pair,owner,track)
            if replay_access is not None:replay_handoff=ReplayHandoff(replay_access,owner,track)
            player_environment=dict(os.environ)
            if self.game_radio:self.game_radio.close()
            self.game_radio=GameRadio(owner) if owner and self.game_radio_api else None
            if self.game_radio:player_environment.update(self.game_radio.environment())
            if handoff:player_environment.update(handoff.environment())
            if replay_handoff:player_environment.update(replay_handoff.environment())
            presentation_arguments=appearance_arguments(store.root,appearance,owner)
            self.setup_mailbox=SetupMailbox(store.root,owner) if owner and appearance is not None and self.setup_menu_api else None
            setup_menu_arguments=self.setup_mailbox.arguments if self.setup_mailbox else []
            if self.diagnostic_upload:self.diagnostic_upload.close()
            self.diagnostic_upload=None
            diagnostic_arguments=[]
            if diagnostics is not None and self.diagnostics_api:
                try:
                    self.diagnostic_upload=DiagnosticUpload(store.root,diagnostics,owner,self.platform,track,build_number(self.stores,self.launcher_id,track))
                    diagnostic_arguments=self.diagnostic_upload.arguments
                except (ValueError,OSError,TypeError):pass  # Diagnostics never blocks an authorised drive.
            with (store.root/'player-output.log').open('wb') as output:
                self.app=subprocess.Popen([str(self.player),'-drive424Catalog',str(catalog),'-drive424CatalogSha256',expected,
                    '-drive424Track',track,*settings_arguments,*session_arguments,*reference_arguments,*presentation_arguments,*setup_menu_arguments,*diagnostic_arguments,'-drive424DataPath',str(store.root/'Player'),'-drive424Result',str(result),'-logFile',str(store.root/'player.log')],stdout=output,stderr=subprocess.STDOUT,env=player_environment)
            if self.diagnostic_upload:self.diagnostic_upload.start(self.app)
            self.active_track=track;self.active_store=store
            self.drive_expires_at=min(int(time.time()*1000)+28800000,pair['expiresAt'] if pair else int(time.time()*1000)+28800000)
            self.process_watch=None;self.issue_process_watch()
            self.pending=self.app
            self.wait(handler,self.app,180,until=result)
            if not result.exists():raise ValueError('The circuit could not be opened. Try again.')
            opened=json.loads(result.read_text())
            if presentation_arguments and opened.get('driverAppearanceHash')!=presentation_arguments[-1]:raise ValueError('The player did not apply the selected driver appearance.')
            if not opened.get('success'):raise ValueError('The circuit could not be opened. Try again.')
            if handoff and (not handoff.delivered or opened.get('pairSessionId')!=pair['sessionId']):raise ValueError('The player did not accept the driving session.')
            if track!='nordschleife' and (opened.get('scene')!={'silverstone':'424 Silverstone Scene','le-mans':'424 Le Mans Scene','spa-francorchamps':'424 Spa Scene','goodwood':'424 Goodwood Scene'}[track] or opened.get('track')!=track):raise ValueError('The selected circuit did not initialize.')
            if settings is not None and (opened.get('contentApi')!=2 or opened.get('settingsVersion')!=settings['settingsVersion'] or opened.get('version')!=store.config['version'] or abs(opened.get('reverseGearLimiter',-1)-settings['reverseGearLimiter'])>0.000001):
                raise ValueError('The base did not apply the required car settings.')
            if self.reference_fallback_api:
                self.reference_loaded={'loaded':opened.get('referenceLoaded') is True,'sha256':opened.get('referenceHash')}
        except Exception:self.stop(self.app);raise
        finally:
            if handoff:handoff.close()
            if replay_handoff:replay_handoff.close()
            self.pending=None
            if presentation_arguments:(store.root/'driver-appearance.json').unlink(missing_ok=True)
        self.recording_drive=context if context and context['competition'] else None
        foreground(self.player,self.app.pid)
        status=self.status(track)
        status['processWatch']=self.process_status().get('processWatch')
        if self.recording_drive and status['state']=='running':
            status['recordingSessionId']=context['sessionId']
            status['lapWatch']=self.issue_lap_watch(owner)
        return status


class Handler(BaseHTTPRequestHandler):
    def cancelled(self):
        try:
            readable,_,_=select.select([self.connection],[],[],0)
            return bool(readable and not self.connection.recv(1,socket.MSG_PEEK))
        except OSError:return True
    def log_message(self,*_args):pass
    def respond(self,status,result,origin=None):
        data=json.dumps(result).encode()
        try:
            self.send_response(status)
            if origin:self.send_header('Access-Control-Allow-Origin',origin);self.send_header('Vary','Origin')
            self.send_header('Cache-Control','no-store');self.send_header('Content-Type','application/json');self.send_header('Content-Length',str(len(data)))
            self.end_headers();self.wfile.write(data)
        except (BrokenPipeError,ConnectionResetError):pass

    def do_POST(self):
        server=self.server;origin=self.headers.get('Origin','')
        if self.headers.get('Host')!='127.0.0.1:'+str(server.server_address[1]) or origin not in ORIGINS:return self.respond(403,{'error':'Connection not allowed.'})
        if self.command=='OPTIONS':
            self.send_response(204);self.send_header('Access-Control-Allow-Origin',origin);self.send_header('Vary','Origin')
            self.send_header('Access-Control-Allow-Methods','POST, OPTIONS');self.send_header('Access-Control-Allow-Headers','Content-Type, Authorization')
            self.send_header('Access-Control-Allow-Private-Network','true')
            if server.launcher_id:self.send_header('X-Drive424-Version',server.launcher_id)
            self.send_header('Access-Control-Expose-Headers','X-Drive424-Version, X-Drive424-Updater, X-Drive424-Remember-Browser')
            if server.can_remember(origin):self.send_header('X-Drive424-Remember-Browser','1')
            if server.updater.available:self.send_header('X-Drive424-Updater','1')
            if server.installer_secret and origin == 'https://www.perrinn.com':
                self.send_header('X-Drive424-Mac-Installer','1')
            self.send_header('Cache-Control','no-store');self.end_headers();return
        url=urlsplit(self.path)
        if url.path not in ('/api/releases','/api/approve','/api/status','/api/process','/api/drive-laps','/api/action','/api/content','/api/launcher','/api/launcher-content','/api/laps','/api/lap-package','/api/reference','/api/setup','/api/setup-defaults','/api/radio','/api/radio-wait'):return self.respond(404,{'error':'Unknown operation.'},origin)
        operation_lock=server.defaults_lock if url.path=='/api/setup-defaults' else server.radio_wait_lock if url.path=='/api/radio-wait' else server.radio_lock if url.path=='/api/radio' else server.setup_lock if url.path=='/api/setup' else server.process_lock if url.path=='/api/process' else server.lap_lock if url.path in ('/api/laps','/api/lap-package','/api/drive-laps') else server.lock
        if not operation_lock.acquire(blocking=False):return self.respond(409,{'error':'Wait for the current operation to finish.'},origin)
        try:
            if server.closing.is_set():return self.respond(409,{'error':'The launcher is updating.'},origin)
            self.connection.settimeout(20)
            local_installer = (url.path == '/api/action' and origin == 'https://www.perrinn.com'
                               and server.installer_secret is not None
                               and hmac.compare_digest(self.headers.get('Authorization',''), 'Bearer '+server.installer_secret))
            if url.path!='/api/approve' and not local_installer:
                lap_watching = url.path in ('/api/drive-laps','/api/laps','/api/lap-package') and server.accepts_lap_watch(origin,self.headers.get('Authorization',''))
                watching = url.path == '/api/process' and server.accepts_process_watch(origin,self.headers.get('Authorization',''))
                if not watching and not lap_watching and (not server.token or server.origin!=origin or time.monotonic()>=server.expires or not hmac.compare_digest(self.headers.get('Authorization',''),'Bearer '+server.token)):
                    return self.respond(401,{'error':'Connect to approve this computer again.'},origin)
                if server.approved_browser and not server.browser_approval.accepts(server.approved_browser):
                    return self.respond(401,{'error':'Connect to approve this computer again.'},origin)
            length=int(self.headers.get('Content-Length','0'))
            if self.headers.get('Transfer-Encoding') or not 0<length<=(MAX_REFERENCE if url.path=='/api/reference' and self.headers.get('Content-Type')=='application/octet-stream' else CHUNK if url.path in ('/api/content','/api/launcher-content') else MAX_SELECTION if url.path=='/api/releases' else MAX_APPEARANCE+1024 if url.path=='/api/action' else 2048 if url.path=='/api/launcher' else 8192 if url.path=='/api/setup-defaults' else 512):raise ValueError('Invalid request size.')
            if url.path=='/api/reference' and self.headers.get('Content-Type')=='application/octet-stream':
                if server.running():raise ValueError('Close the simulation before changing its reference.')
                query=parse_qs(url.query,strict_parsing=True)
                if set(query)!={'track','sha256'} or any(len(values)!=1 for values in query.values()):raise ValueError('Invalid reference request.')
                track=query.get('track',['nordschleife'])[0]
                store=server.selected(track)
                expected=query.get('sha256',[''])[0]
                if not re.fullmatch('[a-f0-9]{64}',expected):raise ValueError('Invalid reference hash.')
                token=server.token;parts=[];remaining=length;deadline=time.monotonic()+30
                while remaining:
                    if time.monotonic()>=deadline:raise TimeoutError('Reference transfer expired.')
                    part=self.rfile.read(min(65536,remaining))
                    if not part:raise OSError('Incomplete reference transfer.')
                    parts.append(part);remaining-=len(part)
                data=b''.join(parts)
                if len(data)!=length or self.cancelled() or server.token!=token or time.monotonic()>=server.expires:raise OSError('Reference transfer cancelled.')
                if data[:8]==b'D424BEN1' and not server.reference_benchmark_api:raise ValueError('Update the base for timing benchmarks.')
                if data[:8]==b'D424SRC1' and not server.reference_fallback_api:raise ValueError('Update the base for older references.')
                reference=server.references.setdefault(track,ReferenceStore(store));digest=reference.save(data,expected)
                return self.respond(200,{'reference':True,'referenceHash':digest},origin)
            if url.path=='/api/launcher-content':
                if server.running():raise ValueError('Close the simulation before updating.')
                if self.headers.get('Content-Type')!='application/octet-stream':raise ValueError('Binary setup required.')
                args=parse_qs(url.query,strict_parsing=True)
                if set(args)!={'offset'} or len(args['offset'])!=1:raise ValueError('Invalid setup chunk.')
                data=self.rfile.read(length)
                if len(data)!=length:raise ValueError('Incomplete setup chunk.')
                result=server.updater.receive(int(args['offset'][0]),data)
            elif url.path=='/api/content':
                if server.running():raise ValueError('Close the simulation before changing its files.')
                if self.headers.get('Content-Type')!='application/octet-stream':raise ValueError('Binary circuit content required.')
                args=parse_qs(url.query,strict_parsing=True)
                if set(args) not in ({'file','offset'},{'file','offset','track'}) or any(len(values)!=1 for values in args.values()):raise ValueError('Invalid chunk request.')
                index=int(args['file'][0]);offset=int(args['offset'][0])
                data=self.rfile.read(length)
                if len(data)!=length:raise ValueError('Incomplete chunk.')
                result=server.selected(args.get('track',['nordschleife'])[0]).receive(index,offset,data)
            else:
                if url.query or self.headers.get('Content-Type')!='application/json':raise ValueError('JSON required.')
                body=json.loads(self.rfile.read(length))
                if not isinstance(body,dict):raise ValueError('Invalid request.')
                if local_installer and body != {'action':'prepare-update'}:
                    return self.respond(403,{'error':'The installer can only prepare the update.'},origin)
                if url.path=='/api/approve':
                    status,error=server.approve(self,origin,body)
                    if error:return self.respond(status,{'error':error},origin)
                    result={'token':server.token,'platform':server.platform,'releaseId':server.store.config['id'],'contentProtocol':1 if server.updater.available else 0,'launcherProtocol':2,'processStatusProtocol':1,'sessionRecoveryProtocol':1 if server.session_api and server.session_recovery_api else 0,'lapProtocol':1,'lapPostingProtocol':1,'lapHistoryProtocol':1,'lapAutoPostProtocol':1,'liveLapPostingProtocol':1,'gameRadioProtocol':1 if server.game_radio_api else 0,'diagnosticUploadProtocol':1 if server.diagnostics_api else 0,'setupMenuProtocol':1 if server.setup_menu_api and server.car_setup_api else 0,'carSetupProtocol':server.car_setup_api if server.car_setup_api and server.appearance_api and server.recording_session_api else 0,'appearanceProtocol':1 if server.appearance_api and server.recording_session_api else 0,'recordingReplayProtocol':1 if getattr(server,'recording_replay_api',False) else 0,'pairProtocol':1 if server.pair_api else 0,'sessionProtocol':1 if server.session_api else 0,'autopilotPermissionProtocol':1 if server.session_api or server.pair_api else 0,'trafficIdentityProtocol':1 if server.pair_api else 0,'pairAppearanceProtocol':1 if server.pair_appearance_api else 0,'referenceProtocol':1 if server.reference_api else 0,'referenceFallbackProtocol':1 if server.reference_fallback_api else 0,'referenceBenchmarkProtocol':1 if server.reference_benchmark_api else 0,
                        'releases':{track:store.config['id'] for track,store in server.stores.items()}}
                elif url.path in ('/api/radio','/api/radio-wait'):
                    radio=server.game_radio
                    if not server.running() or not radio or body.get('accountUid')!=radio.owner:raise ValueError('Game radio unavailable.')
                    if url.path=='/api/radio' and body=={'op':'enable','accountUid':radio.owner}:
                        result=radio.enable()
                    elif url.path=='/api/radio' and body.get('op')=='disable' and set(body) in ({'op','accountUid'},{'op','accountUid','session'}):
                        if 'session' not in body or body['session']==radio.session:radio.disable()
                        result={'disabled':True}
                    elif url.path=='/api/radio-wait' and body.get('op')=='wait' and set(body)=={'op','accountUid','session'} and isinstance(body['session'],str):
                        token=server.token
                        result=radio.wait(body['session'],lambda:server.running() and server.game_radio is radio and server.token==token and time.monotonic()<server.expires and not server.closing.is_set(),self.cancelled)
                    else:raise ValueError('Invalid game radio operation.')
                elif url.path=='/api/setup-defaults':
                    mailbox=server.setup_mailbox
                    if (not server.running() or not mailbox or server.car_setup_api<8
                            or set(body)!={'accountUid','defaults'} or body['accountUid']!=mailbox.owner):
                        raise ValueError('PERRINN defaults connection unavailable.')
                    mailbox.defaults(body['defaults']);result={'updated':True}
                elif url.path=='/api/setup':
                    mailbox=server.setup_mailbox
                    if not server.running() or not mailbox or body.get('accountUid')!=mailbox.owner:raise ValueError('Setup connection unavailable.')
                    if body=={'op':'wait','accountUid':mailbox.owner}:
                        token=server.token
                        result=mailbox.wait(self.cancelled,server.running,lambda:server.token==token and time.monotonic()<server.expires and not server.closing.is_set())
                    elif body=={'op':'read','accountUid':mailbox.owner}:result={'request':mailbox.read()}
                    elif body.get('op')=='ack':mailbox.acknowledge(body);result={'acknowledged':True}
                    else:raise ValueError('Invalid setup operation.')
                elif url.path=='/api/releases':
                    if server.running() or server.updater.expected is not None or set(body)-{'manifests','accountUid'}:raise ValueError('Close the simulation before selecting content.')
                    stores,selected=server.content_selection.validate(body['manifests'])
                    preview_owner=account_uid(body['accountUid']) if 'accountUid' in body else None
                    if ('goodwood' in stores) != (preview_owner is not None):raise ValueError('Goodwood requires an approved account.')
                    for track,store in stores.items():
                        if not server.base_compatible(track,store):raise ValueError('A compatible base application is required.')
                        if 'competition' in store.config and not server.reference_api:raise ValueError('Update the base for compatible references.')
                    server.content_selection.save(selected)
                    server.goodwood_owner=preview_owner
                    server.stores=stores;server.store=stores['nordschleife'];server.active_store=server.store;server.references={}
                    result={'releases':{track:store.config['id'] for track,store in stores.items()}}
                elif url.path=='/api/reference':
                    if server.running() or set(body)!={'action','track'} or body['action'] not in ('cache','clear'):raise ValueError('Invalid reference selection.')
                    track=body['track'];store=server.selected(track)
                    reference=server.references.setdefault(track,ReferenceStore(store))
                    if body['action']=='clear':reference.clear()
                    else:reference.select_cache()
                    result=reference.selection()
                elif url.path=='/api/launcher':
                    if not server.updater.available or server.running():raise ValueError('Close the simulation before updating.')
                    if body.get('action')=='begin':result=server.updater.begin(body)
                    elif body=={'action':'cancel'}:server.updater.cancel();result={'cancelled':True}
                    elif body=={'action':'install'}:
                        result=server.updater.install()
                        server.closing.set();server.token=None
                        self.respond(200,result,origin)
                        threading.Thread(target=server.shutdown,daemon=True).start()
                        return
                    else:raise ValueError('Unknown launcher operation.')
                elif url.path in ('/api/laps','/api/lap-package','/api/reference','/api/setup','/api/setup-defaults','/api/radio','/api/radio-wait'):
                    fields = {'accountUid','lapId','competitionId'}
                    if set(body) not in (fields, fields | {'recordedLocalDate'}) or ('recordedLocalDate' in body and not isinstance(body['recordedLocalDate'],str)):
                        raise ValueError('Invalid lap request.')
                    day=body.get('recordedLocalDate')
                    if day is None and url.path != '/api/reference':day=server.laps.days()[0]
                    competitions={name:store.config['competition']['id'] for name,store in server.stores.items() if 'competition' in store.config}
                    metadata,_=lap_recording(server.laps,body['accountUid'],body['lapId'],body['competitionId'],competitions,day)
                    if lap_watching and any(metadata.get(key) != server.lap_watch[key] for key in ('accountUid','sessionId','releaseId','trackId')):
                        return self.respond(403,{'error':'This recording does not belong to the approved drive.'},origin)
                    if url.path=='/api/laps':
                        result={'recording':metadata}
                    else:
                        token=server.token
                        cancelled=lambda:self.cancelled() or server.closing.is_set() or (not server.accepts_lap_watch(origin,self.headers.get('Authorization','')) if lap_watching else server.token!=token or time.monotonic()>=server.expires)
                        data=lap_package(server.laps,body['accountUid'],body['lapId'],body['competitionId'],competitions,day=day,cancelled=cancelled)
                        self.send_response(200);self.send_header('Access-Control-Allow-Origin',origin);self.send_header('Vary','Origin')
                        self.send_header('Cache-Control','no-store');self.send_header('Content-Type','application/octet-stream');self.send_header('Content-Length',str(len(data)));self.end_headers()
                        deadline=time.monotonic()+30
                        for offset in range(0,len(data),65536):
                            if cancelled() or time.monotonic()>=deadline:raise OSError('Cancelled.')
                            self.wfile.write(data[offset:offset+65536])
                        return
                elif url.path=='/api/drive-laps':
                    if not lap_watching:return self.respond(403,{'error':'Live lap permission required.'},origin)
                    result=server.live_laps(body,self.cancelled)
                elif url.path=='/api/process':
                    if body:raise ValueError('Invalid process status request.')
                    result=server.process_status()
                elif url.path=='/api/status':
                    drive_id=body.get('finishedDriveId')
                    if (set(body)-{'track','accountUid','lapHistory','finishedDriveId'}
                            or ('lapHistory' in body and body['lapHistory'] is not True)
                            or ('finishedDriveId' in body and (body.get('lapHistory') is not True or 'accountUid' not in body
                                or not isinstance(drive_id,str) or not re.fullmatch('[a-f0-9]{32}',drive_id)))):
                        raise ValueError('Invalid status request.')
                    owner=account_uid(body['accountUid']) if 'accountUid' in body else None
                    result=server.status(body.get('track','nordschleife'),owner,self.cancelled,body.get('lapHistory',False),drive_id)
                    grant=server.issue_lap_watch(owner)
                    if grant:result['lapWatch']=grant
                else:
                    if set(body)-{'action','track','accountUid','appearance','pair','replayAccess','diagnostics'} or body.get('action') not in ('install','launch','stop','prepare-update'):raise ValueError('Unknown operation.')
                    if body['action']=='prepare-update':
                        if set(body)!={'action'}:raise ValueError('Invalid update action.')
                        if not local_installer and not server.manual_update_approved:return self.respond(403,{'error':'Approve the launcher update on this computer.'},origin)
                        if server.running():return self.respond(409,{'error':'Close the simulation before updating Drive 424.'},origin)
                        server.closing.set();server.token=None
                        self.respond(200,{'updating':True},origin)
                        threading.Thread(target=server.shutdown,daemon=True).start()
                        return
                    if 'diagnostics' in body and body.get('action')!='launch':raise ValueError('Diagnostics permission is accepted only at launch.')
                    if 'replayAccess' in body and body.get('action')!='launch':raise ValueError('Replay permission is accepted only at launch.')
                    if 'pair' in body and body.get('action')!='launch':raise ValueError('Driving sessions are only accepted at launch.')
                    if 'appearance' in body and body.get('action')!='launch':raise ValueError('Driver appearance is only accepted at launch.')
                    track=body.get('track','nordschleife');store=server.selected(track)
                    if body['action']=='stop':result=server.stop_simulation(track)
                    else:
                        if server.running():raise ValueError('Close the simulation before changing it.')
                        if server.updater.expected is not None:raise ValueError('Finish or cancel the launcher update first.')
                        if body['action']=='install' and not server.base_compatible(track):raise ValueError('A compatible base application is required.')
                        if body['action']=='install':
                            store.install();result=server.status(track)
                        else:
                            owner=account_uid(body['accountUid']) if 'accountUid' in body else None
                            if 'diagnostics' in body:result=server.launch(self,track,owner,body.get('appearance'),body.get('pair'),body.get('replayAccess'),body['diagnostics'])
                            elif 'replayAccess' in body:result=server.launch(self,track,owner,body.get('appearance'),body.get('pair'),body['replayAccess'])
                            elif 'pair' in body:result=server.launch(self,track,owner,body.get('appearance'),body['pair'])
                            else:result=server.launch(self,track,owner,body['appearance']) if 'appearance' in body else server.launch(self,track,owner)
            self.respond(200,result,origin)
        except LapValidationError as error:self.respond(400,{'error':str(error)},origin)
        except (ValueError,IndexError,KeyError,OverflowError,StopIteration):self.respond(400,{'error':'Invalid or incomplete launcher update. Try downloading again.' if url.path.startswith('/api/launcher') else 'Invalid or incomplete circuit content. Try downloading again.'},origin)
        except (OSError,TimeoutError,subprocess.SubprocessError):self.respond(502,{'error':'Could not verify or install the launcher update. Try again.' if url.path.startswith('/api/launcher') else 'Could not confirm whether Drive 424 is running.' if url.path=='/api/process' else 'Could not read local circuit or recording files.' if url.path=='/api/status' else 'The local operation failed. Check disk space and try again.'},origin)
        finally:operation_lock.release()

    do_OPTIONS=do_POST
    def do_GET(self):
        if not self.server.get_slots.acquire(blocking=False):
            self.send_error(503);return
        try:
            self.connection.settimeout(20)
            self.serve_content()
        finally:self.server.get_slots.release()

    def serve_content(self):
        # Only immutable installed circuit objects are served, never arbitrary disk paths.
        path=urlsplit(self.path).path
        if not path.startswith('/content/'):self.send_error(404);return
        relative=path[len('/content/'):]
        index=next((index for index,(name,_) in enumerate(self.server.active_store.files) if name==relative),None)
        if index is None or not self.server.active_store.valid(index):self.send_error(404);return
        file=self.server.active_store.path(index)
        self.send_response(200);self.send_header('Content-Length',str(file.stat().st_size));self.send_header('Content-Type','application/octet-stream');self.send_header('Cache-Control','no-store');self.end_headers()
        try:
            with file.open('rb') as source:
                while data:=source.read(CHUNK):self.wfile.write(data)
        except (OSError,TimeoutError):pass


def main():
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('--data',type=Path);args=parser.parse_args()
    server=Connection(Path(__file__).resolve().parent,data=args.data)
    print('Drive 424 connection ready at 127.0.0.1:42485. Connect from Drive 424.',flush=True)
    try:server.serve_forever()
    except KeyboardInterrupt:pass
    finally:server.closing.set();server.stop(server.pending);server.server_close()
if __name__=='__main__':main()
