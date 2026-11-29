using UnityEngine;
using VehiclePhysics;
using System;
using System.Collections.Generic;
using Perrinn424.AerodynamicsSystem;


public class Perrinn424Aerodynamics : VehicleBehaviour
{
	public AltitudeConverter altitudeConverter;

	[System.Serializable]
	public class NoDRSarray
	{
		public float segmentStart = 0.0f;
		public float segmentEnd = 500.0f;
	}

	[Space(5)]
	public float deltaISA                  = 0.0f;
	public float dRSActivationDelay        = 0.0f;
	public float dRSActivationTime         = 0.25f;

	[Space(5)]
	public NoDRSarray[] noDRSSegment;

	[Space(5)]
	public float frontFlapStaticAngle         = 5.0f;
	public float frontFlapDRSAngle            = -15.0f;
	public float frontFlapSCz0				  = 0.34f;
	public float frontFlapSCz_perDeg          = 0.03f;

	public float frontFlapDeflectionPreload   = 470.0f;
	public float frontFlapDeflectionStiffness = -0.006f;
	public float frontFlapDeflectionMax       = -5.0f;
	public float frontFlapMaxSlewRate         = 100.0f;

	public float heaveFactor 				  = 1.333f;

	[Serializable]
	public class AeroSettings
	{
		public Transform applicationPoint;

		// Aerodynamic model coefficients
		public float constantHeavePitch          = 1.0f;
		public float heaveCoefficient            = 0.0f;
		public float heave2Coefficient           = 0.0f;
		public float pitchCoefficient            = 0.0f;
		public float pitch2Coefficient           = 0.0f;
		public float absoluteYawCoefficient      = 0.0f;
		public float absoluteSteerCoefficient    = 0.0f;
		public float absoluteRollCoefficient     = 0.0f;
		public float dRS_Coefficient             = 0.0f;
		public float frontFlapCoefficient        = 0.0f;
	}

	[Space(5)]
	public AeroSettings front = new AeroSettings();
	public AeroSettings rear  = new AeroSettings();
	public AeroSettings drag  = new AeroSettings();

	[Space(5)]
	public bool emitTelemetry = false;

	[Header("Visual elements")]
	public Transform drsFlap;
	public float drsClosedAngle = 0.0f;
	public float drsOpenAngle = -90.0f;

	[Space(5)]
	public Transform frontFlap;
	public float frontFlapRestAngle = 0.0f;

	// Exposed state

	[HideInInspector] public float flapAngle   = 0.0f;
	[HideInInspector] public float flapDeflection = 0.0f;
	[HideInInspector] public float flapForce = 0.0f;
	[HideInInspector] public bool  DRSclosing  = false;
	[HideInInspector] public bool  DRSopenButton  = false;
	[HideInInspector] public float DRS      = 0;
	[HideInInspector] public float SCzFront = 0;
	[HideInInspector] public float SCzRear  = 0;
	[HideInInspector] public float SCx      = 0;
	[HideInInspector] public float downforceFront  = 0.0f;
	[HideInInspector] public float downforceRear   = 0.0f;
	[HideInInspector] public float aeroBal         = 0.0f;
	[HideInInspector] public float dragForce       = 0.0f;
	[HideInInspector] public float yawAngle        = 0.0f;
	[HideInInspector] public float steeringAngle      = 0.0f;
	[HideInInspector] public float rollAngle       = 0.0f;
	[HideInInspector] public float fronRollAngle   = 0.0f;
	[HideInInspector] public float rearRollAngle   = 0.0f;
	[HideInInspector] public float frontRideHeight = 0.0f;
	[HideInInspector] public float rearRideHeight  = 0.0f;
	[HideInInspector] public float heave  = 0.0f;
	[HideInInspector] public float pitch  = 0.0f;
	[HideInInspector] public float rho = 0.0f;
	// Metres above sea level at the centre of mass, sampled with aerodynamic density.
	public float Altitude { get; private set; }
	[HideInInspector] public float noDRSseg = 0.0f;

	// Private members

	Atmosphere atmosphere = new Atmosphere();
	float DRStime = 0;

	// Runtime-only wake state. Clones supply their existing network freshness check.
	public Func<bool> WakeAvailable { get; set; }
	public float WakeStrength { get; private set; }
	public event Action<float> TowApplied;
	static readonly List<Perrinn424Aerodynamics> wakeCars = new List<Perrinn424Aerodynamics>(AeroWake.MaximumCars);
	Rigidbody wakeBody;

	[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
	static void ResetWakeCars() { wakeCars.Clear(); }

	void RegisterWake()
	{
		WakeStrength = 0;
		wakeBody = vehicle.cachedRigidbody;
		if (wakeCars.Contains(this)) return;
		if (wakeCars.Count >= AeroWake.MaximumCars) {
			Debug.LogWarning("Aerodynamic wake supports at most 32 active cars; this car is excluded.", this);
			return;
		}
		wakeCars.Add(this);
	}

	public override void OnDisableVehicle()
	{
		wakeCars.Remove(this);
		WakeStrength = 0;
		wakeBody = null;
	}

	float CalculateWake(float step)
	{
		float combined = 0;
		if (wakeBody != null && wakeCars.Contains(this) && (WakeAvailable == null || WakeAvailable())) {
			Vector3 position = wakeBody.worldCenterOfMass;
			Vector3 forward = wakeBody.rotation * Vector3.forward;
			for (int i = 0; i < wakeCars.Count; i++) {
				var leader = wakeCars[i];
				if (leader == null || leader == this || leader.wakeBody == null || leader.wakeBody == wakeBody
					|| leader.vehicle.paused || (leader.WakeAvailable != null && !leader.WakeAvailable())) continue;
				float strength = AeroWake.Strength(position, forward, wakeBody.velocity,
					leader.wakeBody.worldCenterOfMass, leader.wakeBody.rotation, leader.wakeBody.velocity);
				combined = AeroWake.Combine(combined, strength);
			}
		}
		WakeStrength = AeroWake.Smooth(WakeStrength, combined, step);
		return WakeStrength;
	}

	// Function Name: noDRSSegment
	// Check if car is inside a no DRS activation zone
	//
	//	 [IN]	lapDistance [m]
	//
	//	 [OUT]	true (DRS disabled) or false (DRS enabled)
	bool isNoDRSZone(float lapDistance)
	{
		for (int i = 0; i < noDRSSegment.Length; i++)
		{
			if (lapDistance > noDRSSegment[i].segmentStart && lapDistance < noDRSSegment[i].segmentEnd)
				return true;
        }
		return false;
    }

	static float CalcAeroCoeff(AeroSettings aeroSetting, float heave, float pitch, float yawAngle, float steerAngle, float rollAngle, float drsPosition, float flapAngle)
	{
		return aeroSetting.constantHeavePitch +
		       aeroSetting.heaveCoefficient * heave +
		       aeroSetting.heave2Coefficient * heave * heave +
		       aeroSetting.pitchCoefficient * pitch +
		       aeroSetting.pitch2Coefficient * pitch * pitch +
		       aeroSetting.absoluteYawCoefficient * yawAngle +
		       aeroSetting.absoluteSteerCoefficient * steerAngle +
		       aeroSetting.absoluteRollCoefficient * rollAngle +
		       aeroSetting.dRS_Coefficient * drsPosition +
		       aeroSetting.frontFlapCoefficient * flapAngle;
	}


	//  Function Name: CalcDRSPosition
	//  This function calculates the DRS position
	//
	//	 [IN]	throttlePos: 0 to 1 [-]
	//	 [IN]	brakePos:    0 to 1 [-]
	//	 [IN]	DRSpos:      0 to 1 [-]
	//
	//	 [OUT]	DRSpos:      0 to 1 [-]

	float CalcDRSPosition(float throttlePos, float brakePos, float DRSpos, int gear, bool DRSbutton, bool DRSdisabled)
	{
		if (throttlePos == 1 && brakePos < 0.01f && gear > 0 && !DRSclosing && !DRSdisabled)
		{
			if (DRSbutton == true)
				DRSopenButton = true;

			if (DRSopenButton)
            {
				DRSpos += Time.deltaTime / dRSActivationTime;
			}
            else
            {
				DRStime -= Time.deltaTime;
				if (DRStime <= 0.0f)
					DRSpos += Time.deltaTime / dRSActivationTime;
			}
		}
		else
		{
			DRSopenButton = false;
			DRSclosing = true;
			if (DRSpos == 0)
			{
				DRSclosing = false;
			}
			DRSpos -= Time.deltaTime / dRSActivationTime;
			DRStime = dRSActivationDelay;
		}
		DRSpos = Mathf.Clamp(DRSpos, 0, 1.0f);

		if (DRSpos == 1)
			DRSopenButton = false;

		return DRSpos;
	}


	public override void OnEnableVehicle() {
		flapAngle = frontFlapStaticAngle;
		RegisterWake();
	}


	public override void FixedUpdateVehicle()
	{
		Rigidbody rb = vehicle.cachedRigidbody;

		// Getting traveled distance in current lap
		Telemetry.DataRow telemetryDataRow = vehicle.telemetry.latest;
		float distance = (float)telemetryDataRow.distance;

		// checking if car is in a DRS disabled zone
		bool drsDisabled = isNoDRSZone(distance);
		noDRSseg = System.Convert.ToSingle(drsDisabled);

		// Getting driver's input
		int[] customData = vehicle.data.Get(Channel.Custom);
		bool processedInputs = customData[Perrinn424Data.EnableProcessedInput] != 0;

		//if (processedInputs)
		//	{
		//	// Processed DRS position from the 424 data
		//	DRS = customData[Perrinn424Data.InputDrsPosition] / 1000.0f;
		//	}
		//else
		//	{
			// Detecting DRS button pressed and acknowledge
			int[] raceInput = vehicle.data.Get(Channel.RaceInput);
			bool drsPressed = raceInput[RaceInputData.Drs] != 0;
			raceInput[RaceInputData.Drs] = 0;

			// Raw inputs from the 424 data
			float throttlePosition = customData[Perrinn424Data.ThrottlePosition] / 1000.0f;
			float brakePosition = customData[Perrinn424Data.BrakePosition] / 1000.0f;
			int gear = customData[Perrinn424Data.EngagedGear];

			// Calculating DRS position
			DRS = CalcDRSPosition(throttlePosition, brakePosition, DRS, gear, drsPressed, drsDisabled);
		//	}

		// Feeding DRS position to the car data bus
		customData[Perrinn424Data.DrsPosition] = Mathf.RoundToInt(DRS * 1000);

		float dynamicPressure = CalculateDynamicPressure();
		float wake = CalculateWake(Time.fixedDeltaTime);
		float frontPressure = dynamicPressure * (1 - AeroWake.FrontLoss * wake);
		float rearPressure = dynamicPressure * (1 - AeroWake.RearLoss * wake);
		float dragReduction = AeroWake.DragReduction * wake;
		float dragPressure = dynamicPressure * (1 - dragReduction);
		TowApplied?.Invoke(dragReduction);
		rho = (float)atmosphere.Density;

		// Setting vehicle parameters for the aero model
		yawAngle        = vehicle.speed > 1.0f ? vehicle.speedAngle : 0.0f;
		steeringAngle   = (vehicle.wheelState[0].steeringAngle + vehicle.wheelState[1].steeringAngle) / 2;
		fronRollAngle   = customData[Perrinn424Data.FrontRollAngle] / 1000.0f;
		rearRollAngle   = customData[Perrinn424Data.RearRollAngle] / 1000.0f;
		rollAngle       = (fronRollAngle + rearRollAngle) / 2;
		frontRideHeight = customData[Perrinn424Data.FrontRideHeight];
		rearRideHeight  = customData[Perrinn424Data.RearRideHeight];

		// Calculating heave and pitch function of ride heights
		heave = frontRideHeight + heaveFactor * rearRideHeight;
		pitch = - frontRideHeight + 1/heaveFactor * rearRideHeight;


		// Calculating front flap deflection due to aeroelasticity
		flapForce = (frontFlapSCz0 + frontFlapSCz_perDeg * flapAngle) * frontPressure;
		flapDeflection = Mathf.Max(frontFlapDeflectionMax, Mathf.Max(0, flapForce - frontFlapDeflectionPreload) * frontFlapDeflectionStiffness);
		float flapAngleDesired = Mathf.Clamp(frontFlapStaticAngle + flapDeflection + DRS * frontFlapDRSAngle, -15, 15);
		
		// Clip flap angle to maximum slew rate to avoid numerical instability
		flapAngle += Mathf.Max(-Time.deltaTime * frontFlapMaxSlewRate, Mathf.Min(Time.deltaTime * frontFlapMaxSlewRate, flapAngleDesired - flapAngle));

		// All three coefficient maps use the same input limits.
		float clampedHeave = Mathf.Clamp(heave, 35, 205);
		float clampedPitch = Mathf.Clamp(pitch, -30, 50);
		float clampedYaw = Mathf.Clamp(Math.Abs(yawAngle), 0, 10);
		float clampedSteer = Mathf.Clamp(Math.Abs(steeringAngle), 0, 20);
		float clampedRoll = Mathf.Clamp(Math.Abs(rollAngle), 0, 3);
		float clampedDrs = Mathf.Clamp(DRS, 0, 1);
		float clampedFlap = Mathf.Clamp(flapAngle, -15, 15);

		// Calculating aero forces
		if (front.applicationPoint != null)
		{
			SCzFront = CalcAeroCoeff(front, clampedHeave, clampedPitch, clampedYaw, clampedSteer, clampedRoll, clampedDrs, clampedFlap);
			Vector3 VEC_SCzFront = -SCzFront * frontPressure * front.applicationPoint.up;
			rb.AddForceAtPosition(VEC_SCzFront, front.applicationPoint.position);
		}

		if (rear.applicationPoint != null)
		{
			SCzRear = CalcAeroCoeff(rear, clampedHeave, clampedPitch, clampedYaw, clampedSteer, clampedRoll, clampedDrs, clampedFlap);
			Vector3 VEC_SCzRear = -SCzRear * rearPressure * rear.applicationPoint.up;
			rb.AddForceAtPosition(VEC_SCzRear, rear.applicationPoint.position);
		}

		if (drag.applicationPoint != null)
		{
			SCx = CalcAeroCoeff(drag, clampedHeave, clampedPitch, clampedYaw, clampedSteer, clampedRoll, clampedDrs, clampedFlap);
			Vector3 VEC_SCx = -SCx * dragPressure * drag.applicationPoint.forward;
			rb.AddForceAtPosition(VEC_SCx, drag.applicationPoint.position);
		}

		downforceFront = SCzFront * frontPressure;
		downforceRear  = SCzRear  * rearPressure;
		dragForce      = SCx      * dragPressure;
		aeroBal	= downforceFront / (downforceFront + downforceRear) * 100;
	}


	public override void UpdateVehicle()
	{
		if (drsFlap != null)
		{
			float drsAngle = Mathf.Lerp(drsClosedAngle, drsOpenAngle, DRS);
			drsFlap.localRotation = Quaternion.Euler(drsAngle, 0.0f, 0.0f);
		}

		if (frontFlap != null)
		{
			float flapNorm  = (flapAngle - 15.0f) / (-30.0f);
			float visualFlapAngle = Mathf.Lerp(15.0f, -15.0f, flapNorm);

			frontFlap.localRotation = Quaternion.Euler(visualFlapAngle + frontFlapRestAngle, 0.0f, 0.0f);
		}
	}


	private float CalculateDynamicPressure()
	{
		Rigidbody rb = vehicle.cachedRigidbody;
		float vSquared = rb.velocity.sqrMagnitude;
		float y = rb.worldCenterOfMass.y;
		Altitude = altitudeConverter.ToAltitude(y);
		atmosphere.UpdateAtmosphere(Altitude, deltaISA);
		float dynamicPressure = (float)(atmosphere.Density * vSquared / 2.0);
		return dynamicPressure;
	}


	// Telemetry


	public override bool EmitTelemetry ()
	{
		return emitTelemetry;
	}


	public override void RegisterTelemetry ()
	{
		vehicle.telemetry.Register<Perrinn424AeroTelemetry>(this);
	}


	public override void UnregisterTelemetry ()
	{
		vehicle.telemetry.Unregister<Perrinn424AeroTelemetry>(this);
	}


	public class Perrinn424AeroTelemetry : Telemetry.ChannelGroup
	{
		public override int GetChannelCount ()
		{
			return 17;
		}


		public override Telemetry.PollFrequency GetPollFrequency ()
		{
			return Telemetry.PollFrequency.Normal;
		}


		public override void GetChannelInfo (Telemetry.ChannelInfo[] channelInfo, UnityEngine.Object instance)
		{
			// Custom semantics

			Telemetry.SemanticInfo aeroCoeffSemantic = new Telemetry.SemanticInfo();
			aeroCoeffSemantic.SetRangeAndFormat(1.0f, 3.0f, "0.00", "", quantization:0.1f);

			Telemetry.SemanticInfo aeroForceSemantic = new Telemetry.SemanticInfo();
			aeroForceSemantic.SetRangeAndFormat(0.0f, 20000.0f, "0", " N", quantization:1000);

			Telemetry.SemanticInfo aeroAngleSemantic = new Telemetry.SemanticInfo();
			aeroAngleSemantic.SetRangeAndFormat(-5.0f, 5.0f, "0.00", "°", quantization:1);

			Telemetry.SemanticInfo airDensitySemantic = new Telemetry.SemanticInfo();
			airDensitySemantic.SetRangeAndFormat(1.10f, 1.23f, "0.0000", " kg/m³", quantization:0.05f, alternateFormat:"0.00");

			Telemetry.SemanticInfo heavePitchSemantic = new Telemetry.SemanticInfo();
			heavePitchSemantic.SetRangeAndFormat(0.0f, 150.0f, "0", " mm", quantization:1);

			// TODO: Use built-in SteerAngle semantic when available.
			// Current SteerAngle semantic is related to the steering wheel angle and has been
			// renamed to SteeringWheelAngle in the latest VPP source.

			Perrinn424Aerodynamics aero = instance as Perrinn424Aerodynamics;
			Steering.Settings steering = aero.vehicle.GetInternalObject(typeof(Steering.Settings)) as Steering.Settings;

			Telemetry.SemanticInfo steerAngleSemantic = new Telemetry.SemanticInfo();
			steerAngleSemantic.SetRangeAndFormat(-steering.maxSteerAngle, steering.maxSteerAngle, "0.0", "°", quantization:5);

			Telemetry.SemanticInfo altitudeSemantic = new Telemetry.SemanticInfo();
			altitudeSemantic.SetRangeAndFormat(-100f, 1000f, "0.0", " m", quantization:10f);

			// Fill-in channel information

			channelInfo[0].SetNameAndSemantic("AeroDrsPosition", Telemetry.Semantic.Ratio);
			channelInfo[1].SetNameAndSemantic("AeroSczFront", Telemetry.Semantic.Custom, aeroCoeffSemantic);
			channelInfo[2].SetNameAndSemantic("AeroSczRear", Telemetry.Semantic.Custom, aeroCoeffSemantic);
			channelInfo[3].SetNameAndSemantic("AeroScx", Telemetry.Semantic.Custom, aeroCoeffSemantic);
			channelInfo[4].SetNameAndSemantic("AeroDownforceFront", Telemetry.Semantic.Custom, aeroForceSemantic);
			channelInfo[5].SetNameAndSemantic("AeroDownforceRear", Telemetry.Semantic.Custom, aeroForceSemantic);
			channelInfo[6].SetNameAndSemantic("AeroDrag", Telemetry.Semantic.Custom, aeroForceSemantic);

			channelInfo[7].SetNameAndSemantic("AeroSteer", Telemetry.Semantic.Custom, steerAngleSemantic);
			channelInfo[8].SetNameAndSemantic("AeroYaw", Telemetry.Semantic.BankAngle);
			channelInfo[9].SetNameAndSemantic("AeroRoll", Telemetry.Semantic.BankAngle);

			channelInfo[10].SetNameAndSemantic("AeroBalance", Telemetry.Semantic.Ratio);
			channelInfo[11].SetNameAndSemantic("AeroFrontFlap", Telemetry.Semantic.Custom, aeroAngleSemantic);
			channelInfo[12].SetNameAndSemantic("AirDensity", Telemetry.Semantic.Custom, airDensitySemantic);

			channelInfo[13].SetNameAndSemantic("AeroNoDRSSegment", Telemetry.Semantic.Ratio);

			channelInfo[14].SetNameAndSemantic("AeroHeave", Telemetry.Semantic.Custom, heavePitchSemantic);
			channelInfo[15].SetNameAndSemantic("AeroPitch", Telemetry.Semantic.Custom, heavePitchSemantic);
			channelInfo[16].SetNameAndSemantic("Altitude", Telemetry.Semantic.Custom, altitudeSemantic);
		}


		public override void PollValues (float[] values, int index, UnityEngine.Object instance)
		{
			Perrinn424Aerodynamics aero = instance as Perrinn424Aerodynamics;

			values[index+0] = aero.DRS;
			values[index+1] = aero.SCzFront;
			values[index+2] = aero.SCzRear;
			values[index+3] = aero.SCx;
			values[index+4] = aero.downforceFront;
			values[index+5] = aero.downforceRear;
			values[index+6] = aero.dragForce;

			values[index+7] = aero.steeringAngle;
			values[index+8] = aero.yawAngle;
			values[index+9] = aero.rollAngle;

			values[index+10] = aero.aeroBal / 100.0f;
			values[index+11] = aero.flapAngle;
			values[index+12] = aero.rho;

			values[index+13] = aero.noDRSseg;

			values[index+14] = aero.heave;
			values[index+15] = aero.pitch;
			values[index+16] = aero.Altitude;
		}
	}



}
