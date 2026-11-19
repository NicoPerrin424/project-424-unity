using UnityEngine;
using UnityEngine.Rendering;

namespace Perrinn.Drive424
{
    // Cache once after model/lettering creation. Never disable the root, scripts or animated lamps.
    public sealed class Drive424CloneRendering
    {
        readonly Renderer[] renderers;
        readonly bool[] originallySuppressed;
        readonly ShadowCastingMode[] originalShadows;
        readonly Projector[] projectors;
        readonly bool[] projectorEnabled;
        bool enabled = true;
        public Drive424CloneRendering(GameObject root)
        {
            renderers = root.GetComponentsInChildren<Renderer>(true);
            originallySuppressed = new bool[renderers.Length];
            projectors=root.GetComponentsInChildren<Projector>(true);projectorEnabled=new bool[projectors.Length];
            for(int i=0;i<projectors.Length;i++)projectorEnabled[i]=projectors[i].enabled;
            originalShadows=new ShadowCastingMode[renderers.Length];
            for(int i=0;i<renderers.Length;i++) {
                originallySuppressed[i]=renderers[i].forceRenderingOff;
                originalShadows[i]=renderers[i].shadowCastingMode;
            }
        }
        public void SetEnabled(bool value)
        {
            if (enabled == value) return;
            enabled = value;
            for(int i=0;i<projectors.Length;i++)if(projectors[i])projectors[i].enabled=value && projectorEnabled[i];
            for (int i = 0; i < renderers.Length; i++)
                if(renderers[i]) {
                    renderers[i].forceRenderingOff=!value || originallySuppressed[i];
                    renderers[i].shadowCastingMode=value?originalShadows[i]:ShadowCastingMode.Off;
                }
        }
    }
}
