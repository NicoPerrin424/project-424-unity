using System;
using System.Collections;
using System.IO;
using Perrinn424.SpeedEstimatorSystem;
using UnityEngine;
using VehiclePhysics;
using Object=UnityEngine.Object;

namespace Perrinn.Drive424
{
    // Explicit offline release check: one synthetic car, no recording downloads,
    // account connection, log writer or hardware control. Never runs in normal use.
    public static class Drive424ReplayVerification
    {
        [Serializable] sealed class Report
        {
            public bool success,paused,seekReset,drivingRestored;
            public int samples,finiteSlipSamples;
            public float maximumEstimatedSpeed,maximumFrontCut,maximumRearCut;
        }

        public static IEnumerator Run(string output)
        {
            Directory.CreateDirectory(output);
            var source=Object.FindObjectOfType<Perrinn424CarController>();
            if(!source)throw new InvalidOperationException("Replay verification needs a driving car.");
            var original=source.GetComponentInChildren<KFSpeedEstimator>(true);
            var display=source.GetComponentInChildren<VPTelemetryDisplay>(true);
            var origin=source.transform.position;var rotation=source.transform.rotation;
            bool visible=display && display.showDisplay;
            if(display){display.showDisplay=true;display.currentTemplate=Array.FindIndex(display.templates,t=>t && t.name=="Slip Control");}
            var report=new Report();
            Drive424ReplayActors actors=null;
            float oldScale=Time.timeScale;
            double begin=Time.timeAsDouble;
            uint sequence=0;
            try
            {
                actors=new Drive424ReplayActors(source,"offline-release-check",()=>false);
                foreach(float rate in new[]{1f,.5f,2f})
                {
                    Time.timeScale=rate;
                    double end=Time.timeAsDouble+.75;
                    float deadline=Time.realtimeSinceStartup+15;
                    while(Time.timeAsDouble<end && Time.realtimeSinceStartup<deadline && report.samples<900)
                    {
                        Feed(actors,origin,rotation,begin,++sequence);
                        var car=actors.SelectedCar.GetComponent<Perrinn424CarController>();
                        var estimator=car.GetComponentInChildren<KFSpeedEstimator>();
                        if(!estimator || estimator.vehicle!=car || estimator==original)
                            throw new InvalidOperationException("Replay estimator is not car-local.");
                        if(car.telemetry.GetChannelIndex("KFEstimatedSpeed")<0
                            || car.telemetry.GetChannelIndex("KFEstimatedSlipRatioFront")<0
                            || car.telemetry.GetChannelIndex("KFEstimatedSlipRatioRear")<0)
                            throw new InvalidOperationException("Replay estimator channels are unavailable.");
                        report.samples++;
                        report.maximumEstimatedSpeed=Mathf.Max(report.maximumEstimatedSpeed,estimator.KFSpeed);
                        report.maximumFrontCut=Mathf.Max(report.maximumFrontCut,car.FrontPowerCutFraction);
                        report.maximumRearCut=Mathf.Max(report.maximumRearCut,car.RearPowerCutFraction);
                        estimator.GetEstimatedAxleSlip(out float front,out float rear);
                        if(Finite(front) && Finite(rear))report.finiteSlipSamples++;
                        yield return null;
                    }
                    if(Time.timeAsDouble<end)throw new InvalidOperationException("Replay verification work bound reached.");
                }
                Time.timeScale=0;
                var followed=actors.SelectedCar.GetComponentInChildren<KFSpeedEstimator>();
                float frozen=followed.KFSpeed;
                for(int frame=0;frame<3;frame++){Feed(actors,origin,rotation,begin,++sequence);yield return null;}
                report.paused=followed.KFSpeed==frozen;
                ScreenCapture.CaptureScreenshot(Path.Combine(output,"replay-slip.png"));yield return null;yield return null;
                actors.Reset();Feed(actors,origin,rotation,begin,++sequence);
                var fresh=actors.SelectedCar.GetComponentInChildren<KFSpeedEstimator>();
                report.seekReset=!followed && fresh && fresh.KFSpeed==0 && fresh.EstimatedLapDistance==0;
            }
            finally
            {
                actors?.Dispose();Time.timeScale=oldScale;
                if(display)display.showDisplay=visible;
            }
            report.drivingRestored=source.GetComponentInChildren<KFSpeedEstimator>(true)==original && !source.paused;
            report.success=report.samples>5 && report.finiteSlipSamples>5 && report.maximumEstimatedSpeed>2
                && report.paused && report.seekReset && report.drivingRestored;
            File.WriteAllText(Path.Combine(output,"replay-slip.json"),JsonUtility.ToJson(report,true));
            if(!report.success)throw new InvalidOperationException("Replay speed/slip release verification failed.");
        }

        static bool Finite(float value)=>!float.IsNaN(value) && !float.IsInfinity(value);
        static void Feed(Drive424ReplayActors actors,Vector3 origin,Quaternion rotation,double begin,uint sequence)
        {
            double elapsed=Time.timeAsDouble-begin;long at=1000+(long)(elapsed*1000);
            var state=new Drive424PairProtocol.State {timed=true,sequence=sequence,sourceTime=100+elapsed,
                simulationRate=1,position=origin+rotation*Vector3.forward*(15+(float)elapsed*25),rotation=rotation,
                velocity=rotation*Vector3.forward*25,throttle=7000,gear=2};
            actors.Feed(new Drive424RecordingData.Frame {at=at,state=state},
                new Drive424RecordedDriver {id="offline-car",slot=0,name="Replay check",bot=true,colourId="white"},at);
            actors.Tick(at,Time.timeScale==0);
        }
    }
}
