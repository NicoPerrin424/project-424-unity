using System;
using Perrinn424;
using UnityEngine;
using VehiclePhysics;

namespace Perrinn.Drive424
{
    // Shared by the HUD and recorder. All numeric getters are generated, typed and allocation-free.
    public sealed class Drive424SetupReader
    {
        public readonly Perrinn424CarController Car;
        public Perrinn424Aerodynamics Aero { get; private set; }
        public Battery Battery { get; private set; }
        public DualMguTorqueMap.Settings Map { get; private set; }
        public TireFrictionStandard.Settings FrontTyres { get; private set; }
        public TireFrictionStandard.Settings RearTyres { get; private set; }
        public VPKinematicWheelCollider FrontLeft, FrontRight, RearLeft, RearRight;
        public static float Axle(float left,float right,float baseline) => Math.Abs(left-baseline)>.00001f?left:right;
        // Normalise only float32 metre/mm roundoff; retain real off-step changes for validation.
        public static float PushrodShims(VPKinematicWheelCollider wheel) {
            if (!wheel || wheel.suspensionTravel == null) return float.NaN;
            float mm = wheel.suspensionTravel.offset * 1000f, whole = Mathf.Round(mm);
            return Mathf.Abs(mm - whole) < .0001f ? whole : mm;
        }
        public static bool PushrodShimsMatch(Perrinn424CarController car, float front, float rear) =>
            car && PushrodShims(car.frontAxle.leftWheel as VPKinematicWheelCollider) == front
                && PushrodShims(car.frontAxle.rightWheel as VPKinematicWheelCollider) == front
                && PushrodShims(car.rearAxle.leftWheel as VPKinematicWheelCollider) == rear
                && PushrodShims(car.rearAxle.rightWheel as VPKinematicWheelCollider) == rear;
        public readonly float[] Values = new float[Drive424SetupCatalogue.All.Length];
        public string ColourId { get; private set; } = "white";
        public bool FrozenMatches { get; private set; }
        public string Error { get; private set; }
        Rigidbody body;
        Renderer paint;
        int paintSlot;
        bool paintResolved;
        Color basePaint, lastPaint;
        string lastColour;
        readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
        static readonly Color[] Palette = MakePalette();
        static Color[] MakePalette() {
            var colors = new Color[Drive424AppearanceData.ColourIds.Length];
            for (int i=0;i<colors.Length;i++) colors[i]=new Drive424AppearanceData { colourId=Drive424AppearanceData.ColourIds[i] }.Paint;
            return colors;
        }
        public Drive424SetupReader(Perrinn424CarController car) { Car=car;body=car?car.GetComponent<Rigidbody>():null; }
        public float TotalMass => body.mass + FrontLeft.unsprungMass
            + FrontRight.unsprungMass + RearLeft.unsprungMass + RearRight.unsprungMass;
        public float WeightDistribution {
            get {
                float frontZ=(ChassisZ(FrontLeft.designReferences.wheelCenter)+ChassisZ(FrontRight.designReferences.wheelCenter))*.5f;
                float rearZ=(ChassisZ(RearLeft.designReferences.wheelCenter)+ChassisZ(RearRight.designReferences.wheelCenter))*.5f;
                float sprung=body.mass;
                return (sprung*(ChassisZ(Car.centerOfMass)-rearZ)/(frontZ-rearZ)
                    + FrontLeft.unsprungMass+FrontRight.unsprungMass)/TotalMass*100f;
            }
        }
        // Compose only the chassis-relative hierarchy: world coordinates lose precision around the circuit.
        float ChassisZ(Transform reference) {
            Vector3 point=Vector3.zero;
            while (reference && reference!=Car.transform) {
                point=reference.localRotation*Vector3.Scale(reference.localScale,point)+reference.localPosition;
                reference=reference.parent;
            }
            return reference ? point.z : float.NaN;
        }
        public bool Capture() {
            if (!Car) return Fail("car");
            if (!Aero) Aero=Car.GetComponentInChildren<Perrinn424Aerodynamics>(true);
            if (!Battery) Battery=Car.GetComponentInChildren<Battery>(true);
            Map=(Car.torqueMap as DualMguTorqueMapAsset)?.settings;
            FrontTyres=(Car.frontTires as TireDataStandardAsset)?.tireSettings;
            RearTyres=(Car.rearTires as TireDataStandardAsset)?.tireSettings;
            FrontLeft=Car.frontAxle.leftWheel as VPKinematicWheelCollider; FrontRight=Car.frontAxle.rightWheel as VPKinematicWheelCollider;
            RearLeft=Car.rearAxle.leftWheel as VPKinematicWheelCollider; RearRight=Car.rearAxle.rightWheel as VPKinematicWheelCollider;
            if (!Aero || !Battery || Map==null || FrontTyres==null || RearTyres==null || !Car.centerOfMass
                || !body || !FrontLeft || !FrontRight
                || !RearLeft || !RearRight) return Fail("dependencies: aero="+(bool)Aero+", battery="+(bool)Battery+", map="+(Map!=null)+", tyres="+(FrontTyres!=null && RearTyres!=null)+", wheels="+(bool)FrontLeft+","+(bool)FrontRight+","+(bool)RearLeft+","+(bool)RearRight);
            FrozenMatches=SameAxle(FrontLeft,FrontRight)
                && SameAxle(RearLeft,RearRight);
            for (int i=0;i<Values.Length;i++) {
                var entry=Drive424SetupCatalogue.All[i];
                float value=entry.Read(this);
                if (float.IsNaN(value) || float.IsInfinity(value)) return Fail(entry.Id);
                Values[i]=value;
                if (!entry.Permitted && !entry.Matches(value)) FrozenMatches=false;
            }
            ColourId=ReadPaint(); Error=null; return true;
        }
        static bool SameAxle(VPKinematicWheelCollider left, VPKinematicWheelCollider right) => left.unsprungMass==right.unsprungMass
            && left.suspensionDamper.springRate==right.suspensionDamper.springRate
            && left.suspensionTravel.offset==right.suspensionTravel.offset
            && left.suspensionTravel.distance==right.suspensionTravel.distance
            && left.suspensionTravel.bumpStop==right.suspensionTravel.bumpStop
            && left.suspensionDamper.bumpStopRate==right.suspensionDamper.bumpStopRate
            && left.suspensionDamper.preloadDistance==0 && right.suspensionDamper.preloadDistance==0;
        bool Fail(string reason="value") { Error="Setup unavailable: "+reason; FrozenMatches=false; return false; }
        string ReadPaint() {
            if (!paintResolved) {
                paintResolved=true;
                foreach (var renderer in Car.GetComponentsInChildren<Renderer>(true)) {
                    var materials=renderer.sharedMaterials;
                    for (int i=0;i<materials.Length;i++) if (materials[i] && materials[i].name=="CAD White" && materials[i].HasProperty("_Color")) {
                        paint=renderer;paintSlot=i;basePaint=materials[i].GetColor("_Color");break;
                    }
                    if (paint) break;
                }
            }
            if (!paint) return "white";
            properties.Clear();paint.GetPropertyBlock(properties,paintSlot);
            var value=properties.isEmpty ? basePaint : properties.GetColor("_Color");
            if (value==Color.clear || Close(value,basePaint)) return "white";
            if (lastColour!=null && Close(value,lastPaint)) return lastColour;
            lastPaint=value;
            for (int i=0;i<Palette.Length;i++) if (Close(value,Palette[i])) return lastColour=Drive424AppearanceData.ColourIds[i];
            return lastColour="#"+ColorUtility.ToHtmlStringRGB(value);
        }
        static bool Close(Color a,Color b) => Mathf.Abs(a.r-b.r)<.0001f && Mathf.Abs(a.g-b.g)<.0001f && Mathf.Abs(a.b-b.b)<.0001f;
    }
}
