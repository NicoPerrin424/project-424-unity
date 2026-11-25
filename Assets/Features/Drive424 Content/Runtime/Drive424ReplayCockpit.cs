using System;
using System.Collections.Generic;
using System.Globalization;
using Perrinn424;
using UnityEngine;
using UnityEngine.UI;
using VehiclePhysics;
namespace Perrinn.Drive424
{
    // Reuse the one authored render-texture UI. Remote clones still have no
    // input, hardware, recording, canvas or camera behaviours of their own.
    public sealed class Drive424ReplayCockpit : IDisposable
    {
        readonly OnboardHudDisplay hud;
        readonly DashboardDisplay dash;
        readonly bool hudEnabled,dashEnabled;
        readonly Dictionary<Renderer,bool> meshes=new Dictionary<Renderer,bool>();
        readonly Perrinn424.FPSCounter fps=new Perrinn424.FPSCounter();
        int fpsFrame=-1;
        Perrinn424CarController followed;
        public Drive424ReplayCockpit(Perrinn424CarController source)
        {
            hud=source.GetComponentInChildren<OnboardHudDisplay>(true);
            dash=source.GetComponentInChildren<DashboardDisplay>(true);
            if(hud){hudEnabled=hud.enabled;hud.enabled=false;}
            if(dash){dashEnabled=dash.enabled;dash.enabled=false;}
        }
        public void Follow(Perrinn424CarController car)
        {
            if(followed==car)return;
            foreach(var pair in meshes)if(pair.Key)pair.Key.enabled=pair.Value;
            meshes.Clear();followed=car;
            if(!car)return;
            // These meshes sample the original car's authored UI render textures.
            foreach(var part in car.GetComponentsInChildren<Transform>(true)) {
                if(part.name!="Onshape HUD" && part.name!="424 Mini Dashboard")continue;
                foreach(var renderer in part.GetComponentsInChildren<Renderer>(true)) {
                    meshes[renderer]=renderer.enabled;renderer.enabled=true;
                }
            }
        }
        public void Tick(Drive424PairProtocol.State state)
        {
            RefreshFrameRate();
            if(!followed)return;
            if(hud) {
                Set(hud.throttle,Mathf.RoundToInt(Mathf.Clamp01(state.throttle/10000f)*100).ToString());
                Set(hud.brake,Mathf.RoundToInt(Mathf.Clamp01(state.brake/10000f)*100).ToString());
                Set(hud.batteryTemperature,"--");Set(hud.referenceLap,"--:--.---");
                Set(hud.recordedDate,"--");Set(hud.idealLap,"--:--.---");
            }
            if(dash) {
                float speed=state.velocity.magnitude;
                Set(dash.speedMps,speed.ToString("0",CultureInfo.InvariantCulture));
                Set(dash.speedKph,(speed*3.6f).ToString("0",CultureInfo.InvariantCulture));
                Set(dash.gear,state.gear==2?"D":state.gear==0?"R":"N");
                Set(dash.timeDifference,"--.--");Set(dash.totalElecPower,"--");
                Set(dash.batterySOC,"--");Set(dash.batteryCapacity,"--");
                if(dash.deltaBar)dash.deltaBar.enabled=false;
                if(dash.deltaZeroMarker)dash.deltaZeroMarker.enabled=false;
                if(dash.frontPowerCutImage)dash.frontPowerCutImage.enabled=false;
                if(dash.rearPowerCutImage)dash.rearPowerCutImage.enabled=false;
                if(dash.collisionDisplay)dash.collisionDisplay.SetActive(false);
                if(dash.normalDisplay)dash.normalDisplay.SetActive(true);
                if(dash.drsImage)dash.drsImage.color=new Color32(255,255,255,followed.data.Get(Channel.Custom,Perrinn424Data.DrsPosition)>0?(byte)255:(byte)0);
                if(dash.autopilotImage)dash.autopilotImage.color=Color.clear;
            }
        }
        public void RefreshFrameRate()
        {
            if(fpsFrame==Time.frameCount)return;fpsFrame=Time.frameCount;fps.Update();
            if(hud)Set(hud.framesPerSecond,fps.Current>0?fps.Current.ToString("0",CultureInfo.InvariantCulture):"--");
        }
        static void Set(Text label,string value){if(label)label.text=value;}
        public void Dispose()
        {
            Follow(null);
            if(hud){hud.enabled=hudEnabled;}
            if(dash){dash.enabled=dashEnabled;}
        }
    }
}
