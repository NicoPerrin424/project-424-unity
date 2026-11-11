#if UNITY_EDITOR
using System;
using UnityEngine;

namespace Perrinn.Drive424
{
    // Sample after the vehicle and collision gates have run for this physics step.
    [DefaultExecutionOrder(10000)]
    public sealed class Drive424LiveCollisionProbe : MonoBehaviour
    {
        public Action<double, float> Sample;

        void FixedUpdate()
        {
            Sample?.Invoke(Drive424PairClient.Now, Time.fixedDeltaTime);
        }
    }
}
#endif
