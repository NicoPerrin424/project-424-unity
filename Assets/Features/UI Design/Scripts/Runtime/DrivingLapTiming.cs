using System;
using System.Collections.Generic;
using UnityEngine;
using VehiclePhysics.Timing;

namespace Perrinn424.UI
{
    [DisallowMultipleComponent, RequireComponent(typeof(LapTimer))]
    internal sealed class DrivingLapTiming : MonoBehaviour
    {
        internal sealed class Lap
        {
            public readonly float Total;
            public readonly bool Valid;
            public readonly float[] Splits;
            public readonly bool[] ValidSplits;

            public Lap(float total, bool valid, float[] splits, bool[] validSplits)
            {
                Total = total;
                Valid = valid;
                Splits = (float[])splits.Clone();
                ValidSplits = (bool[])validSplits.Clone();
            }
        }

        LapTimer timer;
        readonly List<Lap> completed = new List<Lap>();
        float[] idealSplits;

        public static DrivingLapTiming GetOrCreate(LapTimer timer)
        {
            var timing = timer.GetComponent<DrivingLapTiming>();
            return timing ? timing : timer.gameObject.AddComponent<DrivingLapTiming>();
        }

        void Awake()
        {
            timer = GetComponent<LapTimer>();
            idealSplits = new float[timer.sectors];
            for (int i = 0; i < idealSplits.Length; i++) idealSplits[i] = float.NaN;
            timer.onLap += Record;
        }

        public int SectorCount => idealSplits.Length;
        public IReadOnlyList<Lap> Completed => completed;
        public IReadOnlyList<float> IdealSplits => idealSplits;
        public float IdealTime { get; private set; } = float.NaN;
        public float Elapsed => timer && timer.isActiveAndEnabled && timer.hasStarted ? Math.Max(0, timer.currentLapTime) : float.NaN;
        public int CurrentSector => timer && timer.isActiveAndEnabled && timer.hasStarted ? timer.currentSector : 0;
        public float CurrentSplit(int index) => timer.currentSectors[index];
        public bool IsCurrentSplitValid(int index) => timer.currentValidSectors[index];

        void Record(float time, bool valid, float[] splits, bool[] validSplits)
        {
            completed.Add(new Lap(time, valid, splits, validSplits));
            float total = 0;
            for (int i = 0; i < idealSplits.Length; i++)
            {
                float split = splits[i];
                if (validSplits[i] && split > 0 && (float.IsNaN(idealSplits[i]) || split < idealSplits[i]))
                    idealSplits[i] = split;
                total += idealSplits[i];
            }
            IdealTime = total;
        }

        void OnDestroy()
        {
            if (timer) timer.onLap -= Record;
        }
    }
}
