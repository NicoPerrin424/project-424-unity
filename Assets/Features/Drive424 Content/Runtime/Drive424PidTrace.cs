#if UNITY_EDITOR
using System;
using UnityEngine;

namespace Perrinn.Drive424.Editor
{
    // Paired traces share one bounded history, symmetric Y range and cached texture.
    public sealed class Drive424PidTrace : IDisposable
    {
        public const int Capacity = 201;
        public const double WindowSeconds = 10;
        const int Width = 200, Height = 48;
        public static readonly Color32 FrontColor = new Color32(80, 195, 255, 255);
        public static readonly Color32 RearColor = new Color32(255, 175, 65, 255);
        public struct Sample { public double Time; public Vector4 Forces, RearForces; public bool Valid, RearValid; }
        readonly Sample[] samples = new Sample[Capacity];
        readonly Color32[] pixels = new Color32[Width * Height * 4];
        readonly float minimumScale;
        int next, count;
        bool dirty = true;
        Texture2D texture;
        public Drive424PidTrace(float minimumScale = 1)
        {
            if (float.IsNaN(minimumScale) || float.IsInfinity(minimumScale) || minimumScale <= 0)
                throw new ArgumentOutOfRangeException(nameof(minimumScale));
            this.minimumScale = minimumScale;
            ScaleMaximum = minimumScale;
        }
        public int Count => count;
        public Sample Latest => count == 0 ? default : Get(count - 1);
        public float ScaleMaximum { get; private set; } = 1;
        public Sample Get(int index)
        {
            if (index < 0 || index >= count) throw new ArgumentOutOfRangeException(nameof(index));
            return samples[(next - count + index + Capacity) % Capacity];
        }
        public void Add(double time, Vector4 forces, bool valid)
            => Add(time, forces, Vector4.zero, valid);
        public void Add(double time, Vector4 forces, Vector4 rearForces, bool valid, bool? rearValid = null)
        {
            if (double.IsNaN(time) || double.IsInfinity(time)) return;
            if (count > 0 && time < Latest.Time) { next = count = 0; }
            bool frontFinite = true, rearFinite = true;
            for (int i = 0; i < 4; i++) {
                frontFinite &= !float.IsNaN(forces[i]) && !float.IsInfinity(forces[i]);
                rearFinite &= !float.IsNaN(rearForces[i]) && !float.IsInfinity(rearForces[i]);
            }
            bool secondValid = rearValid.HasValue ? rearValid.Value && rearFinite : valid && frontFinite && rearFinite;
            valid &= frontFinite && (rearValid.HasValue || rearFinite);
            var sample = new Sample { Time = time, Forces = valid ? forces : Vector4.zero,
                RearForces = secondValid ? rearForces : Vector4.zero, Valid = valid, RearValid = secondValid };
            if (count > 0 && time == Latest.Time) samples[(next + Capacity - 1) % Capacity] = sample;
            else {
                samples[next] = sample; next = (next + 1) % Capacity; count = Mathf.Min(Capacity, count + 1);
            }
            for (int i = 0; i < Capacity && count > 0 && time - Get(0).Time > WindowSeconds; i++) count--;
            float largest = minimumScale;
            for (int i = 0; i < count; i++) {
                var point = Get(i);
                for (int channel = 0; channel < 4; channel++) {
                    if (point.Valid) largest = Mathf.Max(largest, Mathf.Abs(point.Forces[channel]));
                    if (point.RearValid) largest = Mathf.Max(largest, Mathf.Abs(point.RearForces[channel]));
                }
            }
            float power = Mathf.Pow(10, Mathf.Floor(Mathf.Log10(largest)));
            float fraction = largest / power;
            ScaleMaximum = (fraction <= 1.000001f ? 1 : fraction <= 2.000001f ? 2 : fraction <= 5.000001f ? 5 : 10) * power;
            dirty = true;
        }
        public void Draw(Rect area, int channel)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (texture == null) {
                texture = new Texture2D(Width, Height * 4, TextureFormat.RGBA32, false) {
                    filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave
                };
                dirty = true;
            }
            if (dirty) Render();
            GUI.DrawTextureWithTexCoords(area, texture, new Rect(0, channel / 4f, 1, .25f));
        }
        void Render()
        {
            var background = new Color32(19, 22, 26, 255);
            var grid = new Color32(47, 53, 61, 255);
            for (int i = 0; i < pixels.Length; i++) pixels[i] = background;
            for (int channel = 0; channel < 4; channel++) {
                int row = channel * Height;
                for (int x = 0; x < Width; x++) {
                    pixels[(row + 1) * Width + x] = grid;
                    pixels[(row + Height - 2) * Width + x] = grid;
                    pixels[(row + Height / 2) * Width + x] = grid;
                }
                for (int x = Width / 4; x < Width; x += Width / 4)
                    for (int y = 0; y < Height; y++) pixels[(row + y) * Width + x] = grid;
                for (int axle = 0; axle < 2; axle++) {
                    bool previousValid = false; int previousX = 0, previousY = 0; double previousTime = 0;
                    for (int i = 0; i < count; i++) {
                        var point = Get(i);
                        int x = Mathf.Clamp(Mathf.RoundToInt((float)((point.Time - Latest.Time + WindowSeconds) / WindowSeconds) * (Width - 1)), 0, Width - 1);
                        int y = row + 1 + Mathf.RoundToInt((Mathf.Clamp((axle == 0 ? point.Forces[channel] : point.RearForces[channel]) / ScaleMaximum, -1, 1) + 1) * .5f * (Height - 3));
                        bool valid = axle == 0 ? point.Valid : point.RearValid;
                        if (valid && previousValid && point.Time - previousTime <= .15)
                            Line(previousX, previousY, x, y, row, axle == 0 ? FrontColor : RearColor, axle == 1);
                        previousValid = valid; previousX = x; previousY = y; previousTime = point.Time;
                    }
                }
            }
            texture.SetPixels32(pixels); texture.Apply(false, false); dirty = false;
        }
        void Line(int x0, int y0, int x1, int y1, int row, Color32 color, bool dashed)
        {
            int dx = Mathf.Abs(x1 - x0), dy = -Mathf.Abs(y1 - y0), sx = x0 < x1 ? 1 : -1, sy = y0 < y1 ? 1 : -1;
            int error = dx + dy;
            for (int i = 0; i < Width + Height; i++) {
                // Dashed rear remains distinguishable when both forces coincide.
                if (!dashed || x0 % 6 < 3) {
                    pixels[y0 * Width + x0] = color;
                    if (y0 + 1 < row + Height - 1) pixels[(y0 + 1) * Width + x0] = color;
                }
                if (x0 == x1 && y0 == y1) break;
                int twice = error * 2;
                if (twice >= dy) { error += dy; x0 += sx; }
                if (twice <= dx) { error += dx; y0 += sy; }
            }
        }
        public void Dispose()
        {
            if (texture != null) {
                if (Application.isPlaying) UnityEngine.Object.Destroy(texture);
                else UnityEngine.Object.DestroyImmediate(texture);
                texture = null;
            }
            next = count = 0; ScaleMaximum = minimumScale; dirty = true;
        }
    }
}
#endif
