from datetime import datetime, timezone
import hashlib
import json
from pathlib import Path
import struct
import tempfile
import unittest
from lap_store import LapStore
from lap_package import COLUMNS, package, recording


class LapPackageTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = Path(self.temp.name)
        self.store = LapStore(self.root, now=lambda: datetime(2026, 11, 7, 16, tzinfo=timezone.utc))
        self.id = 'a'*32
        directory = self.root/'2026-11-07';directory.mkdir()
        self.csv = directory/(self.id+'.csv');self.meta = directory/(self.id+'.csv.metadata')
        units = ['s','m','km/h','m','m','m','deg','deg','deg','n/a','deg','%','%','%','n/a']
        lines = [','.join(COLUMNS), ','.join(units)]
        for n in range(3):lines.append(','.join(map(str,[100+n,1000+n*10,36,n*10,0,0,0,0,0,1,0,50,0,[0,37.5,100][n],0])))
        self.csv.write_text('\n'.join(lines)+'\n')
        self.data = dict(fileFormatVersion=2,accountUid='driver',trackId='nordschleife',lapId=self.id,sessionId='b'*32,
            competitionId='a'*64,releaseId='c'*20,setupFingerprint='b'*64,csvSha256=hashlib.sha256(self.csv.read_bytes()).hexdigest(),
            csvBytes=self.csv.stat().st_size,lapTime=2,count=3,frequency=1,
            contentVersions={part:{'id':letter*64} for part,letter in [('circuit','d'),('carModel','e'),('carSettings','f')]},
            timeStamp=1794038400,recordedLocalDate='2026-11-07',utcOffsetMinutes=0,completed=True,valid=True,eligible=True,
            officialSetupOnly=True,autopilotUsed=False,ideal=False,validSectors=[True],sectorsTime=[2],
            collisionVersion=1,collisionObserved=False,csvFile='Drive424/2026-11-07/'+self.id+'.csv')
        self.meta.write_text(json.dumps(self.data));self.competitions={'nordschleife':'a'*64}

    def tearDown(self):self.temp.cleanup()

    def export(self,**options):return package(self.store,'driver',self.id,'a'*64,self.competitions,**options)

    def test_selected_lap_is_hashed_and_exported_with_normalized_units(self):
        value=self.export();self.assertEqual(value[:8],b'D424LAP1')
        length=struct.unpack_from('<I',value,8)[0];header=json.loads(value[12:12+length])
        self.assertEqual(header['recording']['csvSha256'],self.data['csvSha256'])
        row=struct.unpack_from('<15f',value,12+length)
        self.assertEqual(row[0],0);self.assertEqual(row[1],0);self.assertAlmostEqual(row[2],10);self.assertAlmostEqual(row[11],.5)
        import os
        proof=os.environ.get('DRIVE424_PACKAGE_PROOF')
        if proof:Path(proof).write_bytes(value)

    def test_week_export_checks_full_trace_and_tow_before_adding_private_evidence(self):
        self.store.now = lambda: datetime(2026, 11, 13, 12, tzinfo=timezone.utc)
        self.data.update(towVersion=1, towCount=3, towPeak=.01)
        self.meta.write_text(json.dumps(self.data))
        evidence = self.csv.with_suffix('.csv.tow')
        evidence.write_bytes(struct.pack('<3f', 0, .002, .01))
        selected, _ = recording(self.store, 'driver', self.id, 'a'*64, self.competitions, '2026-11-07')
        self.assertEqual(selected['towCount'], 3)
        data = self.export(day='2026-11-07')
        length = struct.unpack_from('<I', data, 8)[0]
        end = 12 + length + 60 * self.data['count']
        self.assertNotIn('towPeak', json.loads(data[12:12+length])['recording'])
        self.assertEqual(data[end:end+8], b'D424TOW2')
        self.assertEqual(data[end+12], 0)
        self.assertEqual(data[end+13:], evidence.read_bytes())
        import os
        proof = os.environ.get('DRIVE424_TOW_PROOF')
        if proof:Path(proof).write_bytes(data)
        evidence.write_bytes(struct.pack('<3f', 0, .0101, 0))
        with self.assertRaisesRegex(ValueError, 'Tow above the 1% limit'):
            self.export(day='2026-11-07')
        evidence.write_bytes(struct.pack('<3f', 0, .005, 0))
        with self.assertRaisesRegex(ValueError, 'Tow data does not match'):
            self.export(day='2026-11-07')
        self.store.now = lambda: datetime(2026, 11, 14, 12, tzinfo=timezone.utc)
        with self.assertRaisesRegex(ValueError, 'outside the last seven days'):
            self.export(day='2026-11-07')

    def test_upload_requires_a_collision_free_lap(self):
        self.data.update(towVersion=1, towCount=1, towPeak=0)
        self.csv.with_suffix('.csv.tow').write_bytes(struct.pack('<f', 0))
        for version, observed, reason in [(1, True, 'Collision during lap'), (0, False, 'Collision data unavailable'),
                                          (1, 0, 'Collision data unavailable')]:
            with self.subTest(version=version, observed=observed):
                self.data.update(collisionVersion=version, collisionObserved=observed)
                self.meta.write_text(json.dumps(self.data))
                with self.assertRaisesRegex(ValueError, reason):
                    self.export(day='2026-11-07')
                self.assertEqual(self.store.today('driver', self.competitions)['candidates'], [])

    def test_drs_positions_preserve_blank_percent_and_explicit_ratio_units(self):
        for unit, positions in [('', [0, 37.5, 100]), ('%', [0, 37.5, 100]),
                                ('ratio', [0, .375, 1]), ('0-1', [0, .375, 1]),
                                ('', [0, .4, .8])]:
            with self.subTest(unit=unit, positions=positions):
                lines = self.csv.read_text().splitlines()
                units = lines[1].split(',');units[13] = unit;lines[1] = ','.join(units)
                for index, position in enumerate(positions):
                    row = lines[index+2].split(',');row[13] = str(position);lines[index+2] = ','.join(row)
                self.csv.write_text('\n'.join(lines)+'\n')
                self.data['csvSha256'] = hashlib.sha256(self.csv.read_bytes()).hexdigest()
                self.data['csvBytes'] = self.csv.stat().st_size
                self.meta.write_text(json.dumps(self.data))
                value = self.export();offset = 12+struct.unpack_from('<I', value, 8)[0]
                expected = [position*(.01 if unit in ('', '%') else 1) for position in positions]
                for index, position in enumerate(expected):
                    self.assertAlmostEqual(struct.unpack_from('<f', value, offset+(index*15+13)*4)[0], position)

    def test_tampered_incomplete_or_unsupported_files_cannot_export(self):
        self.csv.write_bytes(self.csv.read_bytes().replace(b'36',b'37'))
        with self.assertRaises(ValueError):self.export()
        self.data['csvSha256']=hashlib.sha256(self.csv.read_bytes()).hexdigest()
        self.data['count']=4;self.meta.write_text(json.dumps(self.data))
        with self.assertRaises((ValueError,StopIteration)):self.export()

    def boundary_fixture(self, *, jump=1, start=.00922, times=None):
        times = times or [48.08, start, start+.02, start+.04]
        lines = self.csv.read_text().splitlines()[:2]
        for index, seconds in enumerate(times):
            distance = 657.3719 if index == 0 else .63+(index-1)*1.4
            lines.append(','.join(map(str, [seconds, distance, 36, index*jump, 0, 0, 0, 0, 0, 1, 0, 50, 0, 0, 0])))
        self.csv.write_text('\n'.join(lines)+'\n')
        self.data.update(count=len(times), frequency=50, lapTime=.06, sectorsTime=[.06],
            csvSha256=hashlib.sha256(self.csv.read_bytes()).hexdigest(), csvBytes=self.csv.stat().st_size)
        self.meta.write_text(json.dumps(self.data))

    def test_one_continuous_stale_opening_row_is_omitted_without_changing_source_or_timing(self):
        self.boundary_fixture()
        original = self.csv.read_bytes(), self.meta.read_bytes()
        selected, _ = recording(self.store, 'driver', self.id, 'a'*64, self.competitions)
        self.assertEqual(selected['count'], 3)
        value = self.export();offset = 12+struct.unpack_from('<I', value, 8)[0]
        header = json.loads(value[12:offset])['recording']
        self.assertEqual(header, selected)
        self.assertEqual(header['lapTime'], .06)
        self.assertEqual(header['csvSha256'], self.data['csvSha256'])
        self.assertEqual(len(value)-offset, 3*15*4)
        self.assertEqual(struct.unpack_from('<2f', value, offset), (0, 0))
        self.assertAlmostEqual(struct.unpack_from('<f', value, offset+2*60)[0], .04)
        self.assertEqual((self.csv.read_bytes(), self.meta.read_bytes()), original)
        import os
        if os.environ.get('DRIVE424_BOUNDARY_PROOF'):
            Path(os.environ['DRIVE424_BOUNDARY_PROOF']).write_bytes(value)

    def test_boundary_recovery_requires_a_fresh_nearby_start_and_cannot_hide_later_resets(self):
        for options in [dict(jump=100), dict(start=1), dict(times=[0, .02, 0, .04])]:
            with self.subTest(options=options):
                self.boundary_fixture(**options)
                selected, _ = recording(self.store, 'driver', self.id, 'a'*64, self.competitions)
                self.assertEqual(selected['count'], 4)
                value = self.export();offset = 12+struct.unpack_from('<I', value, 8)[0]
                self.assertEqual(len(value)-offset, 4*15*4)

    def test_boundary_recovery_still_checks_the_original_hash_and_full_row_count(self):
        self.boundary_fixture()
        self.csv.write_bytes(self.csv.read_bytes().replace(b'36', b'37'))
        with self.assertRaisesRegex(ValueError, 'verification failed'):self.export()
        self.boundary_fixture()
        self.data['count'] += 1;self.meta.write_text(json.dumps(self.data))
        with self.assertRaises((ValueError, StopIteration)):self.export()

    def test_account_paths_cancellation_deadline_and_links_are_checked(self):
        with self.assertRaises(ValueError):recording(self.store,'other',self.id,'a'*64,self.competitions)
        with self.assertRaises(ValueError):recording(self.store,'driver','../private','a'*64,self.competitions)
        with self.assertRaises(InterruptedError):self.export(cancelled=lambda:True)
        ticks=iter([0,31])
        with self.assertRaises(TimeoutError):self.export(clock=lambda:next(ticks))
        target=self.root/'secret';self.csv.rename(target);self.csv.symlink_to(target)
        with self.assertRaises(ValueError):self.export()


if __name__=='__main__':unittest.main()
