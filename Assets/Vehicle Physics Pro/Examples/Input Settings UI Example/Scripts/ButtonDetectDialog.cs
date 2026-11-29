//--------------------------------------------------------------
//      Vehicle Physics Pro: advanced vehicle physics kit
//          Copyright © 2011-2020 Angel Garcia "Edy"
//        http://vehiclephysics.com | @VehiclePhysics
//--------------------------------------------------------------

// ButtonDetectDialog: detect controls for button actions


using UnityEngine;
using UnityEngine.UI;
using VehiclePhysics.InputManagement;
using System;
using System.Collections.Generic;
using VersionCompatibility;


namespace VehiclePhysics.UI
{

public class ButtonDetectDialog : InputDetectionDialogBase
	{
	public UnityKey cancelKey = UnityKey.Escape;

	[Header("UI")]
	public Text deviceText;
	public Text controlText;
	[Space(5)]
	public Image buttonImage;
	[Space(5)]
	public Button okButton;
	public Button cancelButton;
	public Button restartButton;


	[NonSerialized] public Func<DeviceDefinition,ControlDefinition,string> validation;
    [NonSerialized] public Func<DeviceDefinition, ControlDefinition, bool> detectionFilter;
    public Text conflictText;
    public string Conflict {get;private set;}
    public void ValidateDetected() {
        Conflict=m_detected?validation?.Invoke(device,control):null;
        UITools.SetText(conflictText,Conflict??"");
        if(okButton)okButton.interactable=m_detected && Conflict==null;
    }
    InputButton m_testButton = new InputButton("Test Button");
	bool m_detected = false;
    DeviceDefinition polledDevice = new DeviceDefinition();
    ControlDefinition polledControl = new ControlDefinition();


	void OnEnable ()
		{
		UITools.AddListener(okButton, OnAccept);
		UITools.AddListener(cancelButton, OnCancel);
		UITools.AddListener(restartButton, OnRestart);
		OnRestart();
		}


	void OnDisable ()
		{
		UITools.RemoveListener(okButton, OnAccept);
		UITools.RemoveListener(cancelButton, OnCancel);
		UITools.RemoveListener(restartButton, OnRestart);

		// Our temporary binding doesn't count against this as the action
		// is not part of any registered user.

		InputManager.instance.CloseUnusedDevices();

		// Clear it anyways to remove innecessary references

		m_testButton.bindings.Clear();
		m_testButton.BindingsUpdate();
		}


	void Update ()
		{
		if (InputManager.instance.DetectPressedControl(ref polledControl, ref polledDevice))
			{
            DetectButton(polledDevice, polledControl);
            // Detection mutates its ref arguments. Keep later samples independent
            // of the selected control, including samples the dialog ignores.
            if (ReferenceEquals(device, polledDevice)) polledDevice = new DeviceDefinition();
            if (ReferenceEquals(control, polledControl)) polledControl = new ControlDefinition();

			// Control detection procedure

			InputManager.instance.TakeControlSnapshot();
			}

		// Update image

		UITools.SetImageFill(buttonImage, m_testButton.Pressed()? 1.0f : 0.0f);

		// Detect Esc
        if(okButton)okButton.interactable=m_detected && Conflict==null;

		if (UnityInput.GetKeyDownUnfiltered(cancelKey))
			OnCancel();
		}


    // Polling and buffered presses share binding creation, conflict checks and confirmation.
    public void DetectButton(DeviceDefinition detectedDevice, ControlDefinition detectedControl)
    {
        if (detectedControl.type == ControlType.Analog
            || detectionFilter != null && !detectionFilter(detectedDevice, detectedControl)
            || m_testButton.FindBinding(detectedDevice, detectedControl) != null) return;
        device = detectedDevice; control = detectedControl;
        m_testButton.bindings.Clear();
        InputManager.instance.CreateBinding(m_testButton, device, control);
        InputManager.instance.RefreshActionBindings(m_testButton);
        control.ReplaceDeviceId("");
        string deviceName = device.Match(StandardDeviceProvider.defaultDeviceDefinition) ? "Keyboard" : device.name;
        UITools.SetText(deviceText, deviceName);
        UITools.SetText(controlText, control.name);
        m_detected = true;
        ValidateDetected();
    }


	// Listeners


	void OnRestart ()
		{
		UITools.SetText(deviceText, "Detecting...");
		UITools.SetText(controlText, "");
		UITools.SetImageFill(buttonImage, 0.0f);

		m_testButton.bindings.Clear();
		m_testButton.BindingsUpdate();
		InputManager.instance.OpenAllDevices();
		InputManager.instance.TakeControlSnapshot();

		m_detected = false;Conflict=null;UITools.SetText(conflictText,"");
		assigned = false;
		if (okButton != null) okButton.interactable = false;
		}


	void OnCancel ()
		{
		this.gameObject.SetActive(false);
		}


	void OnAccept ()
		{
		ValidateDetected();
        if(!m_detected || Conflict!=null)return;
		assigned = true;
		if (m_testButton.activeBindings.Count > 0)
			settings = m_testButton.activeBindings[0].ReadSettings();

		this.gameObject.SetActive(false);
		}
	}
}
