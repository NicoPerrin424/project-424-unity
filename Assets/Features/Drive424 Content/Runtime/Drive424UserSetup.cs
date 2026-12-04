using System;
using System.IO;
using Perrinn424;
using UnityEngine;
using VehiclePhysics;

namespace Perrinn.Drive424
{
    [Serializable]
    public sealed class Drive424UserSetupData : Drive424SuspensionSetup
    {
        public int schemaVersion, modelRevision;
        public float flap, brake, drive, regen, throttle, pedal, overrunTorque, overrunBalance, hydraulicGain;
        public float tcSlipTarget = 10f, tcStrength = 100f;
        public float brakingSlipTarget = 10f, brakingStrength = 100f;
        public float simulationVolume = 100f;
        public float flapPreload=456f,flapStiffness=.01f,flapDeflectionLimit=7f;
        public float pushrodFront = 40f, pushrodRear = 55f;
        public Drive424DefaultSetupData defaults;
        public void Validate()
        {
            if (schemaVersion != 1 || modelRevision != 1) throw new InvalidDataException("Unsupported car setup.");
            defaults?.Validate();
            ValidateSuspension();
            Range(flapPreload,0,3000);Range(flapStiffness,0,.05f);Range(flapDeflectionLimit,0,15);
            Range(flap, -10, 10); Range(brake, 0, 100); Range(drive, 0, 100); Range(regen, 0, 100);
            Range(throttle, 1, 2); Range(pedal, 1, 2); Range(overrunTorque, -1000, 0);
            Slip(tcSlipTarget,tcStrength); Slip(brakingSlipTarget,brakingStrength);
            Range(overrunBalance, 0, 100); Range(hydraulicGain, 0, 200);
            Range(simulationVolume, 0, 100);
            Range(pushrodFront, 25, 55); Range(pushrodRear, 40, 70);
            if (pushrodFront % 1 != 0 || pushrodRear % 1 != 0) throw new InvalidDataException("Invalid pushrod shim increment.");
        }
        static void Slip(float target,float authority) {
            Range(target,5,20);Range(authority,0,100);
            if(target%1!=0 || authority%25!=0)throw new InvalidDataException("Invalid slip control increment.");
        }
        static void Range(float value, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value) || value < min || value > max)
                throw new InvalidDataException("Car setup is outside its permitted range.");
        }
        // Physical setup matching excludes audio, so volume never changes lap evidence.
        public bool Matches(Perrinn424RuntimeSetup.Setup value, Perrinn424CarController car = null)
        {
            return (!car || (SuspensionMatches(car) && Drive424SetupReader.PushrodShimsMatch(car, pushrodFront, pushrodRear) && car.tractionSlipTarget==tcSlipTarget && car.tractionStrength==tcStrength && car.brakingSlipTarget==brakingSlipTarget && car.brakingStrength==brakingStrength)) && value != null && Near(value.frontFlapAngleStatic, flap) && Near(value.hydraulicBrakeBalance, brake / 100f)
                && Near(value.powerBalanceDrive, drive / 100f) && Near(value.powerBalanceRegen, regen / 100f)
                && Near(value.throttlePedalShape, throttle) && Near(value.brakePedalShape, pedal)
                && Near(value.packTorqueOverrun, overrunTorque) && Near(value.powerBalanceOverrun, overrunBalance / 100f)
                && Near(value.hydraulicBrakeGain, hydraulicGain) && Near(value.frontFlapDeflectionPreload,flapPreload)
                && Near(value.frontFlapDeflectionStiffness,-flapStiffness) && Near(value.frontFlapDeflectionMax,-flapDeflectionLimit);
        }
        static bool Near(float a, float b) => !float.IsNaN(a) && !float.IsInfinity(a) && Math.Abs(a - b) < .00001f;
    }

    // One launch/Editor connection owns an independent map. Authored assets and local setup files stay intact.
    public sealed class Drive424UserSetup : MonoBehaviour, IDisposable
    {
        Perrinn424CarController car;
        Perrinn424Aerodynamics aero;
        DualMguTorqueMapAsset original, owned;
        Perrinn424RuntimeSetup fileSetup;
        bool fileEnabled;
        float originalVolume;
        bool volumeOwned;
        VPKinematicWheelCollider[] wheels;
        float[] originalShims;
        Drive424SuspensionSetup.State originalSuspension;
        float originalFlapPreload,originalFlapStiffness,originalFlapLimit;
        float originalFlap, originalTcSlip, originalTcStrength, originalBrakingSlip, originalBrakingStrength;
        Drive424DefaultSetup baseline;
        public static Drive424UserSetup Apply(GameObject target, Drive424UserSetupData data)
        {
            if (data == null) return null;
            data.Validate();
            var car = target.GetComponent<Perrinn424CarController>();
            var aero = target.GetComponentInChildren<Perrinn424Aerodynamics>();
            var original = car ? car.torqueMap as DualMguTorqueMapAsset : null;
            if (!car || !aero || !original || target.GetComponent<Drive424UserSetup>())
                throw new InvalidOperationException("The car cannot apply this setup.");
            var result = target.AddComponent<Drive424UserSetup>();
            result.car = car; result.aero = aero; result.original = original; result.originalFlap = aero.frontFlapStaticAngle;
            result.originalFlapPreload=aero.frontFlapDeflectionPreload;result.originalFlapStiffness=aero.frontFlapDeflectionStiffness;result.originalFlapLimit=aero.frontFlapDeflectionMax;
            result.originalTcSlip = car.tractionSlipTarget; result.originalTcStrength = car.tractionStrength;
            result.originalBrakingSlip=car.brakingSlipTarget;result.originalBrakingStrength=car.brakingStrength;
            result.originalVolume=AudioListener.volume;result.volumeOwned=true;
            result.fileSetup = target.GetComponent<Perrinn424RuntimeSetup>();
            result.fileEnabled = result.fileSetup && result.fileSetup.enabled;
            try {
                result.wheels = new[] { car.frontAxle.leftWheel as VPKinematicWheelCollider, car.frontAxle.rightWheel as VPKinematicWheelCollider,
                    car.rearAxle.leftWheel as VPKinematicWheelCollider, car.rearAxle.rightWheel as VPKinematicWheelCollider };
                for (int i = 0; i < 4; i++)
                    if (!result.wheels[i] || result.wheels[i].suspensionTravel == null) throw new InvalidOperationException("Car suspension unavailable.");
                result.originalSuspension = new Drive424SuspensionSetup.State(result.wheels);
                result.originalShims = new float[4];
                for (int i = 0; i < 4; i++) result.originalShims[i] = result.wheels[i].suspensionTravel.offset;
                if (result.fileSetup) result.fileSetup.enabled = false;
                result.owned = Instantiate(original); result.owned.hideFlags = HideFlags.DontSave;
                car.SetTorqueMap(result.owned);
                if (data.defaults != null) result.baseline = Drive424DefaultSetup.Attach(car, data.defaults);
                var map = result.owned.settings;
                map.hydraulicBrakeBalance = data.brake / 100f; map.powerBalanceDrive = data.drive / 100f;
                map.powerBalanceRegen = data.regen / 100f; map.powerBalanceOverrun = data.overrunBalance / 100f;
                map.throttleShape = data.throttle; map.brakeShape = data.pedal;
                map.packTorqueOverrun = data.overrunTorque; map.hydraulicBrakeGain = data.hydraulicGain;
                car.SetTorqueMap(result.owned); result.WriteFlap(data);
                car.tractionSlipTarget = data.tcSlipTarget; car.tractionStrength = data.tcStrength;
                car.brakingSlipTarget=data.brakingSlipTarget;car.brakingStrength=data.brakingStrength;
                AudioListener.volume=data.simulationVolume/100f;
                data.WriteSuspension(car);
                result.WriteShims(data);
                var observed = new Perrinn424RuntimeSetup.Setup();
                if (!Perrinn424RuntimeSetup.CaptureSetup(car, aero, observed) || !data.Matches(observed,car))
                    throw new InvalidOperationException("The car did not apply the selected setup.");
                return result;
            } catch { result.Dispose(); throw; }
        }
        public static Drive424UserSetup UpdateLive(GameObject target,Drive424UserSetupData data)
        {
            data.Validate();
            var current=target.GetComponent<Drive424UserSetup>();
            if(!current)return Apply(target,data);
            if(!current.car || !current.owned || current.car.torqueMap!=current.owned)
                throw new InvalidOperationException("The applied car setup is unavailable.");
            var car=current.car;var aero=current.aero;var map=current.owned.settings;
            var captured=new Perrinn424RuntimeSetup.Setup();
            if(Perrinn424RuntimeSetup.CaptureSetup(car,aero,captured) && data.Matches(captured,car)) {
                AudioListener.volume=data.simulationVolume/100f;return current;
            }
            var previous=new Drive424UserSetupData {schemaVersion=1,modelRevision=1,flap=aero.frontFlapStaticAngle,
                brake=map.hydraulicBrakeBalance*100,drive=map.powerBalanceDrive*100,regen=map.powerBalanceRegen*100,
                throttle=map.throttleShape,pedal=map.brakeShape,overrunTorque=map.packTorqueOverrun,
                overrunBalance=map.powerBalanceOverrun*100,hydraulicGain=map.hydraulicBrakeGain,tcSlipTarget=car.tractionSlipTarget,tcStrength=car.tractionStrength,brakingSlipTarget=car.brakingSlipTarget,brakingStrength=car.brakingStrength,simulationVolume=AudioListener.volume*100f,
                pushrodFront=Drive424SetupReader.PushrodShims(current.wheels[0],true),pushrodRear=Drive424SetupReader.PushrodShims(current.wheels[2],false)};
            previous.flapPreload=aero.frontFlapDeflectionPreload;previous.flapStiffness=-aero.frontFlapDeflectionStiffness;previous.flapDeflectionLimit=-aero.frontFlapDeflectionMax;
            previous.CaptureSuspension(new Drive424SetupReader(car) { FrontLeft=current.wheels[0], RearLeft=current.wheels[2] });
            var previousSuspension = new Drive424SuspensionSetup.State(current.wheels);
            var previousShims = new float[4];
            for (int i = 0; i < 4; i++) previousShims[i] = current.wheels[i].suspensionTravel.offset;
            try {
                current.Write(data);car.SetTorqueMap(current.owned);
                var observed=new Perrinn424RuntimeSetup.Setup();
                if(!Perrinn424RuntimeSetup.CaptureSetup(car,aero,observed) || !data.Matches(observed,car))
                    throw new InvalidOperationException("The car did not apply the selected setup.");
            } catch {
                current.Write(previous);
                previousSuspension.Restore();
                for (int i = 0; i < 4; i++) current.wheels[i].suspensionTravel.offset = previousShims[i];
                car.SetTorqueMap(current.owned);throw;
            }
            return current;
        }
        void Write(Drive424UserSetupData data)
        {
            var map=owned.settings;
            map.hydraulicBrakeBalance=data.brake/100;map.powerBalanceDrive=data.drive/100;map.powerBalanceRegen=data.regen/100;
            map.powerBalanceOverrun=data.overrunBalance/100;map.throttleShape=data.throttle;map.brakeShape=data.pedal;
            map.packTorqueOverrun=data.overrunTorque;map.hydraulicBrakeGain=data.hydraulicGain;WriteFlap(data);
            car.tractionSlipTarget=data.tcSlipTarget;car.tractionStrength=data.tcStrength;
            car.brakingSlipTarget=data.brakingSlipTarget;car.brakingStrength=data.brakingStrength;
            AudioListener.volume=data.simulationVolume/100f;
            data.WriteSuspension(car);
            WriteShims(data);
        }
        void WriteFlap(Drive424UserSetupData data) {
            aero.frontFlapStaticAngle=data.flap;aero.frontFlapDeflectionPreload=data.flapPreload;
            aero.frontFlapDeflectionStiffness=-data.flapStiffness;aero.frontFlapDeflectionMax=-data.flapDeflectionLimit;
        }
        void WriteShims(Drive424UserSetupData data)
        {
            for (int i = 0; i < 4; i++) wheels[i].suspensionTravel.offset = Drive424SuspensionSetup.PushrodOffset(i < 2 ? data.pushrodFront : data.pushrodRear,i < 2);
        }
        public void Dispose() { Restore(); DestroyImmediate(this); }
        void OnDestroy() => Restore();
        void Restore()
        {
            if (baseline) baseline.Dispose(); baseline = null;
            if(volumeOwned){AudioListener.volume=originalVolume;volumeOwned=false;}
            if (originalShims != null && wheels != null)
                for (int i = 0; i < 4; i++) if (wheels[i]) wheels[i].suspensionTravel.offset = originalShims[i];
            originalSuspension?.Restore();originalSuspension=null;
            originalShims = null; wheels = null;
            if (car && original) {
                car.SetTorqueMap(original);
                car.tractionSlipTarget=originalTcSlip;car.tractionStrength=originalTcStrength;
                car.brakingSlipTarget=originalBrakingSlip;car.brakingStrength=originalBrakingStrength;
                if (aero) {aero.frontFlapStaticAngle=originalFlap;aero.frontFlapDeflectionPreload=originalFlapPreload;
                    aero.frontFlapDeflectionStiffness=originalFlapStiffness;aero.frontFlapDeflectionMax=originalFlapLimit;}
            }
            if (fileSetup) fileSetup.enabled = fileEnabled;
            if (owned) DestroyImmediate(owned);
            owned = null; original = null; car = null; fileSetup = null;
        }
    }
}
