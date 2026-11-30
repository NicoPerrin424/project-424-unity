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
        readonly Light[] lights;
        readonly int[] lightMasks;
        bool enabled = true;
        public Drive424CloneRendering(GameObject root)
        {
            renderers = root.GetComponentsInChildren<Renderer>(true);
            originallySuppressed = new bool[renderers.Length];
            projectors=root.GetComponentsInChildren<Projector>(true);projectorEnabled=new bool[projectors.Length];
            for(int i=0;i<projectors.Length;i++)projectorEnabled[i]=projectors[i].enabled;
            lights=root.GetComponentsInChildren<Light>(true);lightMasks=new int[lights.Length];
            for(int i=0;i<lights.Length;i++)lightMasks[i]=lights[i].cullingMask;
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
            // Lamp scripts retain their enabled animation while hidden. A zero mask
            // prevents their Light output even if they enable it on a later Update.
            for(int i=0;i<lights.Length;i++)if(lights[i])lights[i].cullingMask=value?lightMasks[i]:0;
            for (int i = 0; i < renderers.Length; i++)
                if(renderers[i]) {
                    renderers[i].forceRenderingOff=!value || originallySuppressed[i];
                    renderers[i].shadowCastingMode=value?originalShadows[i]:ShadowCastingMode.Off;
                }
        }
    }
}
