//--------------------------------------------------------------
//      Vehicle Physics Pro: advanced vehicle physics kit
//          Copyright © 2011-2020 Angel Garcia "Edy"
//        http://vehiclephysics.com | @VehiclePhysics
//--------------------------------------------------------------

// InputDetectionDialogBase: common elements for input detection dialogs


using UnityEngine;
using VehiclePhysics.InputManagement;
using System;
using System.Collections.Generic;
using VersionCompatibility;


namespace VehiclePhysics.UI
{

public class InputDetectionDialogBase : MonoBehaviour
	{
	[NonSerialized] public bool assigned = false;
	[NonSerialized] public DeviceDefinition device = new DeviceDefinition();
	[NonSerialized]	public ControlDefinition control = new ControlDefinition();
	[NonSerialized] public List<(string key, string value)> settings = new List <(string key, string value)>();

    DeviceDefinition polledDevice = new DeviceDefinition();
    ControlDefinition polledControl = new ControlDefinition();

    protected static bool IsPointerControl(DeviceDefinition candidateDevice, ControlDefinition candidateControl)
    {
        if (!candidateDevice.Match(StandardDeviceProvider.defaultDeviceDefinition)
            || candidateControl.type != ControlType.Binary) return false;
        var key = StandardInputDevice.GetUnityKeyFromButton(candidateControl.id0);
        return key == UnityKey.Mouse0 || key == UnityKey.Mouse1 || key == UnityKey.Mouse2;
    }

    // One existing hardware sample per frame. Detach its mutable ref arguments
    // before another poll, so ignored pointer input cannot alter a saved candidate.
    protected bool TryDetectControl(out DeviceDefinition candidateDevice, out ControlDefinition candidateControl)
    {
        candidateDevice = default; candidateControl = default;
        var manager = InputManager.instance;
        if (!manager.DetectPressedControl(ref polledControl, ref polledDevice)) return false;
        candidateDevice = polledDevice; candidateControl = polledControl;
        polledDevice = new DeviceDefinition(); polledControl = new ControlDefinition();
        manager.TakeControlSnapshot();
        return !IsPointerControl(candidateDevice, candidateControl);
    }
	}
}
