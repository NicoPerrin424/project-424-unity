using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace Perrinn.Drive424
{
    /// <summary>Physical driver lettering on both front side panels and the fixed rear bodywork.</summary>
    public sealed class Drive424DriverLabel : MonoBehaviour
    {
        GameObject lettering;
        Font font;
        Material material;
        public string DisplayName { get; private set; }
        public Renderer[] NameRenderers => lettering ? lettering.GetComponentsInChildren<Renderer>() : Array.Empty<Renderer>();

        public void Initialize(Transform car, Drive424AppearanceData appearance)
        {
            Clear();
            DisplayName = appearance?.displayName;
            if (!car || appearance == null || string.IsNullOrWhiteSpace(appearance.displayName)) return;
            var shader = Resources.Load<Shader>("Drive424DriverName");
            if (!shader) throw new InvalidOperationException("Driver lettering shader is missing.");
            font = Resources.GetBuiltinResource<Font>("Arial.ttf");
            font.RequestCharactersInTexture(appearance.displayName, 128, FontStyle.Bold);
            material = new Material(shader) { name = "Driver name (runtime)", hideFlags = HideFlags.DontSave };
            material.mainTexture = font.material.mainTexture;
            Font.textureRebuilt += RefreshAtlas;
            lettering = new GameObject("Driver names");
            lettering.transform.SetParent(car, false);
            lettering.hideFlags = hideFlags;
            var sideInk = appearance.DarkPaint ? Color.white : Color.black;
            // Coordinates are in the authored 424 car frame; Z=0 is the front axle plane.
            // The panel surface is X=+/-0.95145; a 2mm offset avoids z-fighting.
            Add("Right side", appearance.displayName, new Vector3(.9535f, .4f, -.64f), Quaternion.Euler(0, -90, 0), sideInk, .11f, .66f);
            Add("Left side", appearance.displayName, new Vector3(-.9535f, .4f, -.64f), Quaternion.Euler(0, 90, 0), sideInk, .11f, .66f);
            // Fixed black bodywork below the wing; left as viewed from behind.
            Add("Rear left", appearance.displayName, new Vector3(-.5f, .365f, -3.747f), Quaternion.identity, Color.white, .06f, .3f);
        }

        public void SetDarkPaint(bool dark)
        {
            if (!lettering) return;
            foreach (var text in lettering.GetComponentsInChildren<TextMesh>(true))
                text.color = text.name == "Rear left" || dark ? Color.white : Color.black;
        }

        void Add(string location, string name, Vector3 position, Quaternion rotation, Color colour, float height, float width)
        {
            var go = new GameObject(location) { hideFlags = hideFlags };
            go.transform.SetParent(lettering.transform, false);
            go.transform.localPosition = position;
            go.transform.localRotation = rotation;
            var text = go.AddComponent<TextMesh>();
            text.text = name; text.richText = false; text.font = font; text.fontSize = 128;
            text.fontStyle = FontStyle.Bold; text.anchor = TextAnchor.MiddleCenter;
            text.alignment = TextAlignment.Center; text.color = colour; text.characterSize = .1f;
            var renderer = go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off; renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            var size = renderer.localBounds.size;
            if (size.x > 0 && size.y > 0) go.transform.localScale = Vector3.one * Mathf.Min(height / size.y, width / size.x);
        }

        void RefreshAtlas(Font rebuilt) { if (rebuilt == font && material) material.mainTexture = font.material.mainTexture; }
        void Clear()
        {
            Font.textureRebuilt -= RefreshAtlas;
            if (lettering) { if (Application.isPlaying) Destroy(lettering); else DestroyImmediate(lettering); }
            if (material) { if (Application.isPlaying) Destroy(material); else DestroyImmediate(material); }
            lettering = null; material = null; font = null;
        }
        void OnDestroy() { Clear(); }
    }
}
