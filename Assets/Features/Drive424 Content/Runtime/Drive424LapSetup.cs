using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Perrinn424;
using UnityEngine;
namespace Perrinn.Drive424
{
    [Serializable]
    public sealed class Drive424LapSetup
    {
        public int schemaVersion=1, modelRevision=1;
        public string colourId;
        public Perrinn424RuntimeSetup.Setup runtimeSetup;
        public float reverseGearLimiter;
        public static Drive424LapSetup Capture(Perrinn424CarController car,Drive424SetupReader reader) {
            var values=new Perrinn424RuntimeSetup.Setup();
            if (!Perrinn424RuntimeSetup.CaptureSetup(car,reader.Aero,values)) return null;
            return new Drive424LapSetup {colourId=reader.ColourId,runtimeSetup=values,reverseGearLimiter=car.reverseGearLimiter};
        }
        public bool Matches(Perrinn424RuntimeSetup.Setup current,float reverse,string colour) =>
            runtimeSetup!=null && runtimeSetup.Matches(current) && reverseGearLimiter==reverse && colourId==colour;
        public string Fingerprint() {
            if (schemaVersion!=1 || modelRevision!=1 || runtimeSetup==null) return null;
            int colour=Array.IndexOf(Drive424AppearanceData.ColourIds,colourId);if(colour<0)return null;
            var s=runtimeSetup;
            var values=new[] {s.comZLocation,s.packTorqueOverrun,s.powerBalanceDrive,s.powerBalanceOverrun,s.powerBalanceRegen,
                s.throttlePedalShape,s.brakePedalShape,s.hydraulicBrakeGain,s.hydraulicBrakeBalance,s.frontFlapAngleStatic,
                s.frontFlapAngleDRS,s.frontFlapSczAtZeroDeg,s.frontFlapSczPerDeg,s.frontFlapDeflectionPreload,
                s.frontFlapDeflectionStiffness,s.frontFlapDeflectionMax,reverseGearLimiter};
            using(var bytes=new MemoryStream(128)) using(var writer=new BinaryWriter(bytes)) {
                writer.Write(Encoding.ASCII.GetBytes("Drive424AppliedSetup/v1\n"));writer.Write(modelRevision);writer.Write((byte)colour);
                foreach(float value in values){if(!Finite(value))return null;writer.Write(value==0?0f:value);}
                using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes.ToArray())).Replace("-","").ToLowerInvariant();
            }
        }
        static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        static bool Range(float v,float min,float max) => Finite(v) && v>=min && v<=max;
        public static bool Permitted(Drive424OfficialSetup baseline,Perrinn424RuntimeSetup.Setup observed,float reverse) {
            if(baseline?.runtimeSetup==null || observed==null || baseline.reverseGearLimiter!=reverse)return false;
            var d=baseline.runtimeSetup;var s=observed;
            return s.comZLocation==d.comZLocation && s.frontFlapAngleDRS==d.frontFlapAngleDRS
                && s.frontFlapSczAtZeroDeg==d.frontFlapSczAtZeroDeg && s.frontFlapSczPerDeg==d.frontFlapSczPerDeg
                && s.frontFlapDeflectionPreload==d.frontFlapDeflectionPreload
                && s.frontFlapDeflectionStiffness==d.frontFlapDeflectionStiffness && s.frontFlapDeflectionMax==d.frontFlapDeflectionMax
                && Range(s.frontFlapAngleStatic,-10,10) && Range(s.hydraulicBrakeBalance,0,1)
                && Range(s.powerBalanceDrive,0,1) && Range(s.powerBalanceOverrun,0,1) && Range(s.powerBalanceRegen,0,1)
                && Range(s.throttlePedalShape,1,2) && Range(s.brakePedalShape,1,2)
                && Range(s.packTorqueOverrun,-1000,0) && Range(s.hydraulicBrakeGain,0,200);
        }
    }
}
