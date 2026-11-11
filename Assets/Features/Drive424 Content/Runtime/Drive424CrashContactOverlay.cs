#if UNITY_EDITOR
using UnityEngine;
using VersionCompatibility;

namespace Perrinn.Drive424
{
    public sealed class Drive424CrashContactOverlay : MonoBehaviour
    {
        const int PlotWidth = 282;
        const int PlotHeight = 85;
        const float PanelWidth = 344;
        const float PanelHeight = 183;
        const float ImpactWindowSeconds = .12f;
        static readonly string[] Models = { "Original", "Shared crush" };
        static readonly string[] TimeRanges = { "120 ms", "Full" };
        static readonly Color32 OriginalColor = new Color32(104, 182, 255, 255);
        static readonly Color32 SharedColor = new Color32(255, 173, 96, 255);
        static readonly Color32 PlotBackground = new Color32(20, 27, 36, 255);
        static readonly Color32 GridColor = new Color32(63, 75, 87, 255);

        readonly Color32[] pixels = new Color32[PlotWidth * PlotHeight];
        Drive424CrashContactTest probe;
        Texture2D graph;
        GUIStyle label, small, axis, shortcut;
        GUIStyle originalLegend, sharedLegend, timeTick;
        int model, timeRange, plottedRange = -1, originalRevision = -1, sharedRevision = -1;
        float forceScale = 100, duration = ImpactWindowSeconds;
        float originalPeak, sharedPeak;

        public void Attach(Drive424CrashContactTest target) => probe = target;

        void Update()
        {
            if (probe && UnityInput.GetKeyDown(UnityKey.F7)) Select(1 - model);
        }

        void Select(int next)
        {
            if (next == model) return;
            model = next;
            probe.SetShared(model == 1);
        }

        void OnDestroy()
        {
            if (graph) Destroy(graph);
        }

        void OnGUI()
        {
            if (!probe) return;
            BuildStyles();
            float scale = Mathf.Min(Mathf.Clamp(Screen.height / 850f, .8f, 1.35f),
                Mathf.Min(Screen.width / 380f, Screen.height / 255f));
            if (scale <= 0) return;
            var matrix = GUI.matrix;
            var color = GUI.color;
            int depth = GUI.depth;
            try {
                GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));
                GUI.depth = -10000;
                GUI.color = Color.white;
                var panel = new Rect(16, 42, PanelWidth, PanelHeight);
                if (Event.current.type == EventType.Repaint)
                    Fill(panel, new Color(.044f, .058f, .078f, .96f));
                GUI.BeginGroup(panel);
                try { DrawPanel(); }
                finally { GUI.EndGroup(); }
            } finally {
                GUI.matrix = matrix;
                GUI.color = color;
                GUI.depth = depth;
            }
        }

        void DrawPanel()
        {
            GUI.Label(new Rect(12, 7, 184, 20), "Normal impact force (kN)", label);
            timeRange = GUI.Toolbar(new Rect(198, 7, 134, 22), timeRange, TimeRanges);
            Select(GUI.Toolbar(new Rect(12, 32, 244, 24), model, Models));
            GUI.Label(new Rect(260, 34, 72, 20), "F7 to switch", shortcut);
            if (Event.current.type == EventType.Repaint) {
                RefreshGraph();
                GUI.DrawTexture(new Rect(48, 67, PlotWidth, PlotHeight), graph);
                GUI.Label(new Rect(11, 61, 34, 16), forceScale.ToString("0.#"), axis);
                GUI.Label(new Rect(11, 103, 34, 16), (forceScale / 2).ToString("0.#"), axis);
                GUI.Label(new Rect(11, 145, 34, 16), "0", axis);
                if (probe.Original.Count == 0 && probe.Shared.Count == 0)
                    GUI.Label(new Rect(56, 72, 265, 18), "Waiting for body contact", small);
            }
            GUI.Label(new Rect(48, 151, 70, 16), "0 ms", small);
            GUI.Label(new Rect(153, 151, 72, 16), $"{duration * 500:0} ms", timeTick);
            GUI.Label(new Rect(265, 151, 65, 16), $"{duration * 1000:0} ms", shortcut);
            GUI.Label(new Rect(48, 164, 134, 17), Legend(Models[0], probe.Original, originalPeak), originalLegend);
            GUI.Label(new Rect(185, 164, 145, 17), Legend(Models[1], probe.Shared, sharedPeak), sharedLegend);
        }

        static string Legend(string name, Drive424CrashContactTest.Trace trace, float peak) =>
            trace.Count == 0 ? name : $"{name}  {peak:0.#} kN";

        void BuildStyles()
        {
            if (label != null) return;
            label = new GUIStyle(GUI.skin.label) { fontSize = 13, fontStyle = FontStyle.Bold };
            label.normal.textColor = Color.white;
            small = new GUIStyle(label) { fontSize = 11, fontStyle = FontStyle.Normal };
            small.normal.textColor = new Color(.78f, .83f, .89f);
            axis = new GUIStyle(small) { alignment = TextAnchor.MiddleRight };
            shortcut = new GUIStyle(axis);
            timeTick = new GUIStyle(small) { alignment = TextAnchor.MiddleCenter };
            originalLegend = new GUIStyle(small);
            originalLegend.normal.textColor = OriginalColor;
            sharedLegend = new GUIStyle(small);
            sharedLegend.normal.textColor = SharedColor;
        }

        static void Fill(Rect rect, Color color)
        {
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        void RefreshGraph()
        {
            var original = probe.Original;
            var shared = probe.Shared;
            if (graph && plottedRange == timeRange && originalRevision == original.Revision &&
                sharedRevision == shared.Revision) return;
            if (!graph)
                graph = new Texture2D(PlotWidth, PlotHeight, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            plottedRange = timeRange;
            originalRevision = original.Revision;
            sharedRevision = shared.Revision;

            duration = timeRange == 0 ? ImpactWindowSeconds : Mathf.Max(ImpactWindowSeconds,
                Mathf.Max(original.Count * original.StepSeconds, shared.Count * shared.StepSeconds));
            int originalSamples = VisibleSamples(original);
            int sharedSamples = VisibleSamples(shared);
            originalPeak = VisiblePeak(original, originalSamples);
            sharedPeak = VisiblePeak(shared, sharedSamples);
            float peak = Mathf.Max(originalPeak, sharedPeak);
            float magnitude = Mathf.Pow(10, Mathf.Floor(Mathf.Log10(Mathf.Max(peak, 1))));
            forceScale = peak > 0 ? Mathf.Ceil(peak / magnitude) * magnitude : 100;

            for (int i = 0; i < pixels.Length; i++) pixels[i] = PlotBackground;
            for (int x = 0; x < PlotWidth; x++) {
                pixels[x] = GridColor;
                pixels[PlotHeight / 2 * PlotWidth + x] = GridColor;
                pixels[(PlotHeight - 1) * PlotWidth + x] = GridColor;
            }
            for (int y = 0; y < PlotHeight; y++)
                pixels[y * PlotWidth + PlotWidth / 2] = GridColor;
            Plot(original, originalSamples, OriginalColor);
            Plot(shared, sharedSamples, SharedColor);
            graph.SetPixels32(pixels);
            graph.Apply(false);
        }

        int VisibleSamples(Drive424CrashContactTest.Trace trace) => trace.Count == 0 ? 0
            : Mathf.Min(trace.Count, Mathf.CeilToInt(duration / trace.StepSeconds));

        static float VisiblePeak(Drive424CrashContactTest.Trace trace, int count)
        {
            if (count == trace.Count) return trace.PeakKn;
            float peak = 0;
            for (int index = 0; index < count; index++)
                peak = Mathf.Max(peak, trace.ForceKn(index));
            return peak;
        }

        int TimeColumn(float time) =>
            Mathf.RoundToInt(Mathf.Clamp01(time / duration) * (PlotWidth - 1));

        void Plot(Drive424CrashContactTest.Trace trace, int count, Color32 color)
        {
            int left = 0, previousY = 0;
            for (int index = 0; index < count; index++) {
                int right = TimeColumn((index + 1) * trace.StepSeconds);
                int y = Mathf.RoundToInt(Mathf.Clamp01(trace.ForceKn(index) / forceScale) * (PlotHeight - 1));
                if (index > 0)
                    for (int row = Mathf.Min(previousY, y); row <= Mathf.Max(previousY, y); row++)
                        pixels[row * PlotWidth + left] = color;
                // Each sample is an average over a physics step.
                for (int x = left; x <= right; x++)
                    pixels[y * PlotWidth + x] = color;
                left = right;
                previousY = y;
            }
        }
    }
}
#endif
