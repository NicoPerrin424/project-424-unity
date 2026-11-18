using UnityEngine;

namespace VehiclePhysics.UI
{
    // Verification uses the final binding, with calibration frozen until restart.
    public sealed class SteeringDirectionCheck
    {
        public const float CentreTolerance = .08f;
        const float TurnThreshold = .6f;
        enum Step { Inactive, Centre, Left, CentreAfterLeft, Right, CentreAfterRight, Ready }
        Step step;
        public bool Active => step != Step.Inactive;
        public string Instruction => step switch
        {
            Step.Centre => "Centre the wheel to begin the direction check.",
            Step.Left => "Turn left. Does the preview move left?\nIf reversed, select Reverse direction.",
            Step.CentreAfterLeft => "Left checked. Return to centre.",
            Step.Right => "Turn right. Does the preview move right?\nIf reversed, select Reverse direction.",
            Step.CentreAfterRight => "Right checked. Return to centre.",
            Step.Ready => "Both directions checked.\nSave only if the preview follows your wheel.",
            _ => ""
        };
        public void Reset() => step = Step.Inactive;
        public void Begin() => step = Step.Centre;
        public bool CanSave(float value) => step == Step.Ready && Mathf.Abs(value) <= CentreTolerance;
        public void Sample(float value)
        {
            bool centred = Mathf.Abs(value) <= CentreTolerance;
            switch (step)
            {
                case Step.Centre: if (centred) step = Step.Left; break;
                case Step.Left: if (value <= -TurnThreshold) step = Step.CentreAfterLeft; break;
                case Step.CentreAfterLeft: if (centred) step = Step.Right; break;
                case Step.Right: if (value >= TurnThreshold) step = Step.CentreAfterRight; break;
                case Step.CentreAfterRight: if (centred) step = Step.Ready; break;
            }
        }
    }
}
