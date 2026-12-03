using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
namespace Perrinn.Drive424
{
    [Serializable] public sealed class SetupMenuDefinition {
        public string inputNote,accent,comparison,accentInk;
        public Color AccentInk=>ParseColour(accentInk);
        public Color Accent=>ParseColour(accent);
        public Color Comparison=>ParseColour(comparison);
        static Color ParseColour(string hex)=>new Color32(Convert.ToByte(hex.Substring(1,2),16),Convert.ToByte(hex.Substring(3,2),16),Convert.ToByte(hex.Substring(5,2),16),255);public SetupMenuPanel[] panels;public SetupMenuArea[] areas;public SetupMenuParameter[] parameters;public SetupMenuColour[] colours;public SetupMenuGraph[] graphs;
        public static readonly SetupMenuDefinition Shared=JsonUtility.FromJson<SetupMenuDefinition>(Drive424SetupMenuData.Json);
    }
    [Serializable] public sealed class SetupMenuPanel {public string id;public string[] ids;}
    [Serializable] public sealed class SetupMenuArea {public string id,name;public string[] explanations;}
    [Serializable] public sealed class SetupMenuColour {public string id,name,hex;}
    [Serializable] public sealed class SetupMenuParameter {
        public string id,area,name,unit,group,pairKey,axle,accessibleName;public float value,step,min,max;public int precision;public bool live,boolean;
        public string Format(float v)=>boolean?(v!=0?"On":"Off"):v.ToString("F"+precision,System.Globalization.CultureInfo.InvariantCulture);
    }
    [Serializable] public sealed class SetupMenuGraph {
        public string area,kind,xLabel,yLabel,context;public float xMin,xMax,yMin,yMax;public string[] names;public SetupMenuSeries[] series;
    }
    [Serializable] public sealed class SetupMenuSeries {public SetupMenuPoint[] points;}
    [Serializable] public sealed class SetupMenuPoint {public float x,y;public bool valid;}
    public sealed class Drive424CarSetupModel
    {
        public readonly Dictionary<string,float> Values=new Dictionary<string,float>();
        readonly Dictionary<string,float> loaded=new Dictionary<string,float>();
        string loadedColour;
        public Perrinn424CarController Car {get;private set;}
        public string Colour {get;private set;}="white";
        public string Error {get;private set;}
        public static event Action<Perrinn424CarController> Applying;
        public static void NotifyApplying(Perrinn424CarController car) => Applying?.Invoke(car);
        public bool Load(Perrinn424CarController car) {
            Values.Clear();Car=car;var reader=new Drive424SetupReader(car);
            if(!reader.Capture()){Error="Car setup unavailable.";return false;}
            Values.Clear();foreach(var d in SetupMenuDefinition.Shared.parameters)Values[d.id]=d.value;
            for(int i=0;i<Drive424SetupCatalogue.All.Length;i++)if(Values.ContainsKey(Drive424SetupCatalogue.All[i].Id))Values[Drive424SetupCatalogue.All[i].Id]=reader.Values[i];
            Colour=reader.ColourId;SnapshotLoaded();Error=null;return true;
        }
        void SnapshotLoaded() {loaded.Clear();foreach(var pair in Values)loaded[pair.Key]=pair.Value;loadedColour=Colour;}
        public bool RefreshRunning() {
            if(!Car)return false;var reader=new Drive424SetupReader(Car);if(!reader.Capture())return false;
            foreach(var d in SetupMenuDefinition.Shared.parameters) {
                int i=Array.FindIndex(Drive424SetupCatalogue.All,p=>p.Id==d.id);if(i<0)continue;
                if(!loaded.ContainsKey(d.id) || Math.Abs(Values[d.id]-loaded[d.id])<.0001f)Values[d.id]=reader.Values[i];
                loaded[d.id]=reader.Values[i];
            }
            if(Colour==loadedColour)Colour=reader.ColourId;loadedColour=reader.ColourId;return true;
        }
        public string DefaultRevision {get {var d=Car?Car.GetComponent<Drive424DefaultSetup>():null;return d && d.Data!=null?d.Data.revision:null;}}
        public void Step(SetupMenuParameter d,int direction) {
            if(!d.live || Math.Abs(direction)!=1)return;
            Values[d.id]=(float)Math.Round(Mathf.Clamp(Values[d.id]+d.step*direction,d.min,d.max),6);
        }
        public void SetColour(string id) {if(SetupMenuDefinition.Shared.colours.Any(c=>c.id==id))Colour=id;}
        public float Default(SetupMenuParameter d) {
            var defaults=Car?Car.GetComponent<Drive424DefaultSetup>():null;
            return defaults?defaults.Default(d.id,d.value):d.value;
        }
        public string DefaultColour {get {var defaults=Car?Car.GetComponent<Drive424DefaultSetup>():null;return defaults && defaults.Data!=null?defaults.Data.colourId:"white";}}
        public void Reset(string area) {
            var defaults=Car?Car.GetComponent<Drive424DefaultSetup>():null;
            foreach(var d in SetupMenuDefinition.Shared.parameters)if(d.area==area && d.live)Values[d.id]=defaults?defaults.Default(d.id,d.value):d.value;
            if(area=="overview")Colour=defaults && defaults.Data!=null?defaults.Data.colourId:"white";
        }
        public bool CanApply=>Car && Car.isActiveAndEnabled;
        public Drive424UserSetupData Data() => new Drive424UserSetupData {schemaVersion=1,modelRevision=1,
            flapPreload=Values["flapPreload"],flapStiffness=Values["flapStiffness"],flapDeflectionLimit=Values["flapDeflectionLimit"],
            flap=Values["flap"],brake=Values["brake"],drive=Values["drive"],regen=Values["regen"],throttle=Values["throttle"],pedal=Values["pedal"],
            overrunTorque=Values["overrunTorque"],overrunBalance=Values["overrunBalance"],hydraulicGain=Values["hydraulicGain"],tcSlipTarget=Values["tcSlipTarget"],tcStrength=Values["tcStrength"],brakingSlipTarget=Values["brakingSlipTarget"],brakingStrength=Values["brakingStrength"],simulationVolume=Values["simulationVolume"],pushrodFront=Values["pushrodFront"],pushrodRear=Values["pushrodRear"],
            travelFront=Values["travelFront"],travelRear=Values["travelRear"],springFront=Values["springFront"],springRear=Values["springRear"],
            bumpStopFront=Values["bumpStopFront"],bumpStopRear=Values["bumpStopRear"],bumpRateFront=Values["bumpRateFront"],bumpRateRear=Values["bumpRateRear"]};
        public bool Apply() {
            if(!CanApply){Error="Car setup unavailable.";return false;}
            try {
                var reader=new Drive424SetupReader(Car);
                if(!reader.Capture())throw new InvalidOperationException("Car setup unavailable.");
                bool carChanged=reader.ColourId!=Colour || Drive424SetupCatalogue.All.Where(p=>p.Id!="simulationVolume")
                    .Any(p=>Values.ContainsKey(p.Id) && Math.Abs(Values[p.Id]-reader.Values[Array.IndexOf(Drive424SetupCatalogue.All,p)])>.0001f);
                if(carChanged)Applying?.Invoke(Car);
                Drive424UserSetup.UpdateLive(Car.gameObject,Data());
                if(Drive424CarPaint.Apply(Car.gameObject,Colour)==0)throw new InvalidOperationException("Car colour unavailable.");
                SnapshotLoaded();Error=null;return true;
            } catch(Exception e) {Error=e.Message;return false;}
        }
        public float SuspensionParameter(string key,bool baseline) {
            var d=SetupMenuDefinition.Shared.parameters.First(p=>p.id==key);
            return baseline?Default(d):Values[key];
        }
        public float SuspensionTravel(int series,bool baseline)=>SuspensionParameter(series==0?"travelFront":"travelRear",baseline);
        public float SuspensionSample(SetupMenuGraph graph,int series,float x,bool baseline) {
            string axle=series==0?"Front":"Rear";
            return (float)Drive424SetupMath.suspensionValue(x,SuspensionParameter("spring"+axle,baseline),graph.kind=="suspension-force",
                SuspensionTravel(series,baseline),SuspensionParameter("bumpStop"+axle,baseline),SuspensionParameter("bumpRate"+axle,baseline),0);
        }
        public float GraphXMax(SetupMenuGraph graph)=>graph.kind.StartsWith("suspension-")
            ?Mathf.Max(SuspensionTravel(0,false),SuspensionTravel(1,false),SuspensionTravel(0,true),SuspensionTravel(1,true)):graph.xMax;
        public float GraphYMax(SetupMenuGraph graph) {
            if(!graph.kind.StartsWith("suspension-"))return graph.yMax;
            float maximum=0,tick=graph.kind=="suspension-force"?5000:100;
            for(int s=0;s<2;s++)for(int b=0;b<2;b++)maximum=Mathf.Max(maximum,SuspensionSample(graph,s,SuspensionTravel(s,b==1),b==1));
            return Mathf.Max(tick,Mathf.Ceil(maximum/tick)*tick);
        }
        public float FlapParameter(string id,bool baseline) {
            var d=SetupMenuDefinition.Shared.parameters.First(p=>p.id==id);return baseline?Default(d):Values[id];
        }
        public float FlapDeflection(float load,bool baseline)=>(float)Drive424SetupMath.flapDeflection(load,
            FlapParameter("flapPreload",baseline),FlapParameter("flapStiffness",baseline),FlapParameter("flapDeflectionLimit",baseline));
        public float Sample(SetupMenuGraph graph,int series,float x) {
            switch(graph.kind) {
                case "driver-response":return (float)Math.Abs(Drive424SetupMath.shaped(x/100,Values))*100;
                case "driver-balance":return (float)Drive424SetupMath.balance(x/100,Values,0);
                case "aero-flex":return FlapDeflection(x,false);
                case "aero":return (float)Drive424SetupMath.flapAngle(x,Values);
                case "suspension-rate":case "suspension-force":return SuspensionSample(graph,series,x,false);
                default:return graph.series[series].points.OrderBy(p=>Math.Abs(p.x-x)).First().y;
            }
        }
    }
}
