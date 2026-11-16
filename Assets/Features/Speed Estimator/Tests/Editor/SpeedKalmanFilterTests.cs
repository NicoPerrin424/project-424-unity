using System;
using NUnit.Framework;

namespace Perrinn424.SpeedEstimatorSystem.Editor.Tests
{
    public class SpeedKalmanFilterTests
    {
        [Test]
        public void MatchesPrototypeThroughPredictionPowerAndBraking()
        {
            var filter = new SpeedKalmanFilter();
            filter.CorrectFromWheels(2100, 2090, 2080, 2070, 0, 0, 0);
            Assert.That(filter.Speed, Is.EqualTo(76.419241299).Within(1e-8));

            filter.Predict(.002, 5);
            filter.Predict(.002, 5);
            Assert.That(filter.Speed, Is.EqualTo(76.439241299).Within(1e-8));

            filter.Predict(.002, 5);
            filter.CorrectFromWheels(2320, 2270, 2100, 2120, 5, 1, 0);
            Assert.That(filter.Speed, Is.EqualTo(76.537712227).Within(1e-8));

            filter.Predict(.002, -15);
            filter.CorrectFromWheels(1750, 1920, 1910, 1700, -15, .2, .7);
            filter.Predict(.002, -15);
            Assert.That(filter.Speed, Is.EqualTo(76.477480477).Within(1e-8));

            filter.Predict(.002, -15);
            filter.CorrectFromWheels(2080, 2090, 2050, 2070, -15, 0, .7);
            filter.Predict(.002, 0);
            filter.CorrectFromWheels(2115, 2110, 2100, 2120, 0, 0, 0);
            Assert.That(filter.Speed, Is.EqualTo(77.207706345).Within(1e-8));
        }

        [Test]
        public void StaysCloseToTheInertialPredictionWhenAllFourWheelsSlipUnderBraking()
        {
            var filter = new SpeedKalmanFilter();
            double rpmPerMetrePerSecond = 60 / (2 * Math.PI * .350);
            double initialRpm = 30 * rpmPerMetrePerSecond;
            filter.CorrectFromWheels(initialRpm, initialRpm, initialRpm, initialRpm, 0, 0, 0);

            for (int step = 1; step <= 500; step++)
            {
                double expected = 30 - 10 * step * .002;
                filter.Predict(.002, -10);
                if (step % 10 == 0)
                {
                    double slippingRpm = expected * .70 * rpmPerMetrePerSecond;
                    filter.CorrectFromWheels(slippingRpm, slippingRpm, slippingRpm, slippingRpm, -10, 0, .7);
                }

                Assert.That(filter.Speed, Is.EqualTo(expected).Within(.15));
            }
        }

        [Test]
        public void ResetWaitsForNewWheelsAndDropsThePreviousBias()
        {
            var filter = new SpeedKalmanFilter();
            filter.CorrectFromWheels(1800, 1800, 1800, 1800, 0, 0, 0);
            for (int step = 0; step < 1000; step++)
            {
                filter.Predict(.002, 2);
                filter.CorrectFromWheels(1800, 1800, 1800, 1800, 2, 0, 0);
            }

            filter.Reset();
            filter.Predict(.002, 5);
            Assert.That(filter.Speed, Is.Zero);
            var fresh = new SpeedKalmanFilter();
            foreach (var estimator in new[] { filter, fresh })
            {
                estimator.CorrectFromWheels(300, 310, 330, 320, 0, 0, 0);
                estimator.Predict(.002, 0);
            }
            Assert.That(filter.Speed, Is.EqualTo(fresh.Speed));
        }
    }
}
