using UnityEngine;
using VehiclePhysics;

namespace Perrinn424.SpeedEstimatorSystem
{
    public class KFSpeedEstimatorTelemetryProvider : BaseTelemetryProvider<KFSpeedEstimator, KFSpeedEstimatorTelemetryProvider.KFSpeedEstimatorTelemetry>
    {
        public class KFSpeedEstimatorTelemetry : Telemetry.ChannelGroup
        {
            private const string FrontSlipChannel = "KFEstimatedSlipRatioFront";
            private const string RearSlipChannel = "KFEstimatedSlipRatioRear";

            private KFSpeedEstimator estimator;

            public override int GetChannelCount()
            {
                return 5;
            }

            public override void GetChannelInfo(Telemetry.ChannelInfo[] channelInfo, Object instance)
            {
                estimator = (KFSpeedEstimator)instance;
                channelInfo[0].SetNameAndSemantic("KFEstimatedSpeed", Telemetry.Semantic.Speed);

                var errorSemantic = new Telemetry.SemanticInfo();
                errorSemantic.SetRangeAndFormat(-50, 50, "0.00", " %", multiplier: 1.0f, quantization: 1);

                channelInfo[1].SetNameAndSemantic("KFEstimatedSpeedError", Telemetry.Semantic.Custom, errorSemantic);

                var distanceSemantic = new Telemetry.SemanticInfo();
                distanceSemantic.SetRangeAndFormat(0, 21000, "0.000", " km", multiplier: 0.001f, quantization: 1000);

                channelInfo[2].SetNameAndSemantic("KFEstimatedLapDistance", Telemetry.Semantic.Custom, distanceSemantic);
                channelInfo[3].SetNameAndSemantic(FrontSlipChannel, Telemetry.Semantic.SignedRatio);
                channelInfo[4].SetNameAndSemantic(RearSlipChannel, Telemetry.Semantic.SignedRatio);
            }

            public override Telemetry.PollFrequency GetPollFrequency()
            {
                return Telemetry.PollFrequency.Normal;
            }

            public override void PollValues(float[] values, int index, Object instance)
            {
                float speed = estimator.KFSpeed;
                values[index + 0] = speed;
                values[index + 1] = estimator.KFError;
                values[index + 2] = estimator.EstimatedLapDistance;

                estimator.GetEstimatedAxleSlip(out values[index + 3], out values[index + 4]);
            }
        }
    }
}
