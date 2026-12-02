using System;
using Perrinn424;
using Perrinn424.UI;
using UnityEngine;
using VehiclePhysics;
using Object = UnityEngine.Object;

namespace Perrinn.Drive424
{
    // One session-owned display follows the selected simulated replay car.
    // The parked driving car keeps its original display and telemetry history.
    public sealed class Drive424ReplayTelemetry : IDisposable
    {
        readonly VPTelemetryDisplay originalDisplay;
        readonly VPTelemetryTools originalTools;
        readonly TelemetryUIIntegration[] integrations;
        readonly bool shortcuts;
        readonly GameObject root;
        readonly VPTelemetryDisplay display;
        readonly VPTelemetryTools tools;
        readonly string providerSettings;
        readonly bool batteryTelemetry;
        Perrinn424CarController followed;
        VPTelemetryProvider provider;
        BatteryTelemetryProvider battery;
        Perrinn424.SpeedEstimatorSystem.KFSpeedEstimatorTelemetryProvider estimator;
        bool disposed;

        public Drive424ReplayTelemetry(Perrinn424CarController source)
        {
            originalDisplay=source.GetComponentInChildren<VPTelemetryDisplay>(true);
            originalTools=source.GetComponentInChildren<VPTelemetryTools>(true);
            if(!originalDisplay || !originalTools)return;
            var all=Object.FindObjectsOfType<TelemetryUIIntegration>(true);
            integrations=Array.FindAll(all,item=>item.telemetryDisplay==originalDisplay && item.telemetryTools==originalTools);
            var sourceProvider=source.GetComponentInChildren<VPTelemetryProvider>(true);
            if(sourceProvider && sourceProvider.isActiveAndEnabled && sourceProvider.emitTelemetry)
                providerSettings=JsonUtility.ToJson(sourceProvider);
            var sourceBattery=source.GetComponentInChildren<BatteryTelemetryProvider>(true);
            batteryTelemetry=sourceBattery && sourceBattery.isActiveAndEnabled && sourceBattery.emitTelemetry;
            root=new GameObject("Replay telemetry display");root.SetActive(false);
            display=root.AddComponent<VPTelemetryDisplay>();
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(originalDisplay),display);
            display.enabled=originalDisplay.enabled;
            tools=root.AddComponent<VPTelemetryTools>();
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(originalTools),tools);
            tools.enabled=originalTools.enabled;
            // Viewing replay never creates a second CSV writer or telemetry log.
            tools.writeToCsv=false;tools.enableTelemetryLog=false;
            shortcuts=originalDisplay.keyboardShortcuts;
            originalDisplay.showDisplay=false;originalDisplay.keyboardShortcuts=false;
            originalTools.showChannelList=false;
            foreach(var integration in integrations){integration.telemetryDisplay=display;integration.telemetryTools=tools;}
        }

        public void Follow(Perrinn424CarController car)
        {
            if(disposed || !root || followed==car)return;
            root.SetActive(false);
            if(provider)Object.DestroyImmediate(provider);
            if(battery)Object.DestroyImmediate(battery);
            if(estimator)Object.DestroyImmediate(estimator);
            followed=car;
            // Detach before a replay actor is destroyed, including seeks and gaps.
            root.transform.SetParent(car?car.transform:null,false);
            if(!car)return;
            if(providerSettings!=null){
                provider=root.AddComponent<VPTelemetryProvider>();
                JsonUtility.FromJsonOverwrite(providerSettings,provider);
            }
            // Resolve the battery on this car; never copy a source component reference.
            if(batteryTelemetry && car.GetComponentInChildren<Battery>(true))battery=root.AddComponent<BatteryTelemetryProvider>();
            if(car.GetComponentInChildren<Perrinn424.SpeedEstimatorSystem.KFSpeedEstimator>(true))
                estimator=root.AddComponent<Perrinn424.SpeedEstimatorSystem.KFSpeedEstimatorTelemetryProvider>();
            root.SetActive(true);
        }

        public void Dispose()
        {
            if(disposed)return;
            Follow(null);disposed=true;
            if(!root)return;
            foreach(var integration in integrations)if(integration){integration.telemetryDisplay=originalDisplay;integration.telemetryTools=originalTools;}
            if(originalDisplay){originalDisplay.showDisplay=display.showDisplay;originalDisplay.keyboardShortcuts=shortcuts;originalDisplay.currentTemplate=display.currentTemplate;}
            if(originalTools){originalTools.showChannelList=tools.showChannelList;originalTools.filter=tools.filter;}
            Object.DestroyImmediate(root);
        }
    }
}
