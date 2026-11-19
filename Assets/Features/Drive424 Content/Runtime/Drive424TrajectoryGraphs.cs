#if UNITY_EDITOR
using System;
using System.Globalization;
using UnityEngine;

namespace Perrinn.Drive424
{
    // Six cached plots, one shared pixel buffer, repaint at the panel's existing 10 Hz.
    public sealed class Drive424TrajectoryGraphs : IDisposable
    {
        public const int Width = 330, Height = 90;
        public static readonly Color PhysicsColour = new Color(.35f, .65f, 1), GraphicsColour = new Color(.4f, 1, .65f);
        readonly Color32[] pixels = new Color32[Width * Height];
        Texture2D lateral, vertical, longitudinal, pitch, roll, yaw;
        float lateralRange, verticalRange, longitudinalRange, pitchRange, rollRange, yawRange;
        public void Paint(Drive424TrajectoryHistory history, double now,bool fullAxes=true)
        {
            lateralRange = history.Range(now, false); verticalRange = history.Range(now, true);
            Paint(ref lateral, history, now, 0, lateralRange);
            Paint(ref vertical, history, now, 1, verticalRange);
            if(!fullAxes)return;
            longitudinalRange = history.Range(now, 2);
            Paint(ref longitudinal, history, now, 2, longitudinalRange);
            pitchRange = history.Range(now, 3); rollRange = history.Range(now, 4);
            Paint(ref pitch, history, now, 3, pitchRange);
            Paint(ref roll, history, now, 4, rollRange);
            yawRange = history.Range(now, 5); Paint(ref yaw, history, now, 5, yawRange);
        }
        public void Draw(GUIStyle style, int seat, bool hasLongitudinalReference = true, int yOffset=0, bool unified=false)
        {
            GUI.color = PhysicsColour; GUI.Label(new Rect(42, 384+yOffset, 160, 20), hasLongitudinalReference?"Clone − original":"Clone − reference lap", style);
            GUI.color = GraphicsColour; GUI.Label(new Rect(184, 384+yOffset, 180, 20), hasLongitudinalReference?"Prediction − original":"Prediction − reference lap", style);
            GUI.color = Color.white;
            Draw(lateral, lateralRange, 408+yOffset, "Lateral · m · +right / −left", style);
            Draw(vertical, verticalRange, 552+yOffset, "Vertical · m · +above / −below", style);
            if(!hasLongitudinalReference)return;
            Draw(longitudinal, longitudinalRange, 696+yOffset, hasLongitudinalReference
                ? "Longitudinal · m · +ahead / −behind" : "Longitudinal · single-car test only", style);
            Draw(pitch, pitchRange, 840+yOffset, "Pitch · ° · +nose up / −nose down", style);
            Draw(roll, rollRange, 984+yOffset, "Roll · ° · +right down / −left down", style);
            Draw(yaw, yawRange, 1128+yOffset, "Yaw · ° · +right / −left", style);
        }
        static string Number(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);
        static void Draw(Texture2D texture, float range, int y, string title, GUIStyle style)
        {
            GUI.Label(new Rect(42, y, Width, 20), title, style);
            if (texture) GUI.DrawTexture(new Rect(42, y + 24, Width, Height), texture);
            GUI.Label(new Rect(2, y + 16, 40, 20), "+" + Number(range), style);
            GUI.Label(new Rect(16, y + 60, 26, 20), "0", style);
            GUI.Label(new Rect(2, y + 102, 40, 20), "−" + Number(range), style);
            GUI.Label(new Rect(42, y + 118, 130, 20), "10 s", style);
            GUI.Label(new Rect(338, y + 118, 38, 20), "Now", style);
        }
        void Paint(ref Texture2D texture, Drive424TrajectoryHistory history, double now, int axis, float range)
        {
            if (!texture) texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(25, 31, 39, 255);
            for (int x = 0; x < Width; x++) pixels[Mathf.RoundToInt((Height - 1) * .5f) * Width + x] = new Color32(105, 113, 125, 255);
            Trace(history, now, axis, range, false); Trace(history, now, axis, range, true);
            texture.SetPixels32(pixels); texture.Apply(false);
        }
        void Trace(Drive424TrajectoryHistory history, double now, int axis, float range, bool graphics)
        {
            bool connected = false, previousGap = false; int px = 0, py = 0, segment = -1; double previousTime = 0;
            Color32 colour = graphics ? GraphicsColour : PhysicsColour;
            for (int i = 0; i < history.Count; i++) {
                var sample = history.At(i); double age = now - sample.Time;
                var measured = Drive424TrajectoryHistory.Read(sample, axis, graphics);
                float value = measured.Value;
                if (age < 0 || age > Drive424TrajectoryHistory.Seconds) { connected = false; continue; }
                int x = Mathf.Clamp(Mathf.RoundToInt((1 - (float)(age / Drive424TrajectoryHistory.Seconds)) * (Width - 1)), 0, Width - 1);
                float minimum = measured.Min, maximum = measured.Max;
                // Preserve every captured excursion in the bucket, including one that
                // returned to zero before the next texture repaint.
                if (!float.IsNaN(minimum) && !float.IsNaN(maximum)) Line(x, Y(minimum, range), x, Y(maximum, range), colour, graphics);
                if (float.IsNaN(value) || float.IsInfinity(value)) { connected = false; continue; }
                int y = Y(value, range); bool gap = measured.Gap;
                if (connected && !gap && !previousGap && segment == sample.Segment && sample.Time - previousTime < .35) Line(px, py, x, y, colour, graphics);
                else Dot(x, y, colour, graphics);
                connected = true; px = x; py = y; segment = sample.Segment; previousTime = sample.Time; previousGap = gap;
            }
        }
        static int Y(float value, float range) => Mathf.RoundToInt((Mathf.Clamp(value / range, -1, 1) + 1) * .5f * (Height - 1));
        void Dot(int x, int y, Color32 colour, bool graphics)
        {
            // Both traces are continuous. A wider physics stroke remains visible around
            // the graphics stroke when the two coincide, without inventing data gaps.
            int start = graphics ? y : y - 1;
            for (int row = Mathf.Max(0, start); row <= Mathf.Min(Height - 1, y + 1); row++)
                pixels[row * Width + x] = colour;
        }
        void Line(int x, int y, int endX, int endY, Color32 colour, bool graphics)
        {
            int dx = Mathf.Abs(endX - x), dy = -Mathf.Abs(endY - y);
            int sx = x < endX ? 1 : -1, sy = y < endY ? 1 : -1, error = dx + dy;
            while (true) {
                Dot(x, y, colour, graphics);
                if (x == endX && y == endY) break;
                int twice = 2 * error;
                if (twice >= dy) { error += dy; x += sx; }
                if (twice <= dx) { error += dx; y += sy; }
            }
        }
        public void Dispose()
        {
            if (lateral) UnityEngine.Object.DestroyImmediate(lateral);
            if (vertical) UnityEngine.Object.DestroyImmediate(vertical);
            if (longitudinal) UnityEngine.Object.DestroyImmediate(longitudinal);
            if (pitch) UnityEngine.Object.DestroyImmediate(pitch);
            if (roll) UnityEngine.Object.DestroyImmediate(roll);
            if (yaw) UnityEngine.Object.DestroyImmediate(yaw);
            lateral = vertical = longitudinal = pitch = roll = yaw = null;
        }
    }
}
#endif
