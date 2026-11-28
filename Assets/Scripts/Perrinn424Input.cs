

using UnityEngine;
using VehiclePhysics;
using VehiclePhysics.InputManagement;
using VehiclePhysics.Timing;
using EdyCommonTools;
using VersionCompatibility;


namespace Perrinn424
{

class Perrinn424InputUser : InputUser
	{
	public Perrinn424InputUser (string idName) : base(idName) { setup = new Perrinn.Drive424.Drive424SetupButtons(this); }
	public readonly Perrinn.Drive424.Drive424SetupButtons setup;

	public InputAxis steer 			= new InputAxis("Steer");
	public InputSlider throttle		= new InputSlider("Throttle");
	public InputSlider brake 		= new InputSlider("Brake");
	public InputButton gearUp		= new InputButton("GearShiftUp");
	public InputButton gearDown		= new InputButton("GearShiftDown");
	public InputButton liftAndCoast	= new InputButton("LiftAndCoast");
    public InputButton lookLeft = new InputButton("LookLeft");
    public InputButton lookRight = new InputButton("LookRight");
    public InputButton pitLimiter = new InputButton("PitLimiter");

	float m_keyboardSteer;
	float m_keyboardThrottle;
	float m_keyboardBrake;

	public float ReadSteer () =>
		ReadDrivingControl(steer, ref m_keyboardSteer, UnityKey.RightArrow, UnityKey.LeftArrow);

	public float ReadThrottle () =>
		ReadDrivingControl(throttle, ref m_keyboardThrottle, UnityKey.UpArrow, reserveTimeScaleShortcut: ShiftHeld());

	public float ReadBrake () =>
		ReadDrivingControl(brake, ref m_keyboardBrake, UnityKey.DownArrow, reserveTimeScaleShortcut: ShiftHeld());

	static bool ShiftHeld () => UnityInput.GetKey(UnityKey.LeftShift) || UnityInput.GetKey(UnityKey.RightShift);

	static float ReadDrivingControl (InputAction action, ref float arrowValue, UnityKey positiveKey,
		UnityKey negativeKey = UnityKey.None, bool reserveTimeScaleShortcut = false)
		{
		float hardwareValue = 0.0f;
		float keyboardValue = 0.0f;
		bool hasHardware = false;
		bool hasArrowBinding = false;
		var bindings = action.activeBindings;
		for (int i = 0; i < bindings.Count; i++)
			{
			InputBinding binding = bindings[i];
			UnityKey boundKey = binding.device is StandardInputDevice && binding.control.type == ControlType.Binary
				? StandardInputDevice.GetUnityKeyFromButton(binding.control.id0) : UnityKey.None;
			if (boundKey == UnityKey.None || boundKey >= UnityKey.Mouse0)
				{
				hasHardware = true;
				hardwareValue = MathUtility.MaxAbs(hardwareValue, binding.Value());
				continue;
				}

			bool isArrowBinding = boundKey == positiveKey
				&& (negativeKey == UnityKey.None || (binding.control.dualBinary
					&& StandardInputDevice.GetUnityKeyFromButton(binding.control.id1) == negativeKey));
			hasArrowBinding |= isArrowBinding;
			if (!reserveTimeScaleShortcut || (boundKey != UnityKey.UpArrow && boundKey != UnityKey.DownArrow))
				keyboardValue = MathUtility.MaxAbs(keyboardValue, binding.Value());
			}

		if (hasHardware || hasArrowBinding || reserveTimeScaleShortcut)
			{
			arrowValue = 0.0f;
			return hasHardware ? hardwareValue : keyboardValue;
			}

		bool positive = UnityInput.GetKey(positiveKey);
		arrowValue = negativeKey == UnityKey.None
			? InputBinding.UpdateBinarySlider(arrowValue, positive, 3.0f, 1000.0f)
			: InputBinding.UpdateBinaryAxis(arrowValue, positive, UnityInput.GetKey(negativeKey), 2.0f, 3.5f, false);
		return MathUtility.MaxAbs(keyboardValue, arrowValue);
		}
	}


public class Perrinn424Input : VehicleBehaviour
	{
	public string inputUserName = "No name";

	[Header("Force Feedback")]
	public bool forceFeedbackEnabled = true;

	public enum ForceFeedbackModel { V1, V2 }
	public ForceFeedbackModel forceFeedbackModel = ForceFeedbackModel.V1;
	public bool ffbTelemetry = true;
	[Header("Force Feedback V2")]
	public ForceFeedbackModelV2.Settings ffbSettingsV2 = new ForceFeedbackModelV2.Settings();
	[Header("Force Feedback V1")]
	public ForceFeedbackModelV1.Settings ffbSettingsV1 = new ForceFeedbackModelV1.Settings();
	public bool rumbleEnabled = false;
	public ForceFeedbackModelV1.RumbleSettings ffbRumbleV1 = new ForceFeedbackModelV1.RumbleSettings();

	[Header("External Input")]
	[Range(0,1)]
	public float externalThrottle;
	[Range(0,1)]
	public float externalBrake;
	[Range(-1,1)]
	public float externalSteer;
	public bool externalLiftAndCoast;


	// Private fields

	Perrinn424InputUser m_input;
	// Presentation-only reads use the existing registered driver input user.
	public bool CockpitLookLeftHeld => m_input != null && m_input.lookLeft.Pressed();
	public bool CockpitLookRightHeld => m_input != null && m_input.lookRight.Pressed();
	bool m_waitForLearningPedalRelease;
	ForceFeedbackModelV1 m_ffbV1;
	ForceFeedbackModelV2 m_ffbV2;
	Drive424SpecialTest m_specialTest;

	InputDevice.ForceFeedback m_internalFF = new InputDevice.ForceFeedback();
	bool m_ffEnabled = false;
	// Session-local attenuation; never changes saved wheel gains or device assignments.
	float m_feedbackGain = 1f, m_transitionGain = 1f;
	readonly System.Collections.Generic.Dictionary<object, float> m_transitionGains =
		new System.Collections.Generic.Dictionary<object, float>();
	public float TransitionFeedbackGain
		{
		get => Mathf.Min(m_feedbackGain, m_transitionGain);
		set => m_feedbackGain = Mathf.Clamp01(value);
		}
	internal void SetTransitionFeedback(object owner, float gain)
		{
		if (!m_transitionGains.ContainsKey(owner) && m_transitionGains.Count >= 8)
			throw new System.InvalidOperationException("Steering transition budget exceeded.");
		m_transitionGains[owner] = float.IsNaN(gain) ? 0 : Mathf.Clamp01(gain);
		RefreshTransitionFeedback();
		}
	internal void RemoveTransitionFeedback(object owner)
		{
		if (m_transitionGains.Remove(owner)) RefreshTransitionFeedback();
		}
	void RefreshTransitionFeedback()
		{
		m_transitionGain = 1;
		foreach (float gain in m_transitionGains.Values) m_transitionGain = Mathf.Min(m_transitionGain, gain);
		}
	float m_raceFeedbackGain = 1f;
	readonly Drive424WheelFeedback m_wheelFeedback = new Drive424WheelFeedback();
	bool m_testWheelFeedback;
	int m_steeringRevision;

	internal bool TestWheelFeedbackActive => m_testWheelFeedback;
	internal Drive424TestPlan SteeringTestPlan { get; } = new Drive424TestPlan(Drive424TestKind.Steering);
	internal Drive424TestPlan TrackGripTestPlan { get; } = new Drive424TestPlan(Drive424TestKind.TrackGrip);
	internal Drive424TestKind SpecialTestKind { get; set; }
	internal bool SteeringTestLogging { get; set; }
	internal Drive424SteeringModel SteeringTestModel => m_specialTest?.Model ?? Drive424TestPlan.Baseline;
	internal bool TrackGripModified => m_specialTest?.GripModified ?? false;
	internal bool SpecialTestActive => m_specialTest?.Active ?? false;
	internal string SpecialTestStatus => m_specialTest?.Status ?? "Test off";

	internal bool ToggleSpecialTest(out string error)
		{
		error = null;
		if (SpecialTestActive)
			{
			m_specialTest.Stop("Test cancelled");
			return true;
			}
		var timer = FindObjectOfType<LapTimer>();
		if (!timer || !timer.isActiveAndEnabled || !(vehicle is Perrinn424CarController car))
			{
			error = "Timed driving unavailable";
			return false;
			}
		var plan = SteeringTestPlan;
		Drive424TrackGrip grip = null;
		if (SpecialTestKind == Drive424TestKind.TrackGrip)
			{
			var manager = car.groundMaterialManager as VPGroundMaterialManager;
			grip = manager ? new Drive424TrackGrip(manager) : null;
			if (grip == null || !grip.Available)
				{
				error = "Track grip unavailable";
				return false;
				}
			plan = TrackGripTestPlan;
			}
		m_specialTest?.Dispose();
		m_specialTest = new Drive424SpecialTest(car, timer, plan, SteeringTestLogging, grip);
		return true;
		}
	float m_wheelAngle;

	Steering.Settings m_steeringSettings;


	// Component implementation


	public override void OnEnableVehicle ()
		{
		m_input = new Perrinn424InputUser(inputUserName);
		InputManager.instance.RegisterUser(m_input);

		// Instantiate and initialize both models. This allows switching among them anytime.

		m_ffbV1 = new ForceFeedbackModelV1();
		m_ffbV1.settings = ffbSettingsV1;
		m_ffbV1.rumbleSettings = ffbRumbleV1;
		m_ffbV1.Initialize(vehicle);

		m_ffbV2 = new ForceFeedbackModelV2();
		m_ffbV2.settings = ffbSettingsV2;
		m_ffbV2.Initialize(vehicle);
		ApplySteeringSettings();

		// Read steering settings for the steering range

		m_steeringSettings = vehicle.GetInternalObject(typeof(Steering.Settings)) as Steering.Settings;
		}


	void ApplySteeringSettings()
		{
		m_steeringRevision = Drive424SteeringSettings.Revision;
		m_testWheelFeedback = Drive424WheelFeedback.Enabled && Drive424SteeringSettings.UnityFeedback;
		if (m_testWheelFeedback) m_wheelFeedback.Configure();
		}

	public override void OnDisableVehicle ()
		{
		if (vehicle is Perrinn424CarController learningCar) learningCar.InputLearningHeld = false;
		m_waitForLearningPedalRelease = false;
		m_specialTest?.Dispose();
		m_specialTest = null;

		// Stop force feedback

		InputDevice.ForceFeedback forceFeedback = m_input.steer.GetForceFeedback();
		if (forceFeedback == null)
			forceFeedback = m_internalFF;

		if (m_ffEnabled)
			forceFeedback.StopAllEffects();

		m_ffEnabled = false;
		m_wheelFeedback.Reset();
		// Unregister user

		InputManager.instance.UnregisterUser(m_input);
		}


	public override void ApplyVehicleInput ()
		{
		int[] inputData = vehicle.data.Get(Channel.Input);
		int[] raceInputData = vehicle.data.Get(Channel.RaceInput);

		// Throttle, brake

		float throttleInput = Mathf.Clamp01(m_input.ReadThrottle() + externalThrottle);
		float brakeInput = Mathf.Clamp01(m_input.ReadBrake() + externalBrake);

		bool learning = VehiclePhysics.UI.InputSetupDialog.IsLearningControls(inputUserName) || Perrinn.Drive424.Drive424InputBindings.Capturing;
		if (learning) m_waitForLearningPedalRelease = true;
		else if (throttleInput <= .1f && brakeInput <= .1f) m_waitForLearningPedalRelease = false;
		bool hold = learning || m_waitForLearningPedalRelease;
        if (!hold && !Perrinn.Drive424.Drive424InputBindings.Editing
            && !VehiclePhysics.UI.InputSetupDialog.IsConfiguringControls(inputUserName)
            && m_input.pitLimiter.PressedThisFrame()) {
            var limiter = vehicle.GetComponent<LeMansPitLimiter>();
            if (limiter && limiter.enabled && limiter.AllowLocalInput) limiter.ToggleLimiter();
        }
        m_input.setup.Tick(vehicle as Perrinn424CarController,
            hold || Perrinn.Drive424.Drive424InputBindings.Editing || VehiclePhysics.UI.InputSetupDialog.IsConfiguringControls(inputUserName));
		if (vehicle is Perrinn424CarController learningCar) learningCar.InputLearningHeld = hold;
		if (hold)
			{
			// Hardware sampling remains live in the dialog, but cannot drive the car.
			inputData[InputData.Throttle] = 0;
			inputData[InputData.Brake] = 5000;
			inputData[InputData.Steer] = 0;
			inputData[InputData.Retarder] = 0;
			return;
			}


		inputData[InputData.Throttle] = (int)(throttleInput * 10000);
		inputData[InputData.Brake] = (int)(brakeInput * 10000);

		// Apply steer based in the physical and logical steering wheel ranges

		float steerInput = m_input.ReadSteer();
		float physicalWheelRange = InputManager.instance.settings.physicalWheelRange;
		float vehicleWheelRange = m_steeringSettings?.steeringWheelRange ?? 0f;
		if (Drive424WheelFeedback.Enabled)
		{
			bool wheelBound = m_input.steer.GetForceFeedback() != null;
			float inputRange = wheelBound && physicalWheelRange > 0f
				? physicalWheelRange : Drive424WheelFeedback.SteeringRange;
			m_wheelAngle = steerInput * inputRange * 0.5f * Mathf.Deg2Rad;
			steerInput = Mathf.Clamp(steerInput * inputRange / Drive424WheelFeedback.SteeringRange + externalSteer, -1f, 1f);
		}
		else
		{
			steerInput += externalSteer;
			if (vehicleWheelRange > 0f && physicalWheelRange > 0f)
				steerInput = Mathf.Clamp(steerInput / vehicleWheelRange * physicalWheelRange, -1f, 1f);
		}

		inputData[InputData.Steer] = (int)(steerInput * 10000);

		// Gear mode

		if (m_input.gearUp.PressedThisFrame()) inputData[InputData.AutomaticGear]++;
		if (m_input.gearDown.PressedThisFrame()) inputData[InputData.AutomaticGear]--;

		// Lift and coast

		if (m_input.liftAndCoast.PressedThisFrame() || externalLiftAndCoast) inputData[InputData.Retarder] = 1;
		}


	public override void FixedUpdateVehicle ()
		{
		var car = vehicle as Perrinn424CarController;
		if (m_steeringRevision != Drive424SteeringSettings.Revision)
			ApplySteeringSettings();

		// Calculate and process force feedback.
		// FixedUpdateVehicle happens right after the vehicle simulation step, with all internal values updated.

		InputDevice.ForceFeedback forceFeedback = m_input.steer.GetForceFeedback();
		if (forceFeedback == null)
			forceFeedback = m_internalFF;

		bool outputEnabled = forceFeedbackEnabled && (car == null || !car.DirectRackFailed);
		if (Drive424WheelFeedback.Enabled)
			outputEnabled &= Application.isFocused && !InputManager.instance.runtime.disableForceFeedback;

		if (m_ffEnabled != outputEnabled)
			{
			if (!outputEnabled)
				{
				forceFeedback.StopAllEffects();
				m_wheelFeedback.Reset();
				}

			m_ffEnabled = outputEnabled;
			}

		if (m_ffEnabled)
			{
			if (forceFeedbackModel == ForceFeedbackModel.V1)
				{
				m_ffbV1.rumbleEnabled = rumbleEnabled;
				m_ffbV1.Update(vehicle, forceFeedback);
				}
			else
				{
				bool testFeedback = m_testWheelFeedback && forceFeedback != m_internalFF;
				var settings = InputManager.instance.settings;
				if (testFeedback)
				{
					float nativeGain = settings.forceFeedbackDamperGain;
					try
					{
						settings.forceFeedbackDamperGain = m_wheelFeedback.DampingGain;
						m_ffbV2.Update(vehicle, forceFeedback);
					}
					finally
					{
						settings.forceFeedbackDamperGain = nativeGain;
					}
				}
				else
					m_ffbV2.Update(vehicle, forceFeedback);
				if (car?.DirectRack != null)
				{
					float column = car.DirectRack.Reaction * ffbSettingsV2.rackRatio;
					float assistance = Mathf.Clamp(column * ffbSettingsV2.assistanceRatio,
						-ffbSettingsV2.assistanceMax, ffbSettingsV2.assistanceMax);
					forceFeedback.forceMagnitude = -(column - assistance) / ffbSettingsV2.simulatedTorqueRange
						* InputManager.instance.settings.forceFeedbackForceGain;
				}
				if (testFeedback)
					m_wheelFeedback.Apply(forceFeedback, m_wheelAngle, Time.fixedUnscaledDeltaTime,
						settings.forceFeedbackForceGain);
				else
					m_wheelFeedback.Reset();
				}
			}
		if (m_ffEnabled) ApplyRaceTransitionFeedback(forceFeedback, Time.fixedUnscaledDeltaTime);
		m_specialTest?.Sample(car?.DirectRack?.Reaction ?? m_ffbV2.steeringRackLoad,
			m_ffEnabled && forceFeedback.force ? forceFeedback.forceMagnitude : 0, m_testWheelFeedback);
		}


	void ApplyRaceTransitionFeedback(InputDevice.ForceFeedback feedback, float elapsed)
		{
		float target = Mathf.Clamp01(TransitionFeedbackGain);
		// Attenuate immediately with the picture, but also soften recovery if cleanup
		// removes the transition midway through a fade. Never restore a torque step.
		m_raceFeedbackGain = target < m_raceFeedbackGain ? target
			: Mathf.MoveTowards(m_raceFeedbackGain, target, Mathf.Max(0, elapsed) * 1.5f);
		feedback.forceMagnitude *= m_raceFeedbackGain;
		feedback.damperCoefficient *= m_raceFeedbackGain;
		feedback.frictionCoefficient *= m_raceFeedbackGain;
		feedback.rumbleMagnitude *= m_raceFeedbackGain;
		feedback.rumbleOffset *= m_raceFeedbackGain;
		}


	// Expose calculated force feedback values


	public InputDevice.ForceFeedback GetForceFeedback ()
		{
		InputDevice.ForceFeedback forceFeedback = m_input != null? m_input.steer.GetForceFeedback() : null;
		if (forceFeedback == null)
			forceFeedback = m_internalFF;

		return forceFeedback;
		}



	// Telemetry


	public override bool EmitTelemetry ()
		{
		return ffbTelemetry;
		}


	public override void RegisterTelemetry ()
		{
		vehicle.telemetry.Register<Perrinn424ForceFeedback>(this);
		}


	public override void UnregisterTelemetry ()
		{
		vehicle.telemetry.Unregister<Perrinn424ForceFeedback>(this);
		}


	public class Perrinn424ForceFeedback : Telemetry.ChannelGroup
		{
		Perrinn424Input m_input;


		public override int GetChannelCount ()
			{
			return 8;
			}


		public override Telemetry.PollFrequency GetPollFrequency ()
			{
			return Telemetry.PollFrequency.Normal;
			}


		public override void GetChannelInfo (Telemetry.ChannelInfo[] channelInfo, Object instance)
			{
			m_input = instance as Perrinn424Input;

			// Fill-in channel information

			channelInfo[0].SetNameAndSemantic("ForceFeedbackForceRatio", Telemetry.Semantic.SignedRatio);
			channelInfo[1].SetNameAndSemantic("ForceFeedbackDamperRatio", Telemetry.Semantic.Ratio);

			Telemetry.SemanticInfo rackLoadSemantic = new Telemetry.SemanticInfo();
			rackLoadSemantic.SetRangeAndFormat(-10000.0f, 10000.0f, "0", " N", quantization:1000);

			channelInfo[2].SetNameAndSemantic("FFBTrackroadLoadLeft", Telemetry.Semantic.Custom, rackLoadSemantic);
			channelInfo[3].SetNameAndSemantic("FFBTrackroadLoadRight", Telemetry.Semantic.Custom, rackLoadSemantic);
			channelInfo[4].SetNameAndSemantic("FFBSteeringRackLoad", Telemetry.Semantic.Custom, rackLoadSemantic);

			Telemetry.SemanticInfo steeringLoadSemantic = new Telemetry.SemanticInfo();
			steeringLoadSemantic.SetRangeAndFormat(-80.0f, 80.0f, "0.0", " Nm", quantization:10);

			channelInfo[5].SetNameAndSemantic("FFBSteeringColumnLoad", Telemetry.Semantic.Custom, steeringLoadSemantic);
			channelInfo[6].SetNameAndSemantic("FFBSteeringAssistanceLoad", Telemetry.Semantic.Custom, steeringLoadSemantic);
			channelInfo[7].SetNameAndSemantic("FFBSteeringWheelLoad", Telemetry.Semantic.Custom, steeringLoadSemantic);
			}


		public override void PollValues (float[] values, int index, Object instance)
			{
			// Final calculated FFB values

			values[index+0] = float.NaN;
			values[index+1] = float.NaN;

			InputDevice.ForceFeedback forceFeedback = m_input.GetForceFeedback();

			if (forceFeedback != null)
				{
				values[index+0] = forceFeedback.force? forceFeedback.forceMagnitude : 0.0f;
				values[index+1] = forceFeedback.damper? forceFeedback.damperCoefficient : 0.0f;
				}

			// Intermediate values from FFB Model V2

			ForceFeedbackModelV2 modelV2 = m_input.m_ffbV2;

			values[index+2] = modelV2.trackroadLoadLeft;
			values[index+3] = modelV2.trackroadLoadRight;
			values[index+4] = modelV2.steeringRackLoad;
			values[index+5] = modelV2.steeringColumnLoad;
			values[index+6] = modelV2.steeringAssistanceLoad;
			values[index+7] = modelV2.steeringWheelLoad;
			if ((m_input.vehicle as Perrinn424CarController)?.DirectRack is DirectRackSteering rack)
			{
				float column = rack.Reaction * modelV2.settings.rackRatio;
				float assist = Mathf.Clamp(column * modelV2.settings.assistanceRatio,
					-modelV2.settings.assistanceMax, modelV2.settings.assistanceMax);
				// V2 uses left minus right. The direct solver uses one signed rack axis for both sides.
				values[index+2] = rack.LeftRackContribution;
				values[index+3] = -rack.RightRackContribution;
				values[index+4] = rack.Reaction;
				values[index+5] = column;
				values[index+6] = assist;
				values[index+7] = column - assist;
			}
			}
		}

	}

}
