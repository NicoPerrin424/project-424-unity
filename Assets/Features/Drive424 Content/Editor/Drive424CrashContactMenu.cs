using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Perrinn.Drive424.Editor
{
    [InitializeOnLoad]
    public static class Drive424CrashContactMenu
    {
        const string MenuPath = "PERRINN 424/Simulation/Crash contact test";
        const string SessionKey = "Perrinn.Drive424.CrashContactTest";
        static Drive424CrashContactTest probe;
        static Drive424CrashContactOverlay overlay;

        static bool Active => SessionState.GetBool(SessionKey, false);

        static Drive424CrashContactMenu()
        {
            EditorApplication.playModeStateChanged += PlayStateChanged;
            SceneManager.activeSceneChanged += SceneChanged;
            AssemblyReloadEvents.beforeAssemblyReload += Detach;
            if (EditorApplication.isPlaying && Active) ScheduleBind();
        }

        [MenuItem(MenuPath, priority = 12)]
        static void Toggle()
        {
            SessionState.SetBool(SessionKey, !Active);
            Bind();
        }

        [MenuItem(MenuPath, true)]
        static bool ValidateToggle()
        {
            Menu.SetChecked(MenuPath, Active);
            return true;
        }

        static void PlayStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.EnteredPlayMode && Active) ScheduleBind();
            if (state == PlayModeStateChange.ExitingPlayMode) Detach();
        }

        static void SceneChanged(Scene previous, Scene next)
        {
            if (EditorApplication.isPlaying && Active) ScheduleBind();
        }

        static void ScheduleBind()
        {
            EditorApplication.delayCall -= Bind;
            EditorApplication.delayCall += Bind;
        }

        static void Bind()
        {
            if (!EditorApplication.isPlaying || !Active) {
                Detach();
                return;
            }

            var body = Drive424GhostCarDetection.Find();
            if (body && probe && probe.gameObject == body.gameObject) return;
            Detach();
            if (!body || !body.TryGetComponent<Perrinn424CollisionPenalty>(out var penalty) || !penalty.bodyCollider) return;
            var hull = penalty.bodyCollider as MeshCollider;
            if (hull == null || hull.sharedMesh == null || !hull.sharedMesh.isReadable) return;
            probe = body.gameObject.AddComponent<Drive424CrashContactTest>();
            probe.hideFlags = HideFlags.DontSave;
            probe.Attach(hull, hull.sharedMesh.vertices, hull.sharedMesh.bounds.center, false);

            overlay = body.gameObject.AddComponent<Drive424CrashContactOverlay>();
            overlay.hideFlags = HideFlags.DontSave;
            overlay.Attach(probe);
        }

        static void Detach()
        {
            EditorApplication.delayCall -= Bind;
            if (overlay) {
                overlay.enabled = false;
                Object.Destroy(overlay);
            }
            if (probe) {
                probe.enabled = false;
                Object.Destroy(probe);
            }
            overlay = null;
            probe = null;
        }
    }
}
