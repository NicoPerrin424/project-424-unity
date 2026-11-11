using UnityEngine;
using VehiclePhysics.Timing;

namespace Perrinn424.UI
{
    public class LapTimerListener : MonoBehaviour
    {
        private LapTimer lapTimer;
        [SerializeField]
        private LapTimeTable lapTimeTable = default;

        private void OnEnable()
        {
            lapTimer = FindObjectOfType<LapTimer>();
            if (lapTimer != null)
            {
                // The serialized count is available even when the timer's OnEnable runs after the HUD's.
                lapTimeTable.SetTrackSectorCount(lapTimer.sectors);
                lapTimer.onSector += OnSector;
            }
        }

        private void OnSector(int sector, float sectorTime)
        {
            lapTimeTable.AddSector(sectorTime);
        }

        private void OnDisable()
        {
            if (lapTimer != null)
            {
                lapTimer.onSector -= OnSector;
            }
        }

        private void Update()
        {
            if (lapTimer != null)
            {
                lapTimeTable.UpdateRollingTime(lapTimer.currentSectorTime, lapTimer.currentLapTime);
            }
        }
    }
}
