import hashlib
import json
from pathlib import Path
import tempfile
import unittest
from types import SimpleNamespace
from unittest.mock import patch
from serve import Connection
from driver_appearance import appearance_arguments, validate_appearance, COLOURS

class AppearanceTests(unittest.TestCase):
    def value(self, **patch):
        return dict(version=1, accountUid='driver', displayName='Nicolas Perrin', colourId='white', carSetup=CarSetupTests().value(), **patch)

    def test_all_colours_and_name_are_carried_without_identity_replacement(self):
        for colour in COLOURS:
            value=self.value();value['colourId']=colour
            self.assertEqual(validate_appearance(value,'driver'),value)
        for patch in ({'accountUid':'other'}, {'colourId':'neon'}, {'version':True}, {'displayName':'\n'}, {'displayName':'x'*101}, {'displayName':'<b>Driver</b>\x00'}, {'avatarUrl':'https://example.com/private'}):
            value=self.value();value.update(patch)
            with self.assertRaises(ValueError):validate_appearance(value,'driver')
        partial=self.value();del partial['carSetup']
        with self.assertRaises(ValueError):validate_appearance(partial,'driver')

    def test_retired_photo_field_is_rejected_before_writing(self):
        for photo in ('not-an-image', 'A'*65536, None):
            with tempfile.TemporaryDirectory() as folder:
                with self.assertRaises(ValueError):
                    appearance_arguments(Path(folder), self.value(avatarPng=photo), 'driver')
                self.assertFalse((Path(folder)/'driver-appearance.json').exists())

    def test_failed_process_start_removes_the_private_snapshot(self):
        with tempfile.TemporaryDirectory() as folder:
            root=Path(folder);player=root/'player';player.write_bytes(b'')
            store=SimpleNamespace(root=root,content=root,config={'files':{'v1/catalog.json':{'sha256':'a'*64}}},settings=lambda:None)
            connection=object.__new__(Connection);connection.setup_menu_api=False;connection.car_setup_api=8
            connection.selected=lambda _:store;connection.appearance_api=True;connection.recording_session_api=True
            connection.running=lambda:False;connection.status=lambda _:dict(state='ready');connection.base_compatible=lambda _:True
            connection.player=player;connection.app=None;connection.pending=None
            connection.game_radio=None;connection.game_radio_api=False;connection.diagnostic_upload=None
            connection.stores={'nordschleife':store};connection.launcher_id='a'*64
            with patch('serve.LapStore.session',return_value={}), patch('serve.subprocess.Popen',side_effect=OSError('cannot start')):
                with self.assertRaises(OSError):connection.launch(None,owner='driver',appearance=self.value())
            self.assertFalse((root/'driver-appearance.json').exists())
            self.assertIsNone(connection.pending)

    def test_launch_reports_specific_failure_before_cleanup_without_resubmitting(self):
        from unittest.mock import Mock
        cases=[('process-start',None),('result-missing',None),('result-read','not json'),
               ('circuit-open-failed',dict(success=False)),('appearance-mismatch',dict(success=True)),
               ('circuit-mismatch',dict(success=True,scene='wrong',track='spa-francorchamps')),
               ('settings-mismatch',dict(success=True,scene='424 Spa Scene',track='spa-francorchamps',contentApi=2,settingsVersion=2))]
        for category,result in cases:
            with self.subTest(category=category),tempfile.TemporaryDirectory() as folder:
                root=Path(folder);player=root/'player';player.touch()
                config=dict(version=1,files={'v1/catalog.json':{'sha256':'a'*64},'v1/settings.json':{'sha256':'b'*64}},settingsFile='v1/settings.json')
                store=SimpleNamespace(root=root,content=root,config=config,settings=lambda:dict(settingsVersion=1,reverseGearLimiter=.06))
                connection=object.__new__(Connection)
                for key,value in dict(setup_menu_api=False,car_setup_api=8,appearance_api=True,recording_session_api=True,
                        game_radio=None,game_radio_api=False,diagnostic_upload=None,diagnostics_api=True,platform='windows',
                        player=player,app=None,pending=None,stores={'spa-francorchamps':store},launcher_id='a'*64,reference_fallback_api=False).items():setattr(connection,key,value)
                connection.selected=lambda _:store;connection.running=lambda:False;connection.status=lambda _:dict(state='ready');connection.base_compatible=lambda _:True
                connection.issue_process_watch=lambda:None
                uploader=Mock();uploader.arguments=[];process=Mock();process.poll.return_value=None
                def wait(*args,**kwargs):
                    if result is not None:(root/'opened-spa-francorchamps.json').write_text(result if isinstance(result,str) else json.dumps(result))
                connection.wait=wait
                def failed(value):
                    self.assertEqual(value,category);process.terminate.assert_not_called()
                uploader.launch_failed.side_effect=failed
                with patch('serve.LapStore.session',return_value={}),patch('serve.DiagnosticUpload',return_value=uploader),patch('serve.subprocess.Popen',side_effect=OSError('private') if category=='process-start' else None,return_value=process) as spawn:
                    with self.assertRaises((ValueError,OSError)):
                        connection.launch(None,'spa-francorchamps',owner='driver',appearance=self.value() if category=='appearance-mismatch' else None,diagnostics={})
                self.assertEqual(spawn.call_count,1);uploader.launch_failed.assert_called_once_with(category);uploader.launch_succeeded.assert_not_called()
                if category!='process-start':process.terminate.assert_called_once()

    def test_file_and_hash_match_and_standalone_launch_needs_no_file(self):
        with tempfile.TemporaryDirectory() as folder:
            root=Path(folder)
            self.assertEqual(appearance_arguments(root,None,None),[])
            args=appearance_arguments(root,self.value(),'driver')
            raw=(root/'driver-appearance.json').read_bytes()
            self.assertEqual(json.loads(raw),self.value())
            self.assertEqual(args,['-drive424Appearance',str(root/'driver-appearance.json'),'-drive424AppearanceSha256',hashlib.sha256(raw).hexdigest()])
            self.assertFalse((root/'driver-appearance.tmp').exists())

if __name__=='__main__':unittest.main()

class CarSetupTests(unittest.TestCase):
    def value(self):
        return dict(schemaVersion=1, modelRevision=1, flap=2.5, brake=67, drive=50, regen=67,
                    throttle=1.6, pedal=1, overrunTorque=-350, overrunBalance=12, hydraulicGain=100,
                    tcSlipTarget=10,tcStrength=100,brakingSlipTarget=10,brakingStrength=100,simulationVolume=100,
                    pushrodFront=40,pushrodRear=55,travelFront=65,travelRear=90,springFront=230,springRear=200,
                    bumpStopFront=40,bumpStopRear=40,bumpRateFront=2,bumpRateRear=2,
                    flapPreload=456,flapStiffness=.01,flapDeflectionLimit=7)

    def test_hash_verified_envelope_preserves_all_resolved_values(self):
        value=dict(version=1,accountUid='driver',displayName='Driver',colourId='blue',carSetup=self.value())
        with tempfile.TemporaryDirectory() as folder:
            args=appearance_arguments(Path(folder),value,'driver')
            raw=(Path(folder)/'driver-appearance.json').read_bytes()
            self.assertEqual(hashlib.sha256(raw).hexdigest(),args[-1])
            self.assertEqual(json.loads(raw),value)

    def test_missing_unknown_frozen_and_non_finite_values_are_rejected(self):
        from driver_appearance import validate_car_setup
        for key in self.value():
            value=self.value();del value[key]
            with self.assertRaises(ValueError):validate_car_setup(value)
        for key, bad in [('modelRevision',2),('schemaVersion',True),('flap',11),('brake',-1),
                         ('throttle',.9),('pedal',2.1),('drive',101),('overrunTorque',1),
                         ('regen',float('nan')),('hydraulicGain',float('inf')),('overrunBalance',True),
                         ('totalMass',900)]:
            value=self.value();value[key]=bad
            with self.assertRaises(ValueError):validate_car_setup(value)


class TractionSetupTests(unittest.TestCase):
    def test_new_handoffs_require_complete_controls_while_queued_saves_remain_readable(self):
        from driver_appearance import validate_car_setup
        legacy = {key:value for key,value in CarSetupTests().value().items() if key in
                  ('schemaVersion','modelRevision','flap','brake','drive','regen','throttle','pedal',
                   'overrunTorque','overrunBalance','hydraulicGain')}
        from driver_appearance import read_queued_car_setup
        with self.assertRaises(ValueError):validate_car_setup(legacy)
        self.assertEqual(read_queued_car_setup(legacy), legacy)
        current = dict(CarSetupTests().value(), tcSlipTarget=10, tcStrength=100)
        self.assertEqual(validate_car_setup(current), current)
        for key, value in [('tcSlipTarget',0),('tcSlipTarget',31),('tcStrength',-1),('tcStrength',201),('tcStrength',True)]:
            with self.assertRaises(ValueError):validate_car_setup(dict(current, **{key:value}))
        with self.assertRaises(ValueError):validate_car_setup(dict(legacy, tcSlipTarget=10))

    def test_split_controls_accept_only_complete_bounded_choices(self):
        from driver_appearance import validate_car_setup
        current=dict(CarSetupTests().value(),tcSlipTarget=15,tcStrength=25,brakingSlipTarget=7,brakingStrength=75)
        self.assertEqual(validate_car_setup(current),current)
        for key in ('tcSlipTarget','brakingSlipTarget'):
            for value in (4,21,10.5,True):
                with self.assertRaises(ValueError):validate_car_setup(dict(current,**{key:value}))
        for key in ('tcStrength','brakingStrength'):
            for value in (0,25,50,75,100):validate_car_setup(dict(current,**{key:value}))
            for value in (-1,101,95,True):
                with self.assertRaises(ValueError):validate_car_setup(dict(current,**{key:value}))
        for key in ('tcSlipTarget','tcStrength','brakingSlipTarget','brakingStrength'):
            partial=dict(current);del partial[key]
            with self.assertRaises(ValueError):validate_car_setup(partial)


class SimulationVolumeTests(unittest.TestCase):
    def value(self):
        return dict(CarSetupTests().value(), tcSlipTarget=10, tcStrength=100,
                    brakingSlipTarget=10, brakingStrength=100, simulationVolume=50)

    def test_volume_requires_a_complete_bounded_current_envelope(self):
        from driver_appearance import validate_car_setup
        for level in (0, 35, 100):
            value=dict(self.value(), simulationVolume=level)
            self.assertEqual(validate_car_setup(value),value)
        for level in (-1, 101, True, '50', float('nan'), float('inf')):
            with self.assertRaises(ValueError):validate_car_setup(dict(self.value(),simulationVolume=level))
        for key in ('tcStrength','brakingStrength','brakingSlipTarget'):
            value=self.value();del value[key]
            with self.assertRaises(ValueError):validate_car_setup(value)

    def test_old_base_rejects_a_changed_volume_before_launch_or_storage_work(self):
        connection=object.__new__(Connection)
        connection.selected=lambda _:None;connection.appearance_api=True;connection.car_setup_api=3
        value=dict(version=1,accountUid='driver',displayName='Driver',colourId='white',carSetup=self.value())
        with self.assertRaisesRegex(ValueError,'car setups'):
            connection.launch(None,owner='driver',appearance=value)


class PushrodShimsTests(unittest.TestCase):
    def test_absolute_shims_require_complete_envelope_and_integer_bounds(self):
        from driver_appearance import validate_car_setup
        value=dict(SimulationVolumeTests().value(),pushrodFront=40,pushrodRear=55)
        for key,low,high in [('pushrodFront',25,55),('pushrodRear',40,70)]:
            for n in (low,high):validate_car_setup(dict(value,**{key:n}))
            for n in (low-1,high+1,low+.5,True,'40',float('nan'),float('inf')):
                with self.assertRaises(ValueError):validate_car_setup(dict(value,**{key:n}))
        for key in ('pushrodFront','pushrodRear','simulationVolume','tcStrength'):
            partial=dict(value);del partial[key]
            with self.assertRaises(ValueError):validate_car_setup(partial)

    def test_old_base_rejects_changed_shims_before_launch_or_storage_work(self):
        connection=object.__new__(Connection)
        connection.selected=lambda _:None;connection.appearance_api=True;connection.car_setup_api=4
        setup=dict(SimulationVolumeTests().value(),pushrodFront=41,pushrodRear=54)
        value=dict(version=1,accountUid='driver',displayName='Driver',colourId='white',carSetup=setup)
        with self.assertRaisesRegex(ValueError,'car setups'):
            connection.launch(None,owner='driver',appearance=value)


class SuspensionSetupTests(unittest.TestCase):
    def value(self):
        return dict(SimulationVolumeTests().value(),pushrodFront=40,pushrodRear=55,
                    travelFront=65,travelRear=90,springFront=230,springRear=200,
                    bumpStopFront=40,bumpStopRear=40,bumpRateFront=2,bumpRateRear=2)

    def test_complete_suspension_envelope_and_bounds(self):
        from driver_appearance import validate_car_setup
        from lap_setup import SUSPENSION
        value=self.value()
        self.assertEqual(validate_car_setup(value),value)
        for key,(low,high,integer) in SUSPENSION.items():
            for n in (low,high):validate_car_setup(dict(value,**{key:n}))
            for n in (low-1,high+1,True,'1',float('nan'),float('inf')):
                with self.assertRaises(ValueError):validate_car_setup(dict(value,**{key:n}))
            if integer:
                with self.assertRaises(ValueError):validate_car_setup(dict(value,**{key:low+.5}))
            partial=dict(value);del partial[key]
            with self.assertRaises(ValueError):validate_car_setup(partial)

    def test_old_base_rejects_suspension_changes_before_launch(self):
        connection=object.__new__(Connection)
        connection.selected=lambda _:None;connection.appearance_api=True;connection.car_setup_api=6
        value=dict(version=1,accountUid='driver',displayName='Driver',colourId='white',carSetup=dict(self.value(),travelFront=70))
        with self.assertRaisesRegex(ValueError,'car setups'):connection.launch(None,owner='driver',appearance=value)


class FlexibleFlapTests(unittest.TestCase):
    def value(self):return dict(SuspensionSetupTests().value(),flapPreload=456,flapStiffness=.01,flapDeflectionLimit=7)
    def test_bounds_and_complete_envelope(self):
        from driver_appearance import validate_car_setup
        for key,low,high in [('flapPreload',0,3000),('flapStiffness',0,.05),('flapDeflectionLimit',0,15)]:
            for n in [low,high]:validate_car_setup(dict(self.value(),**{key:n}))
            for n in [low-1,high+1,float('nan'),float('inf'),True,'1']:
                with self.assertRaises(ValueError):validate_car_setup(dict(self.value(),**{key:n}))
            missing=self.value();del missing[key]
            with self.assertRaises(ValueError):validate_car_setup(missing)
        self.assertEqual(validate_car_setup(dict(self.value(),flapStiffness=.05000000074505806))['flapStiffness'],.05)
    def test_old_player_refuses_changed_flex(self):
        connection=object.__new__(Connection);connection.selected=lambda _:None;connection.appearance_api=True;connection.car_setup_api=7
        value=dict(version=1,accountUid='driver',displayName='Driver',colourId='white',carSetup=dict(self.value(),flapPreload=600))
        with self.assertRaisesRegex(ValueError,'car setups'):connection.launch(None,owner='driver',appearance=value)
