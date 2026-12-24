using UnityEngine;

namespace Perrinn424.LiveLink
{
    /// <summary>
    /// Live Link on by default: in every scene (Editor Play Mode and builds) one 424 Telemetry is added to
    /// the driven car, the root PERRINN 424 vehicle with its Perrinn424CarController and non-kinematic
    /// Rigidbody, never a UI object. Scenes are not edited: the component is attached at run time, so
    /// scenes added later, cars spawned late and car swaps are covered too.
    /// Turn it off with PERRINN 424 > Live Link > Enable on driven car (stored in PlayerPrefs).
    /// </summary>
    [AddComponentMenu("")]
    public sealed class LiveLinkBootstrap : MonoBehaviour
    {
        const string EnabledKey = "Perrinn424.LiveLink.Enabled";
        const float CheckSeconds = 0.5f;
        float nextCheck;
        UnityLiveLink attached;

        /// <summary>On unless turned off. Default on, so a fresh install needs no setup.</summary>
        public static bool AutoEnabled
        {
            get => PlayerPrefs.GetInt(EnabledKey, 1) != 0;
            set { PlayerPrefs.SetInt(EnabledKey, value ? 1 : 0); PlayerPrefs.Save(); }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (FindObjectOfType<LiveLinkBootstrap>() != null) return;
            var host = new GameObject("424 Live Link") { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(host);
            host.AddComponent<LiveLinkBootstrap>();
        }

        void Update()
        {
            if (Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + CheckSeconds;
            if (!AutoEnabled) return;
            // Cheap while attached: a destroyed or disabled component makes this null or inactive.
            if (attached != null && attached.isActiveAndEnabled) return;
            attached = FindObjectOfType<UnityLiveLink>();
            if (attached != null) return;
            var car = UnityLiveLink.FindDrivenCar();
            if (car == null) return;
            attached = car.gameObject.AddComponent<UnityLiveLink>();
            Debug.Log("Live Link: 424 Telemetry enabled on " + car.name + ".", car);
        }
    }
}
