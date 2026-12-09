"""One explicit setup-save request, bound to the owned running process and paired account."""
import hashlib
import json
from pathlib import Path
import re
import secrets
import time
from local_clock import milliseconds
from driver_appearance import read_queued_car_setup, COLOURS
from lap_package import open_regular
from setup_defaults import validate_defaults

class SetupMailbox:
    def __init__(self, root, owner):
        self.directory = Path(root)/'setup-menu'
        self.directory.mkdir(exist_ok=True);self.directory.chmod(0o700)
        self.stamp = None;self.cached = None
        self.owner = owner;self.session = secrets.token_hex(16);self.seen = set()
        self.started = milliseconds(); self.expires = self.started+28800000
        self.default_updates = 0; self.default_revision = None
        for name in ('context.json','request.json','result.json','defaults.json'):
            (self.directory/name).unlink(missing_ok=True)
        value = dict(version=1, accountUid=owner, sessionId=self.session, startedMonotonicMs=self.started, expiresMonotonicMs=self.expires)
        raw = json.dumps(value,separators=(',', ':')).encode()
        path = self.directory/'context.json';path.write_bytes(raw);path.chmod(0o600)
        self.arguments = ['-drive424SetupMailbox',str(path),'-drive424SetupMailboxSha256',hashlib.sha256(raw).hexdigest()]

    def defaults(self, value):
        if milliseconds() >= self.expires:raise ValueError('Setup connection expired.')
        checked = validate_defaults(value)
        if checked['revision'] == self.default_revision:return
        if self.default_updates >= 64:raise ValueError('PERRINN defaults connection limit reached.')
        raw = json.dumps(checked, separators=(',', ':')).encode()
        if len(raw) > 8192:raise ValueError('PERRINN defaults exceed their limit.')
        temporary = self.directory/'defaults.tmp';temporary.write_bytes(raw);temporary.chmod(0o600)
        temporary.replace(self.directory/'defaults.json')
        self.default_revision = checked['revision'];self.default_updates += 1

    def read(self):
        if milliseconds()>=self.expires:return None
        path = self.directory/'request.json'
        if not path.exists():return None
        try:
            info = path.stat();stamp=(info.st_ino,info.st_mtime_ns,info.st_size)
            if stamp==self.stamp:
                return None if self.cached['id'] in self.seen else self.cached
            with open_regular(path) as source:raw = source.read(4097)
        except FileNotFoundError:return None
        if len(raw)>4096:raise ValueError('Setup request exceeds its limit.')
        value = json.loads(raw)
        if (not isinstance(value,dict) or set(value)!={'version','accountUid','sessionId','id','colourId','carSetup'}
                or type(value['version']) is not int or value['version']!=1 or value['accountUid']!=self.owner
                or value['sessionId']!=self.session or not isinstance(value['id'],str) or not re.fullmatch('[a-f0-9]{32}',value['id'])
                or value['colourId'] not in COLOURS):raise ValueError('Invalid setup-save request.')
        value['carSetup'] = read_queued_car_setup(value['carSetup'])
        if value['id'] in self.seen:return None
        if len(self.seen)>=32:raise ValueError('Setup save limit reached. Reconnect Drive 424.')
        self.stamp=stamp;self.cached=value
        return value

    def wait(self, cancelled, running, permitted, *, timeout=25, clock=time.monotonic, sleep=time.sleep):
        until=clock()+min(25,max(0,timeout))
        for _ in range(51):
            if cancelled() or not running() or not permitted():return dict(request=None,ended=True)
            request=self.read()
            if request:return dict(request=request)
            remaining=until-clock()
            if remaining<=0:return dict(request=None)
            sleep(min(.5,remaining))
        return dict(request=None)

    def acknowledge(self, body):
        if (set(body)!={'op','accountUid','id','state'} or body.get('state') not in ('saved','failed') or body.get('accountUid')!=self.owner
                or not isinstance(body.get('id'),str) or not re.fullmatch('[a-f0-9]{32}',body['id'])):raise ValueError('Invalid setup acknowledgement.')
        if body['id'] in self.seen:return
        request = self.read()
        if not request or body.get('id')!=request['id'] or body.get('accountUid')!=self.owner:raise ValueError('Setup request changed.')
        result = dict(id=request['id'],state=body['state'],error='' if body['state']=='saved' else 'Couldn’t save setup. Reconnect Drive 424 and try again.')
        temporary = self.directory/'result.tmp';temporary.write_text(json.dumps(result));temporary.chmod(0o600)
        temporary.replace(self.directory/'result.json');self.seen.add(request['id'])
