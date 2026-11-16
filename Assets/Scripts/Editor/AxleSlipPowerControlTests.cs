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
        Assert.That(dash.frontPowerCutImage.rectTransform.anchoredPosition.x, Is.LessThan(0f));
        Assert.That(dash.rearPowerCutImage.rectTransform.anchoredPosition.x, Is.GreaterThan(0f));
        Assert.That(dash.drsImage.rectTransform.anchoredPosition.x, Is.Zero);
        Assert.That(dash.drsImage.rectTransform.rect.width, Is.GreaterThan(dash.frontPowerCutImage.rectTransform.rect.width));
        Assert.That(dash.rearPowerCutImage.rectTransform.rect.width, Is.EqualTo(dash.frontPowerCutImage.rectTransform.rect.width));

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
        car.axleSlipControl = true;
        frontSlip = .20f;
        rearSlip = .05f;
        yield return NextStep();
        Assert.That(front.BaselineKw, Is.GreaterThan(30f));
        Assert.That(front.ActualKw, Is.GreaterThanOrEqualTo(0f).And.LessThan(front.BaselineKw));
        Assert.That(rear.ActualKw, Is.EqualTo(rear.BaselineKw));
        Assert.That(car.FrontPowerCutFraction, Is.GreaterThan(0f));
        Assert.That(car.RearPowerCutFraction, Is.Zero);
        CheckPowerTelemetry(car, cutFront: true);
        Assert.That(dash.frontPowerCutImage.enabled, Is.True);
        Assert.That(dash.rearPowerCutImage.enabled, Is.False);
        Debug.Log($"Drive front {front.BaselineKw:F1} → {front.ActualKw:F1} kW, rear {rear.ActualKw:F1} kW unchanged.");

        // Switch drive off within the limit before commanding regen on the rear.
        frontSlip = 0f;
        yield return NextStep();
        Assert.That(car.FrontPowerCutFraction, Is.Zero);
        Assert.That(dash.frontPowerCutImage.enabled, Is.False);

        brake = true;
        frontSlip = .30f; // Wrong sign for a negative electrical request.
        rearSlip = -.20f;
        yield return NextStep();
        Assert.That(rear.BaselineKw, Is.LessThan(-30f));
        Assert.That(rear.ActualKw, Is.GreaterThan(rear.BaselineKw).And.LessThanOrEqualTo(0f));
        Assert.That(front.ActualKw, Is.EqualTo(front.BaselineKw));
        Assert.That(rear.HydraulicTorque, Is.EqualTo(rear.BaselineHydraulicTorque));
        CheckPowerTelemetry(car, cutFront: false);
        Assert.That(dash.frontPowerCutImage.enabled, Is.False);
        Assert.That(dash.rearPowerCutImage.enabled, Is.True);
        Debug.Log($"Regen rear {rear.BaselineKw:F1} → {rear.ActualKw:F1} kW, front {front.ActualKw:F1} kW unchanged.");

        rearSlip = -.95f;
        for (int i = 0; i < 4; i++)
        {
            yield return NextStep();
            // Solver evaluations can request slightly different power within one fixed step.
            Assert.That(Mathf.Abs(rear.ActualKw), Is.LessThan(Mathf.Abs(rear.BaselineKw) * .02f));
            Assert.That(car.RearPowerCutFraction, Is.EqualTo(1f));
            Assert.That(dash.rearPowerCutImage.enabled, Is.True);
        }

        injectSlip = false;
        estimator.enabled = false;
        yield return NextStep();
        Assert.That(rear.ActualKw, Is.EqualTo(rear.BaselineKw));
        Assert.That(car.RearPowerCutFraction, Is.Zero);
        Assert.That(dash.rearPowerCutImage.enabled, Is.False);
    }

    private static void CheckPowerTelemetry(Perrinn424CarController car, bool cutFront)
    {
        var data = new float[8];
        new Perrinn424MguTelemetry.SlipControlTelemetry().PollValues(data, 0, car);
        Assert.That(data[0], Is.EqualTo(.10f));
        Assert.That(data[1], Is.EqualTo(-.10f));
        const int front = 0;
        const int rear = 1;
        int active = cutFront ? front : rear;
        int inactive = cutFront ? rear : front;
        Assert.That(data[6 + active], Is.GreaterThan(0f));
        Assert.That(data[6 + inactive], Is.Zero);
        Assert.That(data[4 + inactive], Is.EqualTo(data[2 + inactive]));
        Assert.That(Mathf.Abs(data[4 + active]), Is.EqualTo(Mathf.Abs(data[2 + active]) - data[6 + active]).Within(.01f));
    }

    private static IEnumerator NextStep()
    {
        double previous = Time.fixedTimeAsDouble;
        while (Time.fixedTimeAsDouble == previous)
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
