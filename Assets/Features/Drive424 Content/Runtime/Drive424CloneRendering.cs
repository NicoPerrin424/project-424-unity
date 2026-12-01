using UnityEngine;
using UnityEngine.Rendering;

namespace Perrinn.Drive424
{
    // Cache once after model/lettering creation. Never disable the root, scripts or animated lamps.
    public sealed class Drive424CloneRendering : System.IDisposable
    {
        readonly Renderer[] renderers;
        readonly bool[] originallySuppressed;
        readonly ShadowCastingMode[] originalShadows;
        readonly Projector[] projectors;
        readonly bool[] projectorEnabled;
        readonly Light[] lights;
        readonly int[] lightMasks;
        bool enabled = true;
        float opacity = 1;
        readonly Drive424CloneFade fade;
        public Drive424CloneRendering(GameObject root)
        {
            renderers = root.GetComponentsInChildren<Renderer>(true);
            fade = new Drive424CloneFade(renderers);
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
            ApplyVisibility();
        }
        public void SetOpacity(float value)
        {
            value = Mathf.Clamp01(value);
            fade.SetOpacity(value);
            if (opacity == value) return;
            opacity = value; ApplyVisibility();
        }
        void ApplyVisibility()
        {
            bool value = enabled && opacity > 0;
            bool solid = enabled && opacity == 1;
            for(int i=0;i<projectors.Length;i++)if(projectors[i])projectors[i].enabled=solid && projectorEnabled[i];
            // Lamp scripts retain their enabled animation while hidden. A zero mask
            // prevents their Light output even if they enable it on a later Update.
            for(int i=0;i<lights.Length;i++)if(lights[i])lights[i].cullingMask=solid?lightMasks[i]:0;
            for (int i = 0; i < renderers.Length; i++)
                if(renderers[i]) {
                    renderers[i].forceRenderingOff=!value || originallySuppressed[i];
                    renderers[i].shadowCastingMode=solid?originalShadows[i]:ShadowCastingMode.Off;
                }
        }
        public void Dispose() { SetOpacity(1); SetEnabled(true); fade.Dispose(); }
    }
}
