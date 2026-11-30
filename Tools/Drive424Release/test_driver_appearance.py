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
        return dict(version=1, accountUid='driver', displayName='Nicolas Perrin', colourId='white', **patch)

    def test_all_colours_and_name_are_carried_without_identity_replacement(self):
        for colour in COLOURS:
            value=self.value();value['colourId']=colour
            self.assertEqual(validate_appearance(value,'driver'),value)
        for patch in ({'accountUid':'other'}, {'colourId':'neon'}, {'version':True}, {'displayName':'\n'}, {'displayName':'x'*101}, {'displayName':'<b>Driver</b>\x00'}, {'avatarUrl':'https://example.com/private'}):
            value=self.value();value.update(patch)
            with self.assertRaises(ValueError):validate_appearance(value,'driver')

    def test_legacy_photo_is_discarded_without_decoding_or_writing_it(self):
        for photo in ('not-an-image', 'A'*65536):
            value=self.value(avatarPng=photo)
            self.assertEqual(validate_appearance(value,'driver'),self.value())
            with tempfile.TemporaryDirectory() as folder:
                appearance_arguments(Path(folder),value,'driver')
                self.assertNotIn('avatarPng',json.loads((Path(folder)/'driver-appearance.json').read_text()))
        for photo in (None, 'A'*65537):
            with self.assertRaises(ValueError):validate_appearance(self.value(avatarPng=photo),'driver')

    def test_failed_process_start_removes_the_private_snapshot(self):
        with tempfile.TemporaryDirectory() as folder:
            root=Path(folder);player=root/'player';player.write_bytes(b'')
            store=SimpleNamespace(root=root,content=root,config={'files':{'v1/catalog.json':{'sha256':'a'*64}}},settings=lambda:None)
            connection=object.__new__(Connection);connection.setup_menu_api=False
            connection.selected=lambda _:store;connection.appearance_api=True;connection.recording_session_api=True
            connection.running=lambda:False;connection.status=lambda _:dict(state='ready');connection.base_compatible=lambda _:True
            connection.player=player;connection.app=None;connection.pending=None
            connection.game_radio=None;connection.game_radio_api=False;connection.diagnostic_upload=None
            connection.stores={'nordschleife':store};connection.launcher_id='a'*64
            with patch('serve.LapStore.session',return_value={}), patch('serve.subprocess.Popen',side_effect=OSError('cannot start')):
                with self.assertRaises(OSError):connection.launch(None,owner='driver',appearance=self.value())
            self.assertFalse((root/'driver-appearance.json').exists())
            self.assertIsNone(connection.pending)

    def test_file_and_hash_match_and_legacy_launch_needs_no_file(self):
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
                    throttle=1.6, pedal=1, overrunTorque=-350, overrunBalance=12, hydraulicGain=100)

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
    def test_tc_optional_pair_keeps_legacy_and_rejects_partial_or_invalid_values(self):
        from driver_appearance import validate_car_setup
        legacy = dict(schemaVersion=1, modelRevision=1, flap=2.5, brake=67, drive=50, regen=67,
                      throttle=1.6, pedal=1, overrunTorque=-350, overrunBalance=12, hydraulicGain=100)
        self.assertEqual(validate_car_setup(legacy), legacy)
        current = dict(legacy, tcSlipTarget=10, tcStrength=100)
        self.assertEqual(validate_car_setup(current), current)
        for key, value in [('tcSlipTarget',0),('tcSlipTarget',31),('tcStrength',-1),('tcStrength',201),('tcStrength',True)]:
            with self.assertRaises(ValueError):validate_car_setup(dict(current, **{key:value}))
        with self.assertRaises(ValueError):validate_car_setup(dict(legacy, tcSlipTarget=10))

    def test_split_controls_accept_only_complete_bounded_choices(self):
        from driver_appearance import validate_car_setup
        current=dict(schemaVersion=1,modelRevision=1,flap=2.5,brake=67,drive=50,regen=67,throttle=1.6,pedal=1,
                     overrunTorque=-350,overrunBalance=12,hydraulicGain=100,tcSlipTarget=15,tcStrength=25,brakingSlipTarget=7,brakingStrength=75)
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

    def test_volume_keeps_legacy_defaults_and_requires_a_complete_bounded_current_envelope(self):
        from driver_appearance import validate_car_setup
        for level in (0, 35, 100):
            value=dict(self.value(), simulationVolume=level)
            self.assertEqual(validate_car_setup(value),value)
        for level in (-1, 101, True, '50', float('nan'), float('inf')):
            with self.assertRaises(ValueError):validate_car_setup(dict(self.value(),simulationVolume=level))
        for key in ('tcStrength','brakingStrength','brakingSlipTarget'):
            value=self.value();del value[key]
            with self.assertRaises(ValueError):validate_car_setup(value)
        legacy=CarSetupTests().value()
        self.assertEqual(validate_car_setup(legacy),legacy)

    def test_old_base_rejects_a_changed_volume_before_launch_or_storage_work(self):
        connection=object.__new__(Connection)
        connection.selected=lambda _:None;connection.appearance_api=True;connection.car_setup_api=3
        value=dict(version=1,accountUid='driver',displayName='Driver',colourId='white',carSetup=self.value())
        with self.assertRaisesRegex(ValueError,'simulation volume'):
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
        with self.assertRaisesRegex(ValueError,'pushrod shims'):
            connection.launch(None,owner='driver',appearance=value)
