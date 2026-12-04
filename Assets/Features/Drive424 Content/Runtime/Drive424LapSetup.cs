using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Perrinn424;
using UnityEngine;
namespace Perrinn.Drive424
{
    [Serializable]
    public sealed class Drive424LapSetup : Drive424SuspensionSetup
    {
        public int schemaVersion=1, modelRevision=1;
        public string colourId;
        public Perrinn424RuntimeSetup.Setup runtimeSetup;
        public float reverseGearLimiter;
        public float tcSlipTarget=10f,tcStrength=100f;
        public float brakingSlipTarget=10f,brakingStrength=100f;
        public float pushrodFront=40f,pushrodRear=55f;
        public static Drive424LapSetup Capture(Perrinn424CarController car,Drive424SetupReader reader) {
            var values=new Perrinn424RuntimeSetup.Setup();
            if (!Perrinn424RuntimeSetup.CaptureSetup(car,reader.Aero,values)) return null;
            var result = new Drive424LapSetup {schemaVersion=5,pushrodFront=Drive424SetupReader.PushrodShims(reader.FrontLeft,true),pushrodRear=Drive424SetupReader.PushrodShims(reader.RearLeft,false),brakingSlipTarget=car.brakingSlipTarget,brakingStrength=car.brakingStrength,tcSlipTarget=car.tractionSlipTarget,tcStrength=car.tractionStrength,colourId=reader.ColourId,runtimeSetup=values,reverseGearLimiter=car.reverseGearLimiter};
            result.CaptureSuspension(reader);return result;
        }
        public bool Matches(Perrinn424RuntimeSetup.Setup current,float reverse,string colour,float slipTarget=10f,float strength=100f,float brakingTarget=10f,float brakingAuthority=100f, float frontShims=40f,float rearShims=55f, Perrinn424CarController car=null) =>
            (schemaVersion < 5 || SuspensionMatches(car)) && (schemaVersion < 4 || pushrodFront==frontShims && pushrodRear==rearShims) && tcSlipTarget==slipTarget && tcStrength==strength && brakingSlipTarget==brakingTarget && brakingStrength==brakingAuthority && runtimeSetup!=null && runtimeSetup.Matches(current) && reverseGearLimiter==reverse && colourId==colour;
        public string Fingerprint() {
            if ((schemaVersion!=1 && schemaVersion!=2 && schemaVersion!=3 && schemaVersion!=4 && schemaVersion!=5) || modelRevision!=1 || runtimeSetup==null) return null;
            int colour=Array.IndexOf(Drive424AppearanceData.ColourIds,colourId);if(colour<0)return null;
            var s=runtimeSetup;
            var values=new[] {s.comZLocation,s.packTorqueOverrun,s.powerBalanceDrive,s.powerBalanceOverrun,s.powerBalanceRegen,
                s.throttlePedalShape,s.brakePedalShape,s.hydraulicBrakeGain,s.hydraulicBrakeBalance,s.frontFlapAngleStatic,
                s.frontFlapAngleDRS,s.frontFlapSczAtZeroDeg,s.frontFlapSczPerDeg,s.frontFlapDeflectionPreload,
                s.frontFlapDeflectionStiffness,s.frontFlapDeflectionMax,reverseGearLimiter};
            if(schemaVersion>=2 && (!Range(tcSlipTarget,1,30) || !Range(tcStrength,0,200)))return null;
            if(schemaVersion>=2) {Array.Resize(ref values,values.Length+2);values[values.Length-2]=tcSlipTarget;values[values.Length-1]=tcStrength;}
            if(schemaVersion>=3) {
                if(!Slip(tcSlipTarget,tcStrength) || !Slip(brakingSlipTarget,brakingStrength))return null;
                Array.Resize(ref values,values.Length+2);values[values.Length-2]=brakingSlipTarget;values[values.Length-1]=brakingStrength;
            }
            if(schemaVersion>=4) {
                if(!Shims(pushrodFront,pushrodRear))return null;
                Array.Resize(ref values,values.Length+2);values[values.Length-2]=pushrodFront;values[values.Length-1]=pushrodRear;
            }
            if(schemaVersion==5) {
                try {ValidateSuspension();} catch(InvalidDataException) {return null;}
                var extra=SuspensionValues();int length=values.Length;Array.Resize(ref values,length+extra.Length);Array.Copy(extra,0,values,length,extra.Length);
            }
            using(var bytes=new MemoryStream(128)) using(var writer=new BinaryWriter(bytes)) {
                writer.Write(Encoding.ASCII.GetBytes("Drive424AppliedSetup/v"+schemaVersion+"\n"));writer.Write(modelRevision);writer.Write((byte)colour);
                foreach(float value in values){if(!Finite(value))return null;writer.Write(value==0?0f:value);}
                using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes.ToArray())).Replace("-","").ToLowerInvariant();
            }
        }
        static bool Shims(float front,float rear) => Range(front,25,55) && front%1==0 && Range(rear,40,70) && rear%1==0;
        static bool Slip(float target,float authority) => Range(target,5,20) && target%1==0 && Range(authority,0,100) && authority%25==0;
        static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        static bool Range(float v,float min,float max) => Finite(v) && v>=min && v<=max;
        public static bool Permitted(Drive424OfficialSetup baseline,Perrinn424RuntimeSetup.Setup observed,float reverse,float slipTarget=10f,float strength=100f,float brakingTarget=10f,float brakingAuthority=100f,int schemaVersion=4, float frontShims=40f,float rearShims=55f) {
            if(baseline?.runtimeSetup==null || observed==null || baseline.reverseGearLimiter!=reverse)return false;
            var d=baseline.runtimeSetup;var s=observed;
            return (schemaVersion<4 || Shims(frontShims,rearShims)) && (schemaVersion<3 ? Range(slipTarget,1,30) && Range(strength,0,200) : Slip(slipTarget,strength) && Slip(brakingTarget,brakingAuthority)) && s.comZLocation==d.comZLocation && s.frontFlapAngleDRS==d.frontFlapAngleDRS
                && s.frontFlapSczAtZeroDeg==d.frontFlapSczAtZeroDeg && s.frontFlapSczPerDeg==d.frontFlapSczPerDeg
                && (schemaVersion>=5 ? Range(s.frontFlapDeflectionPreload,0,3000) && Range(s.frontFlapDeflectionStiffness,-.05f,0) && Range(s.frontFlapDeflectionMax,-15,0)
                    : s.frontFlapDeflectionPreload==d.frontFlapDeflectionPreload && s.frontFlapDeflectionStiffness==d.frontFlapDeflectionStiffness && s.frontFlapDeflectionMax==d.frontFlapDeflectionMax)
                && Range(s.frontFlapAngleStatic,-10,10) && Range(s.hydraulicBrakeBalance,0,1)
                && Range(s.powerBalanceDrive,0,1) && Range(s.powerBalanceOverrun,0,1) && Range(s.powerBalanceRegen,0,1)
                && Range(s.throttlePedalShape,1,2) && Range(s.brakePedalShape,1,2)
                && Range(s.packTorqueOverrun,-1000,0) && Range(s.hydraulicBrakeGain,0,200);
        }
    }
}
