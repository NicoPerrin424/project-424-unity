#if UNITY_EDITOR
using UnityEditor;

namespace Perrinn.Drive424.Editor
{
    // Run before the Editor's final player/layout pass, also for replays without an account connection.
    [InitializeOnLoad]
    public static class Drive424ReplayEditorLifecycle
    {
        static Drive424ReplayEditorLifecycle()
        {
            EditorApplication.playModeStateChanged += state => {
                if (state == PlayModeStateChange.ExitingPlayMode) Drive424ReplayRuntime.CloseEditorPlayback();
            };
            AssemblyReloadEvents.beforeAssemblyReload += Drive424ReplayRuntime.CloseEditorPlayback;
        }
    }
}
#endif
