using UnityEngine;

namespace Perrinn424.UI
{
    // Desktop and VR can both own a menu during a presentation change.
    internal sealed class DrivingMenuAudio
    {
        static int owners;
        static bool previouslyPaused;
        bool active;

        public void SetPaused(bool value)
        {
            if (active == value) return;
            active = value;
            if (active)
            {
                if (owners++ == 0) previouslyPaused = AudioListener.pause;
                AudioListener.pause = true;
            }
            else if (--owners == 0)
                AudioListener.pause = previouslyPaused;
        }
    }
}
