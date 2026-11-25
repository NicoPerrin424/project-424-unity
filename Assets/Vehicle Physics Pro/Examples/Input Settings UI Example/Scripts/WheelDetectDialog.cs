//--------------------------------------------------------------
//      Vehicle Physics Pro: advanced vehicle physics kit
//          Copyright © 2011-2020 Angel Garcia "Edy"
//        http://vehiclephysics.com | @VehiclePhysics
//--------------------------------------------------------------

// WheelDetectDialog: detect controls for axis actions


using UnityEngine;
using UnityEngine.UI;
using VehiclePhysics.InputManagement;
using System;
using System.Collections.Generic;
using VersionCompatibility;


namespace VehiclePhysics.UI
{

public class WheelDetectDialog : InputDetectionDialogBase
	{
	public UnityKey cancelKey = UnityKey.Escape;

	[Header("UI")]
	public Text deviceText;
	public Text controlText;
	public Text minValueText;
	public Text maxValueText;
	[Space(5)]
	public Image wheelRightImage;
	public Image wheelLeftImage;
	[Space(5)]
	public Button okButton;
	public Button cancelButton;
	public Button restartButton;
	public Button reverseButton;
	public Button checkButton;
	public Text instructionText;
	public Text responseText;
	public string calibrationInstruction = "Turn fully right, then fully left.";

	readonly SteeringDirectionCheck m_check = new SteeringDirectionCheck();
	bool m_inverted;


	InputAxis m_testAxis = new InputAxis("Test Axis");
	DeviceDefinition m_tmpDevice = new DeviceDefinition();
	ControlDefinition m_tmpControl = new ControlDefinition();

	bool m_firstControlDetected = false;
	bool m_controlDetected = false;
	int m_minValue = 0;
	int m_maxValue = 0;
	int m_direction = 0;


	void OnEnable ()
		{
		EnsureFeedbackUI();
		UITools.AddListener(okButton, OnAccept);
		UITools.AddListener(cancelButton, OnCancel);
		UITools.AddListener(restartButton, OnRestart);
		UITools.AddListener(reverseButton, OnReverse);
		UITools.AddListener(checkButton, OnCheck);
		OnRestart();
		}


	void OnDisable ()
		{
		UITools.RemoveListener(okButton, OnAccept);
		UITools.RemoveListener(cancelButton, OnCancel);
		UITools.RemoveListener(restartButton, OnRestart);
		UITools.RemoveListener(reverseButton, OnReverse);
		UITools.RemoveListener(checkButton, OnCheck);

		// Our temporary binding doesn't count against this as the action
		// is not part of any registered user.

		InputManager.instance.CloseUnusedDevices();

		// Clear it anyways to remove innecessary references

		m_testAxis.bindings.Clear();
		m_testAxis.BindingsUpdate();
		}


	void Update ()
		{
		if (!m_check.Active && InputManager.instance.DetectPressedControl(ref m_tmpControl, ref m_tmpDevice))
			{
			if (m_testAxis.FindBinding(m_tmpDevice, m_tmpControl) == null)
				{
				switch (m_tmpControl.type)
					{
					case ControlType.Analog:
						{
						m_testAxis.bindings.Clear();
						InputManager.instance.CreateBinding(m_testAxis, m_tmpDevice, m_tmpControl);
						InputManager.instance.RefreshActionBindings(m_testAxis);

						device = m_tmpDevice;
						control = m_tmpControl;
						m_controlDetected = true;
						m_firstControlDetected = false;

						// Initial values

						m_minValue = RawValue();
						m_direction = 0;
						break;
						}

					case ControlType.Dpad:
						{
						// Accept new dpad control if (OR, in order):
						//	- No control currently detected
						//	- Currently detected control is not dpad
						//	- Currently detected control is dpad but from other device
						//	- Currently detected control is dpad in same device, but either is a different dpad or its direction doesn't overlap with current dpad direction

						if (!m_controlDetected || control.type != ControlType.Dpad || !device.Match(m_tmpDevice) || !control.Match(m_tmpControl))
							{
							m_testAxis.bindings.Clear();
							InputManager.instance.CreateBinding(m_testAxis, m_tmpDevice, m_tmpControl);
							InputManager.instance.RefreshActionBindings(m_testAxis);
							SetBindingValue("sensitivity", 2.0f);
							SetBindingValue("gravity", 3.5f);
							SetBindingValue("snap", false);

							device = m_tmpDevice;
							control = m_tmpControl;
							m_controlDetected = true;
							m_firstControlDetected = false;
							}
						break;
						}

					case ControlType.Binary:
						{
						// Accept new binary control if (OR, in order):
						//	- No control currently detected (may have detected first control already)
						//	- Currently detected control is not binary
						//	- Currently detected control is binary but from other device
						//	- Currently detected control is binary in same device with 2 ids, but the new id doesn't match any of them

						if (!m_controlDetected || control.type != ControlType.Binary || !device.Match(m_tmpDevice) || !control.Match(m_tmpControl))
							{
							// Detecting either first control, or second control in different device:
							// -> assume the first control is for direction RIGHT.
							// -> id1 is set to the latest button to prevent the axis to cancel itself when first control is id0.

							if (!m_firstControlDetected || !device.Match(m_tmpDevice))
								{
								m_testAxis.bindings.Clear();
								m_tmpControl.id1 = 149;
								InputManager.instance.CreateBinding(m_testAxis, m_tmpDevice, m_tmpControl);
								InputManager.instance.RefreshActionBindings(m_testAxis);
								SetBindingValue("sensitivity", 2.0f);
								SetBindingValue("gravity", 3.5f);
								SetBindingValue("snap", false);

								device = m_tmpDevice;
								control = m_tmpControl;
								control.ReplaceDeviceId("");
								control.name = $"{control.name},";

								m_controlDetected = false;
								m_firstControlDetected = true;
								}
							else
								{
								// Second control in same device: use as second id in currently detected binary control.
								// Detection completed (binary with 2 id).

								if (device.Match(m_tmpDevice))
									{
									m_tmpControl.ReplaceDeviceId("");
									control.dualBinary = true;
									control.id1 = m_tmpControl.id0;
									control.name = $"{control.name}{m_tmpControl.name}";
									SetBindingControl(control);

									m_firstControlDetected = false;
									m_controlDetected = true;
									}
								}
							}
						break;
						}
					}

				m_inverted = false;
				// Show device and control names

				if (m_controlDetected || m_firstControlDetected)
					{
					control.ReplaceDeviceId("");
					string deviceName = device.Match(StandardDeviceProvider.defaultDeviceDefinition)? "Keyboard" : device.name;
					UITools.SetText(deviceText, deviceName);
					UITools.SetText(controlText, control.name);
					}
				}

			// Control detection procedure

			InputManager.instance.TakeControlSnapshot();
			}

		if (m_controlDetected || m_firstControlDetected)
			{
			// Monitor min / max values in analog controls

			bool isAnalog = control.type == ControlType.Analog;
			if (isAnalog && !m_check.Active)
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
						SetBindingValue("min", m_minValue);
						SetBindingValue("max", m_maxValue);
						m_inverted = false;
						SetBindingValue("invert", m_inverted);
						}
					else
						{
						if (rawValue < m_maxValue) m_maxValue = rawValue;
						if (rawValue > m_minValue) m_minValue = rawValue;
						SetBindingValue("min", m_maxValue);
						SetBindingValue("max", m_minValue);
						m_inverted = true;
						SetBindingValue("invert", m_inverted);
						}

					UITools.SetText(minValueText, "Left");
					UITools.SetText(maxValueText, "Right");
					}
				}

			UITools.SetVisible(minValueText, isAnalog && m_direction != 0);
			UITools.SetVisible(maxValueText, isAnalog && m_direction != 0);

			}

		UpdateBinding();
		float response = m_testAxis.Value();
		m_check.Sample(response);
		RefreshFeedback(response);

		if (UnityInput.GetKeyDownUnfiltered(cancelKey))
			OnCancel();
		}


	// Utility


	int RawValue ()
		{
		if (m_testAxis.activeBindings.Count > 0)
			return m_testAxis.activeBindings[0].RawValue();
		else
			return 0;
		}


	void UpdateBinding ()
		{
		if (m_testAxis.activeBindings.Count > 0)
			m_testAxis.activeBindings[0].Update();
		}


	void SetBindingValue (string name, float value)
		{
		if (m_testAxis.activeBindings.Count > 0)
			m_testAxis.activeBindings[0].SetFloat(name, value);
		}


	void SetBindingValue (string name, int value)
		{
		if (m_testAxis.activeBindings.Count > 0)
			m_testAxis.activeBindings[0].SetInt(name, value);
		}


	void SetBindingValue (string name, bool value)
		{
		if (m_testAxis.activeBindings.Count > 0)
			m_testAxis.activeBindings[0].SetBool(name, value);
		}


	void SetBindingControl (ControlDefinition control)
		{
		if (m_testAxis.activeBindings.Count > 0)
			m_testAxis.activeBindings[0].control = control;
		}


	// Listeners


	void OnRestart ()
		{
		UITools.SetText(deviceText, "Detecting...");
		UITools.SetText(controlText, "");
		UITools.SetImageFill(wheelRightImage, 0.0f);
		UITools.SetImageFill(wheelLeftImage, 0.0f);
		UITools.SetVisible(maxValueText, false);
		UITools.SetVisible(minValueText, false);

		m_testAxis.bindings.Clear();
		m_testAxis.BindingsUpdate();
		InputManager.instance.OpenAllDevices();
		InputManager.instance.TakeControlSnapshot();

		m_direction = 0;
		m_inverted = false;
		m_check.Reset();
		assigned = false;
		m_firstControlDetected = false;
		m_controlDetected = false;
		RefreshFeedback(0);
		if (okButton != null) okButton.interactable = false;
		}


	// The original prefab is also used without the desktop/VR presentation builder.
	void EnsureFeedbackUI ()
		{
		if (instructionText != null) return;
		var caption = transform.Find("Caption");
		if (caption != null) instructionText = caption.GetComponent<Text>();
		responseText = controlText;
		if (restartButton == null || reverseButton != null) return;
		reverseButton = Instantiate(restartButton, transform);
		reverseButton.name = "Reverse direction";
		reverseButton.onClick = new Button.ButtonClickedEvent();
		UITools.SetText(reverseButton.GetComponentInChildren<Text>(), "Reverse direction");
		var rect = (RectTransform)reverseButton.transform;
		rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, 0);
		rect.anchoredPosition = new Vector2(112, 64);
		rect.sizeDelta = new Vector2(210, 30);
		checkButton = Instantiate(reverseButton, transform);
		checkButton.name = "Check direction";
		checkButton.onClick = new Button.ButtonClickedEvent();
		UITools.SetText(checkButton.GetComponentInChildren<Text>(), "Check direction");
		((RectTransform)checkButton.transform).anchoredPosition = new Vector2(-112, 64);
		((RectTransform)transform).sizeDelta = new Vector2(509.4f, 310);
		((RectTransform)restartButton.transform).sizeDelta = new Vector2(140, 30);
		if (okButton != null) ((RectTransform)okButton.transform).sizeDelta = new Vector2(140, 30);
		if (cancelButton != null)
			{
			var cancel = (RectTransform)cancelButton.transform;
			cancel.sizeDelta = new Vector2(140, 30);
			cancel.anchoredPosition = new Vector2(-178, 20);
			}
		}


	bool CanCheck ()
		{
		return m_controlDetected && m_testAxis.activeBindings.Count > 0
			&& (control.type != ControlType.Analog || m_direction != 0);
		}

	void RefreshFeedback (float value)
		{
		float preview = CanCheck() ? value : 0;
		UITools.SetImageFill(wheelLeftImage, Mathf.Max(0, -preview));
		UITools.SetImageFill(wheelRightImage, Mathf.Max(0, preview));
		UITools.SetText(instructionText, m_check.Active ? m_check.Instruction : calibrationInstruction);
		UITools.SetText(responseText, !CanCheck() ? "Move a steering control to begin."
			: Mathf.Abs(value) <= SteeringDirectionCheck.CentreTolerance ? "Centre"
			: (value < 0 ? "← Left " : "Right → ") + Mathf.RoundToInt(Mathf.Abs(value) * 100) + "%");
		if (okButton != null)
			{
			okButton.interactable = CanCheck();
			UITools.SetText(okButton.GetComponentInChildren<Text>(), "Save steering");
			}
		if (reverseButton != null) reverseButton.gameObject.SetActive(m_check.Active);
		if (checkButton != null) checkButton.interactable = CanCheck();
		}

	void OnReverse ()
		{
		if (!m_check.Active || !CanCheck()) return;
		m_inverted = !m_inverted;
		SetBindingValue("invert", m_inverted);
		m_check.Begin();
		UpdateBinding();
		RefreshFeedback(m_testAxis.Value());
		}


	void OnCancel ()
		{
		this.gameObject.SetActive(false);
		}


	void OnCheck ()
		{
		if (!CanCheck()) return;
		m_check.Begin();
		RefreshFeedback(m_testAxis.Value());
		}


	void OnAccept ()
		{
		if (!CanCheck()) return;
		UpdateBinding();
		assigned = true;
		if (m_testAxis.activeBindings.Count > 0)
			settings = m_testAxis.activeBindings[0].ReadSettings();

		this.gameObject.SetActive(false);
		}
	}
}
