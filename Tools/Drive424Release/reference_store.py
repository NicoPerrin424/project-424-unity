"""One bounded compatible reference per circuit; no network or credentials."""
from lap_setup import eligible_setup, frozen_matches
import hashlib
import json
import math
import struct
import tempfile
from lap_package import open_regular, MAX_OUTPUT
from reference_fallback import MAX_REFERENCE, convert, validate


def inspect_benchmark(data, config):
    if not 12 <= len(data) <= 256 * 1024:
        raise ValueError('Invalid benchmark size.')
    length, = struct.unpack_from('<I', data, 8)
    if not 2 <= length <= 4096 or 12 + length > len(data):
        raise ValueError('Invalid benchmark header.')
    header = json.loads(data[12:12 + length])
    if not isinstance(header, dict) or config['track'] != 'goodwood' or header.get('trackId') != 'goodwood' or header.get('competitionId') != config.get('competition', {}).get('id'):
        raise ValueError('Incompatible benchmark.')
    count = header.get('count')
    controls = header.get('controlCount')
    duration = header.get('controlLapTime')
    if type(count) is not int or not 2 <= count <= 4096 or type(controls) is not int or not 2 <= controls <= 4096 or len(data) != 12 + length + 20 * count + 60 * controls or header.get('lapTime') != 42.46:
        raise ValueError('Invalid benchmark samples.')
    if type(duration) not in (float, int) or not 0 < duration < 42.46:
        raise ValueError('Invalid benchmark control duration.')
    controls_start = 12 + length + 20 * count
    previous = -1
    for index, row in enumerate(struct.iter_unpack('<5f', data[12 + length:controls_start])):
        if not all(math.isfinite(x) for x in row) or not previous < row[0] <= 42.461 or not 0 <= row[1] <= 200 or (index == 0 and row[0] != 0):
            raise ValueError('Invalid benchmark values.')
        previous = row[0]
    if abs(previous - 42.46) > .0001:
        raise ValueError('Incomplete benchmark.')
    previous = -1
    for row in struct.iter_unpack('<15f', data[controls_start:]):
        if not all(math.isfinite(x) for x in row) or not previous < row[0] <= duration or not 0 <= row[2] <= 200 or any(not 0 <= value <= 1 for value in row[11:14]):
            raise ValueError('Invalid benchmark control sample.')
        previous = row[0]
    if duration - previous > .1:
        raise ValueError('Incomplete benchmark control recording.')
    return header


def inspect(data, config):
    if data[:8] == b'D424BEN1':
        return inspect_benchmark(data, config)
    if data[:8] == b'D424REF1':return validate(data, config)
    if not 12 <= len(data) <= MAX_OUTPUT or data[:8] != b'D424LAP1':raise ValueError('Invalid reference package.')
    length=struct.unpack_from('<I',data,8)[0]
    if not 2<=length<=32768 or 12+length>len(data):raise ValueError('Invalid reference header.')
    header=json.loads(data[12:12+length])
    if not isinstance(header,dict) or not isinstance(header.get('recording'),dict):raise ValueError('Invalid reference metadata.')
    lap=header['recording']
    competition=config.get('competition',{})
    if header.get('schemaVersion')!=1 or header.get('stride')!=15 or lap.get('competitionId')!=competition.get('id') or lap.get('trackId')!=config['track'] or lap.get('setupFingerprint')!=competition.get('setupFingerprint'):raise ValueError('Incompatible reference.')
    count=lap.get('count');duration=lap.get('lapTime');frequency=lap.get('frequency')
    if not isinstance(count,int) or not 2<=count<=180000 or len(data)!=12+length+count*60 or not isinstance(duration,(int,float)) or not math.isfinite(duration) or not 0<duration<=1800 or not isinstance(frequency,int) or not 1<=frequency<=1000:raise ValueError('Invalid reference samples.')
    if any(lap.get(key) is not True for key in ('completed','valid','eligible')) or not eligible_setup(lap) or lap.get('autopilotUsed') is not False or lap.get('ideal') is not False:raise ValueError('Ineligible reference.')
    if not frozen_matches(lap,competition):raise ValueError('A frozen reference setup parameter changed.')
    previous=-1
    for row in struct.iter_unpack('<15f',data[12+length:]):
        if not all(math.isfinite(x) for x in row) or row[0]<=previous:raise ValueError('Invalid reference values.')
        previous=row[0]
    if abs(previous-duration)>max(.1,3/frequency):raise ValueError('Invalid reference duration.')
    return lap


class ReferenceStore:
    def __init__(self,store):
        self.store=store;self.path=store.root/('reference-'+store.config['track']+'.bin');self.selected=False
        self.description=None;self.digest=None

    def clear(self):
        self.selected=False;self.description=None;self.digest=None
        self.path.unlink(missing_ok=True)
        self.path.with_suffix('.sha256').unlink(missing_ok=True)

    def select_cache(self):
        self.selected=False
        try:
            if self.arguments(allow_benchmark=False): self.selected=True
        except (OSError,ValueError,KeyError,TypeError,OverflowError):return False
        return self.selected

    def save(self,data,expected):
        if hashlib.sha256(data).hexdigest()!=expected:raise ValueError('Reference hash mismatch.')
        if data[:8] == b'D424SRC1':data=convert(data,self.store.config);expected=hashlib.sha256(data).hexdigest()
        lap=inspect(data,self.store.config)
        self.describe(lap,expected,len(data))
        for target,content in [(self.path,data),(self.path.with_suffix('.sha256'),expected.encode())]:
            temporary=None
            try:
                with tempfile.NamedTemporaryFile(dir=self.store.root,prefix='reference-',delete=False) as output:
                    temporary=output.name;output.write(content)
                from pathlib import Path
                Path(temporary).replace(target)
            finally:
                if temporary is not None:Path(temporary).unlink(missing_ok=True)
        self.selected=True
        return expected

    def arguments(self, allow_benchmark=True):
        if self.path.is_symlink() or self.path.with_suffix('.sha256').is_symlink():raise ValueError('Invalid reference file.')
        with open_regular(self.path) as source:data=source.read(MAX_REFERENCE+1)
        with open_regular(self.path.with_suffix('.sha256')) as source:expected=source.read(65).decode()
        if hashlib.sha256(data).hexdigest()!=expected:raise ValueError('Cached reference hash mismatch.')
        if not allow_benchmark and data[:8] == b'D424BEN1': return None
        lap=inspect(data,self.store.config);self.describe(lap,expected,len(data))
        return ['-drive424Reference',str(self.path),'-drive424ReferenceSha256',expected]

    def describe(self,lap,digest,size):
        self.digest=digest;self.description=None
        if 'source' in lap:self.description=lap['source'];return
        keys=('accountUid','competitionId','lapId','csvSha256')
        if not all(isinstance(lap.get(key),str) for key in keys):return
        identity=json.dumps([lap[key] for key in keys],separators=(',',':')).encode()
        asset=hashlib.sha256(identity).hexdigest();competition=lap['competitionId']
        self.description={'competitionId':competition,'targetCompetitionId':self.store.config['competition']['id'],
            'trackId':self.store.config['track'],'compatible':True,'format':'telemetry-v1','assetId':asset,
            'parentUid':lap['accountUid'],'packageSha256':digest,'lapTime':lap['lapTime'],'size':size,
            'object':f'drive-424/laps/{competition}/{asset}'}

    def selection(self):
        return {'reference':self.selected,'referenceHash':self.digest if self.selected else None,
                'referenceLap':self.description if self.selected else None}

    def launch_arguments(self):
        return self.arguments() if self.selected else ['-drive424Reference','none']
