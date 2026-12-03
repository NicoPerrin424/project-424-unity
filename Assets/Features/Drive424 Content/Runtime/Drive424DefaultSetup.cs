using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using VehiclePhysics;

namespace Perrinn.Drive424
{
    [Serializable] public sealed class Drive424DefaultSetupData
    {
        public int schemaVersion = 1, modelRevision = 1;
        public string revision, colourId;
        public float[] values;
        public string[] overrideIds;
        public void Validate()
        {
            if(values!=null && (values.Length==Drive424DefaultCatalogue.All.Length-9 || values.Length==Drive424DefaultCatalogue.All.Length-3)) {
                int old=values.Length;Array.Resize(ref values,Drive424DefaultCatalogue.All.Length);
                for(int i=old;i<values.Length;i++)values[i]=Drive424DefaultCatalogue.All[i].Default;
            }
            if (schemaVersion != 1 || modelRevision != 1 || revision == null || revision.Length != 64
                || revision.Any(c => !"0123456789abcdef".Contains(c)) || values == null || values.Length != Drive424DefaultCatalogue.All.Length
                || Array.IndexOf(Drive424AppearanceData.ColourIds, colourId) < 0 || overrideIds == null || overrideIds.Length > 32
                || overrideIds.Distinct().Count() != overrideIds.Length) throw new InvalidDataException("Unsupported PERRINN defaults.");
            foreach (string id in overrideIds)
                if (id != "carColour" && !Drive424DefaultCatalogue.All.Any(d => d.Id == id && d.Personal))
                    throw new InvalidDataException("Invalid personal setup field.");
            for (int i = 0; i < values.Length; i++) {
                var d = Drive424DefaultCatalogue.All[i]; float v = values[i];
                if (float.IsNaN(v) || float.IsInfinity(v) || v < d.Min || v > d.Max || d.Boolean && v != 0 && v != 1
                    || new[] {"tcSlipTarget","brakingSlipTarget","pushrodFront","pushrodRear","travelFront","travelRear","bumpStopFront","bumpStopRear","numberOfModules"}.Contains(d.Id) && v % 1 != 0
                    || new[] {"tcStrength","brakingStrength"}.Contains(d.Id) && v % 25 != 0)
                    throw new InvalidDataException("Invalid PERRINN default.");
            }
            float V(string id) => values[Drive424DefaultCatalogue.Index(id)];
            float sprung = V("totalMass") - 2 * V("unsprungFront") - 2 * V("unsprungRear");
            float front = V("totalMass") * V("weightDistribution") / 100 - 2 * V("unsprungFront");
            if (sprung <= 0 || front < 0 || front > sprung || V("powerRampEnd") < V("powerRampStart")
                || new[] {"batteryCapacity","moduleHeatCapacity","motorFrontSpeed","motorRearSpeed","tyreFrontnominalLoad","tyreRearnominalLoad"}.Any(id => V(id) <= 0))
                throw new InvalidDataException("Invalid PERRINN defaults.");
        }
    }

    // Owned by Drive424UserSetup. Mutates runtime instances only and restores every affected value.
    public sealed class Drive424DefaultSetup : MonoBehaviour
    {
        public Drive424DefaultSetupData Data { get; private set; }
        public string Error { get; private set; }
        Perrinn424CarController car;
        Drive424SetupReader reader;
        TireDataContainerBase originalFront, originalRear;
        TireDataStandardAsset front, rear;
        float[] original;
        PhysicalState originalPhysics;
        sealed class PhysicalState
        {
            readonly Vector3 position, center, tensor;
            readonly float mass;
            readonly Drive424SuspensionSetup.State suspension;
            readonly float[] unsprung, springs;
            public PhysicalState(Drive424SetupReader r) {
                var body=r.Car.GetComponent<Rigidbody>();position=r.Car.centerOfMass.localPosition;
                center=body.centerOfMass;tensor=body.inertiaTensor;mass=body.mass;
                var wheels=new[]{r.FrontLeft,r.FrontRight,r.RearLeft,r.RearRight};
                suspension=new Drive424SuspensionSetup.State(wheels);
                unsprung=Array.ConvertAll(wheels,w=>w.unsprungMass);springs=Array.ConvertAll(wheels,w=>w.suspensionDamper.springRate);
            }
            public void Restore(Drive424SetupReader r) {
                r.Car.centerOfMass.localPosition=position;var body=r.Car.GetComponent<Rigidbody>();
                suspension.Restore();
                body.mass=mass;body.centerOfMass=center;body.inertiaTensor=tensor;
                var wheels=new[]{r.FrontLeft,r.FrontRight,r.RearLeft,r.RearRight};
                for(int i=0;i<4;i++){wheels[i].unsprungMass=unsprung[i];wheels[i].suspensionDamper.springRate=springs[i];}
            }
        }
        readonly HashSet<string> personal = new HashSet<string>();
        public static Drive424DefaultSetup Attach(Perrinn424CarController car, Drive424DefaultSetupData data)
        {
            data.Validate();
            var owned = car.gameObject.AddComponent<Drive424DefaultSetup>();
            owned.car = car; owned.reader = new Drive424SetupReader(car);
            try {
                if (!owned.reader.Capture()) throw new InvalidOperationException("Car setup unavailable.");
                owned.original = owned.reader.Values.Take(Drive424DefaultCatalogue.All.Length).ToArray();
                owned.originalPhysics = new PhysicalState(owned.reader);
                owned.originalFront = car.frontTires; owned.originalRear = car.rearTires;
                owned.front = Instantiate(car.frontTires as TireDataStandardAsset);
                owned.rear = Instantiate(car.rearTires as TireDataStandardAsset);
                owned.front.hideFlags = owned.rear.hideFlags = HideFlags.DontSave;
                car.SetSetupTyres(owned.front, owned.rear);
                owned.Write(data);
                return owned;
            } catch { owned.Dispose(); throw; }
        }
        void Write(Drive424DefaultSetupData data)
        {
            data.Validate();
            if (!reader.Capture()) throw new InvalidOperationException("Car setup unavailable.");
            Drive424DefaultCatalogue.Write(reader, data.values);
            car.SetTorqueMap(car.torqueMap); car.SetSetupTyres(front, rear);
            Data = data;
            personal.Clear(); foreach (string id in data.overrideIds) personal.Add(id);
            Error = null;
        }
        public float Default(string id, float fallback)
        {
            int i = Drive424DefaultCatalogue.Index(id);
            return Data != null && i >= 0 ? Data.values[i] : fallback;
        }
        public void UpdateDefaults(Drive424DefaultSetupData next)
        {
            next.Validate(); if (Data != null && next.revision == Data.revision) return;
            if (!reader.Capture()) throw new InvalidOperationException("Car setup unavailable.");
            var previous = Data; var before = reader.Values.Take(Drive424DefaultCatalogue.All.Length).ToArray();
            var previousPhysics = new PhysicalState(reader);
            string colour = reader.ColourId;
            var merged = (float[])next.values.Clone();
            bool changed = false;
            for (int i = 0; i < merged.Length; i++) {
                var d = Drive424DefaultCatalogue.All[i];
                if (d.Personal && (personal.Contains(d.Id) || previous != null && !Near(before[i], previous.values[i]))) merged[i] = before[i];
                if (d.Id != "simulationVolume" && !Near(merged[i], before[i])) changed = true;
            }
            string paint = personal.Contains("carColour") || previous != null && colour != previous.colourId ? colour : next.colourId;
            if (paint != colour) changed = true;
            try {
                if (changed) Drive424CarSetupModel.NotifyApplying(car);
                Drive424DefaultCatalogue.Write(reader, merged);
                car.SetTorqueMap(car.torqueMap); car.SetSetupTyres(front, rear);
                Drive424CarPaint.Apply(car.gameObject, paint);
                if (!reader.Capture() || merged.Where((v,i) => !Near(reader.Values[i], v)).Any())
                    throw new InvalidOperationException("PERRINN defaults unavailable.");
                Data = next; Error = null;
            } catch {
                Drive424DefaultCatalogue.Write(reader, before); car.SetTorqueMap(car.torqueMap); car.SetSetupTyres(front, rear);
                previousPhysics.Restore(reader);
                Drive424CarPaint.Apply(car.gameObject, colour); Data = previous; Error = "PERRINN defaults unavailable.";
                throw;
            }
        }
        static bool Near(float a,float b) => Math.Abs(a-b) <= Math.Max(.0001f,Math.Abs(b)*.000001f);
        public static void WriteChassis(Drive424SetupReader c,float total,float frontShare,float frontUnsprung,float rearUnsprung)
        {
            var body = c.Car.GetComponent<Rigidbody>();
            bool unchanged=Near(total,c.TotalMass) && Near(frontShare,c.WeightDistribution)
                && c.FrontLeft.unsprungMass==frontUnsprung && c.FrontRight.unsprungMass==frontUnsprung
                && c.RearLeft.unsprungMass==rearUnsprung && c.RearRight.unsprungMass==rearUnsprung;
            body.inertiaTensor = c.Car.inertia.inertiaTensor;
            if(unchanged)return;
            c.FrontLeft.unsprungMass = c.FrontRight.unsprungMass = frontUnsprung;
            c.RearLeft.unsprungMass = c.RearRight.unsprungMass = rearUnsprung;
            float sprung = total - 2 * frontUnsprung - 2 * rearUnsprung;
            float front = (Z(c.FrontLeft.designReferences.wheelCenter,c.Car.transform) + Z(c.FrontRight.designReferences.wheelCenter,c.Car.transform)) * .5f;
            float rear = (Z(c.RearLeft.designReferences.wheelCenter,c.Car.transform) + Z(c.RearRight.designReferences.wheelCenter,c.Car.transform)) * .5f;
            var position = c.Car.centerOfMass.localPosition;
            position.z = rear + (front - rear) * (total * frontShare / 100 - 2 * frontUnsprung) / sprung;
            c.Car.centerOfMass.localPosition = position;
            body.mass = sprung;
            body.centerOfMass = c.Car.transform.InverseTransformPoint(c.Car.centerOfMass.position);
            body.inertiaTensor = c.Car.inertia.inertiaTensor;
        }
        static float Z(Transform node,Transform root)
        {
            Vector3 point=Vector3.zero;
            while(node && node!=root){point=node.localRotation*Vector3.Scale(node.localScale,point)+node.localPosition;node=node.parent;}
            return point.z;
        }
        public void Dispose() { Restore(); DestroyImmediate(this); }
        void OnDestroy() => Restore();
        void Restore()
        {
            if (car && original != null && reader.Capture()) {
                Drive424DefaultCatalogue.Write(reader, original);
                originalPhysics?.Restore(reader);
                car.SetTorqueMap(car.torqueMap);
            }
            if (car && originalFront && originalRear) car.SetSetupTyres(originalFront, originalRear);
            if (front) DestroyImmediate(front); if (rear) DestroyImmediate(rear);
            original = null; car = null; front = rear = null;
        }
    }
}
