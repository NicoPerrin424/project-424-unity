#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
namespace Perrinn.Drive424.Editor
{
    // Bounded local capture controls in the Game-view diagnosis panel.
    public sealed class Drive424CloneCapturePanel
    {
        public const int Height=64;
        public void Draw(Drive424LiveRuntime session,Rect area,GUIStyle label)
        {
            GUI.BeginGroup(area);
            try {
                var capture=session.GetComponent<Drive424CloneCapture>();
                using(new EditorGUI.DisabledScope(capture && capture.Saving))
                    if(GUI.Button(new Rect(12,0,364,26),new GUIContent(capture && capture.Recording?"Stop and save capture":"Start capture","Local capture; twenty-minute maximum."))) {
                        if(capture && capture.Recording)capture.StopCapture();
                        else {
                            if(!capture)capture=session.gameObject.AddComponent<Drive424CloneCapture>();
                            capture.Begin(session);
                        }
                    }
                if(capture && capture.Saving)GUI.Label(new Rect(12,32,364,22),"Saving capture…",label);
                else if(capture && !string.IsNullOrEmpty(capture.SavedPath)) {
                    if(GUI.Button(new Rect(12,32,364,22),new GUIContent("Show capture"+(capture.StopReason=="Stopped"?"":" · "+capture.StopReason),capture.SavedPath)))EditorUtility.RevealInFinder(capture.SavedPath);
                } else if(capture && !string.IsNullOrEmpty(capture.Status) && !capture.Recording)
                    GUI.Label(new Rect(12,32,364,22),new GUIContent("Capture unavailable",capture.Status),label);
            } finally {GUI.EndGroup();}
        }
    }
}
#endif
