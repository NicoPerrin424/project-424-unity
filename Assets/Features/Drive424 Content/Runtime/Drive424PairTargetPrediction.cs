namespace Perrinn.Drive424
{
    public static class Drive424PairTargetPrediction
    {
        public static bool TryPredict(Drive424PairClient client,Drive424PairClockMode clock,
            double now,double simulationTime,out Drive424TrackingTarget target,out float seconds,
            out double validUntil,out uint sequence,out Drive424PairPredictionFailure failure,float predictionDelay=0)
        {
            if(float.IsNaN(predictionDelay)||float.IsInfinity(predictionDelay)||predictionDelay<0)
                throw new System.ArgumentOutOfRangeException(nameof(predictionDelay));
            target=default;seconds=0;validUntil=0;sequence=0;
            failure=Drive424PairPredictionFailure.NoFreshSnapshot;
#if UNITY_EDITOR
            using(Drive424CloneProfile.Prediction.Measure())
#endif
            return client!=null && client.Running && client.HasFreshSnapshot
                && client.ClonePrediction.TryPredict(client,clock,now,simulationTime,predictionDelay,
                    out target,out seconds,out validUntil,out sequence,out failure);
        }
    }
}
