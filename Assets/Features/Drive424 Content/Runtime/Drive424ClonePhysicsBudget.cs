using System;

namespace Perrinn.Drive424
{
    // Per-computer selection only; distance inputs are from accepted local predictions.
    public sealed class Drive424ClonePhysicsBudget
    {
        public const int Maximum = 2;
        public const float SwitchMargin = 2;
        readonly bool[] selected;
        public Drive424ClonePhysicsBudget(int capacity) { selected = new bool[capacity]; }
        public bool Allows(int slot) => selected[slot];
        public void Select(float[] distances)
        {
            if (distances.Length != selected.Length) throw new ArgumentException("Clone slot counts must match.");
            int first = Nearest(distances, -1);
            int second = Nearest(distances, first);
            for (int slot = 0; slot < selected.Length; slot++) selected[slot] = slot == first || slot == second;
        }
        int Nearest(float[] distances, int excluded)
        {
            int best = -1;
            float bestScore = float.PositiveInfinity;
            for (int slot = 0; slot < selected.Length; slot++) {
                float distance = distances[slot];
                if (slot == excluded || float.IsNaN(distance) || float.IsInfinity(distance) || distance < 0) continue;
                float score = distance - (selected[slot] ? SwitchMargin : 0);
                if (score < bestScore || (score == bestScore && selected[slot] && !selected[best])) {
                    best = slot; bestScore = score;
                }
            }
            return best;
        }
    }
}
