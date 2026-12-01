//--------------------------------------------------------------
//      Vehicle Physics Pro: advanced vehicle physics kit
//          Copyright © 2011-2020 Angel Garcia "Edy"
//        http://vehiclephysics.com | @VehiclePhysics
//--------------------------------------------------------------

// PedalDetectDialog: detect controls for slider actions


using UnityEngine;
using UnityEngine.UI;
using VehiclePhysics.InputManagement;
using System;
using System.Collections.Generic;
using VersionCompatibility;


namespace VehiclePhysics.UI
{

public class PedalDetectDialog : InputDetectionDialogBase
	{
	public UnityKey cancelKey = UnityKey.Escape;

	[Header("UI")]
	public Text deviceText;
	public Text controlText;
	public Text minValueText;
	public Text maxValueText;
	[Space(5)]
	public Image pedalImage;
	[Space(5)]
	public Button okButton;
	public Button cancelButton;
	public Button restartButton;
	public Button reverseButton;
	public Button lessDeadZoneButton;
	public Button moreDeadZoneButton;
	public Text deadZoneText;
	int m_deadZonePercent;


	InputSlider m_testSlider = new InputSlider("Test Slider");
	bool m_detected = false;
	bool m_reversed = false;
	int m_minValue = 0;
	int m_maxValue = 0;
	int m_direction = 0;


	void OnEnable ()
		{
		EnsureReverseButton();
		UITools.AddListener(reverseButton, OnReverse);
		UITools.AddListener(lessDeadZoneButton, OnLessDeadZone);
		UITools.AddListener(moreDeadZoneButton, OnMoreDeadZone);
		UITools.AddListener(okButton, OnAccept);
		UITools.AddListener(cancelButton, OnCancel);
		UITools.AddListener(restartButton, OnRestart);
		OnRestart();
		}


	void OnDisable ()
		{
		UITools.RemoveListener(reverseButton, OnReverse);
		UITools.RemoveListener(lessDeadZoneButton, OnLessDeadZone);
		UITools.RemoveListener(moreDeadZoneButton, OnMoreDeadZone);
		UITools.RemoveListener(okButton, OnAccept);
		UITools.RemoveListener(cancelButton, OnCancel);
		UITools.RemoveListener(restartButton, OnRestart);

		// Our temporary binding doesn't count against this as the action
		// is not part of any registered user.

		InputManager.instance.CloseUnusedDevices();

		// Clear it anyways to remove innecessary references

		m_testSlider.bindings.Clear();
		m_testSlider.BindingsUpdate();
		}


	void Update ()
		{
		if (TryDetectControl(out var candidateDevice, out var candidateControl))
			{
			if (m_testSlider.FindBinding(candidateDevice, candidateControl) == null)
				{
				device = candidateDevice; control = candidateControl;
				// Create a binding for the detected control

				m_testSlider.bindings.Clear();
				InputManager.instance.CreateBinding(m_testSlider, device, control);
				InputManager.instance.RefreshActionBindings(m_testSlider);

				// Report control and name

				control.ReplaceDeviceId("");
				string deviceName = device.Match(StandardDeviceProvider.defaultDeviceDefinition)? "Keyboard" : device.name;
				UITools.SetText(deviceText, deviceName);
				UITools.SetText(controlText, control.name);

				// This input is a slider. Set sensitivity/gravity if used with non-analog controls.

				if (control.type != ControlType.Analog)
					{
					SetBindingValue("sensitivity", 3.0f);
					SetBindingValue("gravity", 1000.0f);
					}

				// Initial values

				m_minValue = RawValue();
				m_reversed = false;
				m_deadZonePercent = 0;
				m_direction = 0;
				m_detected = true;
				}

			// Control detection procedure

			}

		if (m_detected)
			{
			UpdateBinding();

			// Monitor min / max values in analog controls

			bool isAnalog = control.type == ControlType.Analog;
			if (isAnalog)
				{
				if (m_direction == 0)
					{
					// Detect direction

					float minDiff = 32767 * InputManager.analogPressedThreshold;

					m_maxValue = RawValue();
					if (Mathf.Abs(m_maxValue - m_minValue) > minDiff)
						m_direction = m_maxValue > m_minValue? 1 : -1;
					}
				else
					{
					int rawValue = RawValue();

					if (m_direction > 0)
						{
						if (rawValue > m_maxValue) m_maxValue = rawValue;
						if (rawValue < m_minValue) m_minValue = rawValue;
						}
					else
						{
						if (rawValue < m_maxValue) m_maxValue = rawValue;
						if (rawValue > m_minValue) m_minValue = rawValue;
						}

					ApplyRange();

					UITools.SetText(minValueText, m_minValue.ToString());
					UITools.SetText(maxValueText, m_maxValue.ToString());
					}
				}

			UITools.SetVisible(minValueText, isAnalog && m_direction != 0);
			UITools.SetVisible(maxValueText, isAnalog && m_direction != 0);

			// Update image

			if (isAnalog && m_direction == 0)
				UITools.SetImageFill(pedalImage, 0.0f);
			else
				UITools.SetImageFill(pedalImage, m_testSlider.Value());
			}

		RefreshPedalControls();

		// Detect Esc
		if (okButton != null)
			okButton.interactable = CanAccept();

		if (UnityInput.GetKeyDownUnfiltered(cancelKey))
			OnCancel();
		}


	// Utility


	int RawValue ()
		{
		if (m_testSlider.activeBindings.Count > 0)
			return m_testSlider.activeBindings[0].RawValue();
		else
			return 0;
		}


	void UpdateBinding ()
		{
		if (m_testSlider.activeBindings.Count > 0)
			m_testSlider.activeBindings[0].Update();
		}


	void SetBindingValue (string name, float value)
		{
		if (m_testSlider.activeBindings.Count > 0)
			m_testSlider.activeBindings[0].SetFloat(name, value);
		}


	void SetBindingValue (string name, int value)
		{
		if (m_testSlider.activeBindings.Count > 0)
			m_testSlider.activeBindings[0].SetInt(name, value);
		}


	void SetBindingValue (string name, bool value)
		{
		if (m_testSlider.activeBindings.Count > 0)
			m_testSlider.activeBindings[0].SetBool(name, value);
		}


	// Keep old prefab dialogs usable as well as the desktop/VR rebuilt view.

	void EnsureReverseButton ()
		{
		if (reverseButton != null || restartButton == null) return;
		reverseButton = Instantiate(restartButton, transform);
		reverseButton.name = "Reverse direction";
		reverseButton.onClick = new Button.ButtonClickedEvent();
		UITools.SetText(reverseButton.GetComponentInChildren<Text>(), "Reverse direction");
		var rect = (RectTransform)reverseButton.transform;
		rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, 0);
		rect.anchoredPosition = new Vector2(0, 64);
		rect.sizeDelta = new Vector2(210, 30);
		}


	bool CanReverse ()
		{
		return m_detected && control.type == ControlType.Analog && m_direction != 0
			&& m_testSlider.activeBindings.Count > 0;
		}


	void ApplyRange ()
		{
		// Reverse the existing endpoints; never change the raw range tracking direction.
		int released = m_reversed ? m_maxValue : m_minValue;
		int pressed = m_reversed ? m_minValue : m_maxValue;
		// Trim only the released end, preserving full pedal output and existing binding storage.
		SetBindingValue("min", Mathf.RoundToInt(Mathf.Lerp(released, pressed, m_deadZonePercent / 100f)));
		SetBindingValue("max", pressed);
		}


	void RefreshPedalControls ()
		{
		bool ready = CanReverse();
		if (reverseButton != null) reverseButton.interactable = ready;
		if (lessDeadZoneButton != null) lessDeadZoneButton.interactable = ready && m_deadZonePercent > 0;
		if (moreDeadZoneButton != null) moreDeadZoneButton.interactable = ready && m_deadZonePercent < 20;
		UITools.SetText(deadZoneText, "Dead zone  " + m_deadZonePercent + "%");
		}


	void OnLessDeadZone () { ChangeDeadZone(-1); }
	void OnMoreDeadZone () { ChangeDeadZone(1); }


	void ChangeDeadZone (int step)
		{
		if (!CanReverse()) return;
		m_deadZonePercent = Mathf.Clamp(m_deadZonePercent + step, 0, 20);
		ApplyRange();
		UpdateBinding();
		UITools.SetImageFill(pedalImage, m_testSlider.Value());
		RefreshPedalControls();
		}


	void OnReverse ()
		{
		if (!CanReverse()) return;
		m_reversed = !m_reversed;
		ApplyRange();
		UpdateBinding();
		UITools.SetImageFill(pedalImage, m_testSlider.Value());
		}


	// Listeners


	void OnRestart ()
		{
		UITools.SetText(deviceText, "Detecting...");
		UITools.SetText(controlText, "");
		UITools.SetImageFill(pedalImage, 0.0f);
		UITools.SetVisible(maxValueText, false);
		UITools.SetVisible(minValueText, false);

		m_testSlider.bindings.Clear();
		m_testSlider.BindingsUpdate();
		InputManager.instance.OpenAllDevices();
		InputManager.instance.TakeControlSnapshot();

		m_direction = 0;
		m_reversed = false;
		m_deadZonePercent = 0;
		RefreshPedalControls();
		assigned = false;
		if (okButton != null) okButton.interactable = false;
		m_detected = false;
		}


	void OnCancel ()
		{
		this.gameObject.SetActive(false);
		}


	bool CanAccept() => m_detected && (control.type != ControlType.Analog || m_direction != 0);

	void OnAccept ()
		{
		if (!CanAccept()) return;
		assigned = true;
		if (m_testSlider.activeBindings.Count > 0)
			settings = m_testSlider.activeBindings[0].ReadSettings();

		this.gameObject.SetActive(false);
		}
	}
}
