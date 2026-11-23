using UnityEngine;
using System;
using System.Collections.Generic;
namespace Perrinn424.Utilities
{
    public class TimeScaleController : MonoBehaviour
    {
        [SerializeField]
        private float[] timeScales;
        private ClampedIterator<float> timeScalesIterator;
        private int realTimeIndex;

        public float TimeScale => timeScalesIterator.Current;
        public bool IsRealTime => timeScalesIterator.CurrentIndex == realTimeIndex;

        public event Action<float> onTimeScaleChanged;

        static readonly HashSet<RealTimeLease> realTimeLeases = new HashSet<RealTimeLease>();
        static event Action realTimeRequired;
        public static bool IsRealTimeRequired => realTimeLeases.Count > 0;

        // Owned by real multiplayer connections, including reset handoff/recovery.
        // Peer-only clients and the single-car Editor echo never acquire a lease.
        public static IDisposable RequireRealTime()
        {
            var lease = new RealTimeLease();
            realTimeLeases.Add(lease);
            try {
                Time.timeScale = 1;
                realTimeRequired?.Invoke();
                return lease;
            } catch { lease.Dispose(); throw; }
        }

        public static void EnforceRealTime()
        {
            if (IsRealTimeRequired) Time.timeScale = 1;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetSessionLocks()
        {
            realTimeLeases.Clear();
            realTimeRequired = null;
        }

        sealed class RealTimeLease : IDisposable
        {
            public void Dispose() => realTimeLeases.Remove(this);
        }

        private void OnEnable()
        {
            realTimeRequired += SetRealTime;
            CreateIterator();
        }

        private void OnDisable() => realTimeRequired -= SetRealTime;

        private void LateUpdate()
        {
            if (IsRealTimeRequired && (!IsRealTime || Time.timeScale != 1)) SetRealTime();
        }

        private void SetRealTime()
        {
            bool changed = !IsRealTime;
            timeScalesIterator.Reset();
            Time.timeScale = 1;
            if (changed) onTimeScaleChanged?.Invoke(1);
        }

        private void CreateIterator()
        {
            if (!IsSorted(timeScales))
            {
                throw new ArgumentException($"{nameof(timeScales)} must be sorted");
            }

            realTimeIndex = Array.FindIndex(timeScales, e => e == 1.0f);
            if (realTimeIndex == -1)
            {
                throw new ArgumentException($"{nameof(timeScales)} must contains at least one value = 1.0f (real time)");
            }

            timeScalesIterator = new ClampedIterator<float>(timeScales, realTimeIndex);
            UpdateTimeScale();
        }

        internal void NextTimeScale()
        {
            if (IsRealTimeRequired) { SetRealTime(); return; }
            timeScalesIterator.MoveNext();
            UpdateTimeScale();
        }

        internal void PreviousTimeScale()
        {
            if (IsRealTimeRequired) { SetRealTime(); return; }
            timeScalesIterator.MovePrevious();
            UpdateTimeScale();
        }

        private void UpdateTimeScale()
        {
            Time.timeScale = timeScalesIterator.Current;
            onTimeScaleChanged?.Invoke(timeScalesIterator.Current);
        }

        private bool IsSorted(float[] arr)
        {
            for (int i = 1; i < arr.Length; i++)
            {
                if (arr[i - 1] > arr[i])
                {
                    return false;
                }
            }
            return true;
        }
    }
}
