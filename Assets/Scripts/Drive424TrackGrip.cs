using System.Collections.Generic;
using VehiclePhysics;

namespace Perrinn424
{
    internal sealed class Drive424TrackGrip
    {
        readonly VPGroundMaterialManager manager;
        readonly Dictionary<GroundMaterial, float> baselines = new Dictionary<GroundMaterial, float>();

        internal Drive424TrackGrip(VPGroundMaterialManager manager)
        {
            this.manager = manager;
            if (manager.groundMaterials != null)
                foreach (var surface in manager.groundMaterials) Capture(surface);
            Capture(manager.fallback);
        }

        internal bool Available => manager && manager.isActiveAndEnabled && baselines.Count > 0;
        internal float Percent { get; private set; } = 100f;
        internal bool Modified => Percent != 100f;

        void Capture(GroundMaterial surface)
        {
            if (surface != null) baselines[surface] = surface.grip;
        }

        internal void Apply(float percent)
        {
            if (Percent == percent) return;
            Percent = percent;
            float multiplier = percent / 100f;
            foreach (var baseline in baselines)
                baseline.Key.grip = baseline.Value * multiplier;
        }
    }
}
