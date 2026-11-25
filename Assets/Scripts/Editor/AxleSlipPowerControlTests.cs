using System;
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using Perrinn424;
using Perrinn424.SpeedEstimatorSystem;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using VehiclePhysics;
using Object = UnityEngine.Object;

public class AxleSlipPowerControlTests
{
    [TestCase(0f, 45f, false)]
    [TestCase(0f, 55f, true)]
    [TestCase(5f, 45f, false)]
    [TestCase(5f, 55f, true)]
    [TestCase(100f, 109f, false)]
    [TestCase(100f, 120f, true)]
    public void DriveUsesConstantLaunchSpeedThenTenPercentSlip(float speedKmh, float wheelKmh, bool cuts)
    {
        var probe = new ControlProbe(100000f);
        float speed = speedKmh / 3.6f;
        float wheel = wheelKmh / 3.6f;
        float slip = speed > 1f ? (wheel - speed) / speed : float.NaN;
        probe.Begin(slip, speed, wheel);
        float applied = probe.Request();
        if (cuts) Assert.That(applied, Is.LessThan(100000f));
        else Assert.That(applied, Is.EqualTo(100000f));
        Assert.That(applied, Is.GreaterThanOrEqualTo(0f));
        Assert.That(probe.Request(), Is.EqualTo(applied), "Repeated solver calls must reuse this step's reduction.");
    }

    [Test]
    public void LaunchHasFullCutAuthorityAndRecoversWhenEstimateOrDemandChanges()
    {
        var probe = new ControlProbe(100000f);
        probe.Begin(float.NaN, 0f, 30f);
        Assert.That(probe.Request(), Is.Zero);
        probe.Begin(float.NaN, 0f, float.NaN);
        Assert.That(probe.Request(), Is.EqualTo(100000f));
        probe.Begin(float.NaN, 0f, 2f);
        Assert.That(probe.Request(), Is.EqualTo(100000f));
        probe.Begin(.3f, 20f, 26f);
        Assert.That(probe.Request(), Is.LessThan(100000f));
        probe.Begin(0f, 20f, 20f);
        Assert.That(probe.Request(), Is.EqualTo(100000f));
    }

    [Test]
    public void HandoverIsContinuousAndInvalidVehicleSpeedDisablesDrive()
    {
        float handover = 50f / 3.6f / 1.1f;
        var below = new ControlProbe(100000f);
        var above = new ControlProbe(100000f);
        below.Begin(.2f, handover - .0001f, 15f);
        above.Begin(.2f, handover + .0001f, 15f);
        Assert.That(above.Request(), Is.EqualTo(below.Request()).Within(20f));
        above.Begin(.2f, float.NaN, 15f);
        Assert.That(above.Request(), Is.EqualTo(100000f));
        above.Begin(.2f, float.PositiveInfinity, 15f);
        Assert.That(above.Request(), Is.EqualTo(100000f));
    }

    [Test]
    public void RegenRetainsSlipThresholdAndLowSpeedDisable()
    {
        var probe = new ControlProbe(-100000f);
        probe.Begin(-.2f, 20f, 16f);
        Assert.That(probe.Request(), Is.GreaterThan(-100000f).And.LessThanOrEqualTo(0f));
        probe.Begin(-.05f, 20f, 19f);
        Assert.That(probe.Request(), Is.EqualTo(-100000f));
        probe.Begin(float.NaN, 0f, 0f);
        Assert.That(probe.Request(), Is.EqualTo(-100000f));
    }

    [Test]
    public void AdjustableDriveTargetAndStrengthKeepRegenCalibration()
    {
        var drive = new ControlProbe(100000f);
        drive.Configure(.2f, 1f); drive.Begin(.15f, 30f, 34.5f);
        Assert.That(drive.Request(), Is.EqualTo(100000f));
        drive.Configure(.1f, 0f); drive.Begin(.3f, 30f, 39f);
        Assert.That(drive.Request(), Is.EqualTo(100000f));
        var normal = new ControlProbe(100000f); normal.Configure(.1f, .5f); normal.Begin(.11f, 30f, 33.3f);
        var strong = new ControlProbe(100000f); strong.Configure(.1f, 1f); strong.Begin(.11f, 30f, 33.3f);
        Assert.That(strong.Request(), Is.LessThan(normal.Request()));
        var regen = new ControlProbe(-100000f); regen.Configure(.3f, 0f); regen.Begin(-.2f, 30f, 24f);
        var baseline = new ControlProbe(-100000f); baseline.Begin(-.2f, 30f, 24f);
        Assert.That(regen.Request(), Is.EqualTo(baseline.Request()));
    }

    [TestCase(0f)]
    [TestCase(.25f)]
    [TestCase(.5f)]
    [TestCase(.75f)]
    [TestCase(1f)]
    public void BrakingAuthorityIsIndependentAndUsesItsOwnTarget(float authority)
    {
        var regen=new ControlProbe(-100000f);
        regen.Configure(.05f,0f,.2f,authority);regen.Begin(-.15f,30f,25.5f);
        Assert.That(regen.Request(),Is.EqualTo(-100000f),"Below braking target");
        regen.Configure(.2f,0f,.05f,authority);regen.Begin(-.06f,30f,28.2f);
        float applied=regen.Request();
        if(authority==0f)Assert.That(applied,Is.EqualTo(-100000f));
        else Assert.That(applied,Is.GreaterThan(-100000f));
        var drive=new ControlProbe(100000f);
        drive.Configure(.05f,1f,.2f,0f);drive.Begin(.06f,30f,31.8f);
        Assert.That(drive.Request(),Is.LessThan(100000f),"Braking off leaves drive active");
        var full=new ControlProbe(-100000f);
        full.Configure(.1f,1f,.05f,1f);full.Begin(-.06f,30f,28.2f);
        Assert.That(applied,Is.GreaterThanOrEqualTo(-100000f).And.LessThanOrEqualTo(full.Request()));
    }

    [Test]
    public void TelemetryReportsIndependentLiveTargetsAndAuthorities()
    {
        var root=new GameObject("Slip telemetry");root.SetActive(false);
        try {
            var car=root.AddComponent<Perrinn424CarController>();
            car.tractionSlipTarget=15;car.brakingSlipTarget=7;car.tractionStrength=25;car.brakingStrength=75;
            var channels=new Perrinn424MguTelemetry.SlipControlTelemetry();
            var values=new float[channels.GetChannelCount()];channels.PollValues(values,0,car);
            Assert.That(values[0],Is.EqualTo(.15f));Assert.That(values[1],Is.EqualTo(-.07f));
            Assert.That(values[8],Is.EqualTo(.25f));Assert.That(values[9],Is.EqualTo(.75f));
        } finally {Object.DestroyImmediate(root);}
    }

    private sealed class ControlProbe
    {
        private readonly Type type = typeof(Perrinn424CarController).Assembly.GetType("Perrinn424.AxleSlipPowerControl", true);
        private readonly object control;

        public ControlProbe(float power)
        {
            MguTorqueProvider.MguTorqueDelegate map = (rpm, efficiency, throttle, brake, limiter, offset, regen) =>
                (100f, power, .2f, .3f);
            control = Activator.CreateInstance(type, new object[] { map });
        }

        public void Begin(float slip, float speed, float wheel) =>
            type.GetMethod("BeginStep").Invoke(control, new object[] { slip, speed, wheel, .01f });

        public void Configure(float target,float strength,float brakingTarget=.1f,float brakingAuthority=1f) => type.GetMethod("Configure").Invoke(control,new object[]{target,strength,brakingTarget,brakingAuthority});

        public float Request()
        {
            var output = ((float, float, float, float))type.GetMethod("RequestTorque").Invoke(control,
                new object[] { 1000f, .9f, 1f, 0f, 1f, 0f, 1f });
            Assert.That(output.Item3, Is.EqualTo(.2f));
            Assert.That(output.Item4, Is.EqualTo(.3f));
            return output.Item2;
        }
    }

    [UnityTest]
    [Timeout(120000)]
    public IEnumerator SilverstoneUsesIndependentEstimatedSlipForDriveAndRegen()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/424 Silverstone Scene.unity");
        foreach (var camera in Object.FindObjectsOfType<VRCamera>())
        {
            camera.autoInitializeVR = false;
            camera.forceDeviceTrackingMode = false;
        }
        foreach (var provider in Object.FindObjectsOfType<DynismaInputProvider>())
            provider.enabled = false;
        foreach (var platform in Object.FindObjectsOfType<MotionSystemsPlatform>(true))
            platform.enabled = false;
        foreach (var writer in Object.FindObjectsOfType<Perrinn424.TelemetryLapSystem.TelemetryLapWriter>(true))
            writer.enabled = false;
        yield return new EnterPlayMode();
        yield return ExercisePowertrain();
        yield return new ExitPlayMode();
    }

    [UnityTearDown]
    public IEnumerator LeavePlayMode()
    {
        if (Application.isPlaying)
            yield return new ExitPlayMode();
    }

    private static IEnumerator ExercisePowertrain()
    {
        var car = Object.FindObjectOfType<Perrinn424CarController>();
        var estimator = Object.FindObjectOfType<KFSpeedEstimator>();
        Assert.That(estimator.vehicle, Is.SameAs(car));
        var dash = car.GetComponentInChildren<DashboardDisplay>(true);
        // The compact display layout is covered by Perrinn424MiniDashTests.
        Assert.That(dash, Is.Not.Null);
        Assert.That(dash.frontPowerCutImage, Is.Not.SameAs(dash.rearPowerCutImage));

        var maps = car.torqueMap.GetDualMguTorqueMap();
        var front = new MotorProbe(GetMotor(car, "m_frontPowertrain"), maps.TorqueProviderFront());
        var rear = new MotorProbe(GetMotor(car, "m_rearPowertrain"), maps.TorqueProviderRear());
        float frontSlip = 0f;
        float rearSlip = 0f;
        bool injectSlip = false;
        bool brake = false;
        car.onBeforeUpdateBlocks += () =>
        {
            car.data.Set(Channel.Custom, Perrinn424Data.EnableProcessedInput, 1);
            car.data.Set(Channel.Custom, Perrinn424Data.InputThrottlePosition, brake ? 0 : 6500);
            car.data.Set(Channel.Custom, Perrinn424Data.InputBrakePosition, brake ? 3500 : 0);
            car.data.Set(Channel.Custom, Perrinn424Data.InputGear, 1);
            if (injectSlip)
            {
                SetEstimatedSlip(car, estimator, Perrinn424Data.FrontMguBase, car.frontDifferential.gearRatio, frontSlip);
                SetEstimatedSlip(car, estimator, Perrinn424Data.RearMguBase, car.rearDifferential.gearRatio, rearSlip);
                estimator.GetEstimatedAxleSlip(out float frontEstimate, out float rearEstimate);
                Assert.That(frontEstimate, Is.EqualTo(frontSlip).Within(0.001f));
                Assert.That(rearEstimate, Is.EqualTo(rearSlip).Within(0.001f));
            }
        };

        car.axleSlipControl = false;
        float deadline = Time.time + 8f;
        while (estimator.KFSpeed < 18f && Time.time < deadline)
            yield return null;
        Assert.That(estimator.KFSpeed, Is.GreaterThanOrEqualTo(18f), "Car must be rolling for both power directions.");

        injectSlip = true;
        car.tractionSlipTarget=12;car.tractionStrength=75;car.brakingSlipTarget=8;car.brakingStrength=50;
        car.axleSlipControl = true;
        frontSlip = .20f;
        rearSlip = .05f;
        yield return NextStep(car);
        Assert.That(front.BaselineKw, Is.GreaterThan(30f));
        Assert.That(front.ActualKw, Is.GreaterThanOrEqualTo(0f).And.LessThan(front.BaselineKw));
        Assert.That(rear.ActualKw, Is.EqualTo(rear.BaselineKw));
        Assert.That(car.FrontPowerCutFraction, Is.GreaterThan(0f));
        Assert.That(car.RearPowerCutFraction, Is.Zero);
        CheckPowerTelemetry(car, cutFront: true);
        Assert.That(dash.frontPowerCutImage.enabled, Is.True);
        Assert.That(dash.rearPowerCutImage.enabled, Is.False);
        Debug.Log($"Drive front {front.BaselineKw:F1} → {front.ActualKw:F1} kW, rear {rear.ActualKw:F1} kW unchanged.");

        car.tractionStrength=0;
        yield return NextStep(car);
        Assert.That(front.ActualKw,Is.EqualTo(front.BaselineKw),"Acceleration authority zero");
        car.tractionStrength=75;
        yield return NextStep(car);
        Assert.That(front.ActualKw,Is.LessThan(front.BaselineKw));

        // Switch drive off within the limit before commanding regen on the rear.
        frontSlip = 0f;
        yield return NextStep(car);
        Assert.That(car.FrontPowerCutFraction, Is.Zero);
        Assert.That(dash.frontPowerCutImage.enabled, Is.False);

        brake = true;
        frontSlip = .30f; // Wrong sign for a negative electrical request.
        rearSlip = -.20f;
        yield return NextStep(car);
        Assert.That(rear.BaselineKw, Is.LessThan(-30f));
        Assert.That(rear.ActualKw, Is.GreaterThan(rear.BaselineKw).And.LessThanOrEqualTo(0f));
        Assert.That(front.ActualKw, Is.EqualTo(front.BaselineKw));
        Assert.That(rear.HydraulicTorque, Is.EqualTo(rear.BaselineHydraulicTorque));
        CheckPowerTelemetry(car, cutFront: false);
        Assert.That(dash.frontPowerCutImage.enabled, Is.False);
        Assert.That(dash.rearPowerCutImage.enabled, Is.True);
        Debug.Log($"Regen rear {rear.BaselineKw:F1} → {rear.ActualKw:F1} kW, front {front.ActualKw:F1} kW unchanged.");

        car.brakingStrength=0;
        yield return NextStep(car);
        Assert.That(rear.ActualKw,Is.EqualTo(rear.BaselineKw),"Braking authority zero");
        car.brakingStrength=100;
        rearSlip = -.95f;
        for (int i = 0; i < 4; i++)
        {
            yield return NextStep(car);
            // Solver evaluations can request slightly different power within one fixed step.
            Assert.That(Mathf.Abs(rear.ActualKw), Is.LessThan(Mathf.Abs(rear.BaselineKw) * .02f));
            Assert.That(car.RearPowerCutFraction, Is.EqualTo(1f));
            Assert.That(dash.rearPowerCutImage.enabled, Is.True);
        }

        injectSlip = false;
        estimator.enabled = false;
        yield return NextStep(car);
        Assert.That(rear.ActualKw, Is.EqualTo(rear.BaselineKw));
        Assert.That(car.RearPowerCutFraction, Is.Zero);
        Assert.That(dash.rearPowerCutImage.enabled, Is.False);
    }

    private static void CheckPowerTelemetry(Perrinn424CarController car, bool cutFront)
    {
        var data = new float[10];
        new Perrinn424MguTelemetry.SlipControlTelemetry().PollValues(data, 0, car);
        Assert.That(data[0], Is.EqualTo(car.tractionSlipTarget/100f));
        Assert.That(data[1], Is.EqualTo(-car.brakingSlipTarget/100f));
        Assert.That(data[8],Is.EqualTo(car.tractionStrength/100f));
        Assert.That(data[9],Is.EqualTo(car.brakingStrength/100f));
        const int front = 0;
        const int rear = 1;
        int active = cutFront ? front : rear;
        int inactive = cutFront ? rear : front;
        Assert.That(data[6 + active], Is.GreaterThan(0f));
        Assert.That(data[6 + inactive], Is.Zero);
        Assert.That(data[4 + inactive], Is.EqualTo(data[2 + inactive]));
        Assert.That(Mathf.Abs(data[4 + active]), Is.EqualTo(Mathf.Abs(data[2 + active]) - data[6 + active]).Within(.01f));
    }

    private static IEnumerator NextStep(Perrinn424CarController car)
    {
        // The Editor test runner can resume before the solver publishes this tick's output.
        // Wait for a completed telemetry frame, then let the dashboard consume it.
        int previous = car.telemetry.latest.frame;
        while (car.telemetry.latest.frame <= previous) yield return null;
        yield return null;
    }

    private static void SetEstimatedSlip(Perrinn424CarController car, KFSpeedEstimator estimator,
        int axle, float finalDrive, float slip)
    {
        double motorRpm = estimator.KFSpeed * (1f + slip) * finalDrive * 60 / (.350 * 2 * Math.PI);
        car.data.Set(Channel.Custom, axle + Perrinn424Data.Rpm, (int)Math.Round(motorRpm * 1000));
    }

    private static MguCore GetMotor(Perrinn424CarController car, string name)
    {
        var powertrain = typeof(Perrinn424CarController).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
            .GetValue(car);
        return (MguCore)powertrain.GetType().GetField("mgu").GetValue(powertrain);
    }

    private sealed class MotorProbe
    {
        private readonly MguCore motor;
        private readonly MguTorqueProvider map;
        public float BaselineKw { get; private set; }
        public float ActualKw { get; private set; }
        public float HydraulicTorque => motor.GetHydraulicTorquePerWheel();
        public float BaselineHydraulicTorque => map.HydraulicTorque(motor.brakeInput) * 0.5f;

        public MotorProbe(MguCore motor, MguTorqueProvider map)
        {
            this.motor = motor;
            this.map = map;
            var wrapped = motor.provider.MguTorque;
            motor.provider.MguTorque = (rpm, efficiency, throttle, brake, limiter, balanceOffset, gain) =>
            {
                var baseline = map.MguTorque(rpm, efficiency, throttle, brake, limiter, balanceOffset, gain);
                var actual = wrapped(rpm, efficiency, throttle, brake, limiter, balanceOffset, gain);
                BaselineKw = baseline.Item2 * .001f;
                ActualKw = actual.Item2 * .001f;
                Assert.That(actual.Item3, Is.EqualTo(baseline.Item3));
                Assert.That(actual.Item4, Is.EqualTo(baseline.Item4));
                return actual;
            };
        }
    }
}
