#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Perrinn.Drive424.Editor
{
    // Presentation only, scoped to one Editor connection. Never written into scene or prefab assets.
    public sealed class Drive424EditorPairAppearance : IDisposable
    {
        [Serializable] public sealed class Handoff { public Drive424AppearanceData driverAppearance; }
        readonly List<Action> restore = new List<Action>();
        Drive424DriverLabel label;
        Drive424UserSetup setup;
        public Drive424EditorPairAppearance(GameObject car, Drive424AppearanceData data, string accountUid)
        {
            if (!car || data == null || data.version != 1 || string.IsNullOrEmpty(accountUid) || data.accountUid != accountUid
                || string.IsNullOrWhiteSpace(data.displayName) || new System.Globalization.StringInfo(data.displayName).LengthInTextElements > 100
                || data.displayName.Any(c => char.IsControl(c) || c == '\u2028' || c == '\u2029')
                || !Drive424AppearanceData.ColourIds.Contains(data.colourId)) throw new InvalidDataException("Invalid Editor driver appearance.");
            var existing = car.GetComponent<Drive424DriverLabel>();
            if (existing && (existing.hideFlags & HideFlags.DontSaveInEditor) == 0)
                throw new InvalidOperationException("A driver identity is already attached to this car.");
            foreach (var renderer in car.GetComponentsInChildren<Renderer>(true)) {
                var materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++) {
                    if (!materials[i]) continue;
                    bool paint = materials[i].name == "CAD White" && materials[i].HasProperty("_Color");
                    bool brandingInk = materials[i].shader && materials[i].shader.name == "PERRINN/CAD Branding" && materials[i].HasProperty("_InkColor");
                    if (!paint && !brandingInk) continue;
                    int slot = i; var saved = new MaterialPropertyBlock(); renderer.GetPropertyBlock(saved, slot);
                    restore.Add(() => { if (renderer) renderer.SetPropertyBlock(saved.isEmpty ? null : saved, slot); });
                }
            }
            foreach (var branding in car.GetComponentsInChildren<Perrinn424CadBranding>(true)) {
                var saved = branding.DarkPaint;
                restore.Add(() => { if (branding) branding.SetDarkPaint(saved); });
            }
            data.carSetup?.Validate();
            try {
                setup = Drive424UserSetup.Apply(car, data.carSetup);
                if (existing) UnityEngine.Object.DestroyImmediate(existing); // Retire the Editor's Nico placeholder.
                Drive424CarPaint.Apply(car, data.colourId);
                label = car.AddComponent<Drive424DriverLabel>();
                label.Initialize(car.transform, data);
            } catch { Dispose(); throw; }
        }
        public void Dispose()
        {
            if (setup) setup.Dispose();
            setup = null;
            if (label) UnityEngine.Object.DestroyImmediate(label);
            label = null;
            foreach (var apply in restore) apply();
            restore.Clear();
        }
    }
}
#endif
