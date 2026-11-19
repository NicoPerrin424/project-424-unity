using System;
using System.Globalization;

namespace Perrinn.Drive424
{
    public struct Drive424RacePhase
    {
        public string Label, Cue;
        public int Reds;
        public bool Green;
        public static Drive424RacePhase At(double start, double utc)
        {
            if (start <= 0) return default;
            int untilGreen = (int)Math.Ceiling((start - utc) / 1000);
            if (untilGreen <= -5) return default;
            if (untilGreen > 90) return new Drive424RacePhase { Label = "Next race in " + (int)Math.Ceiling(untilGreen / 60d) + " min" };
            bool grid = untilGreen > 30, green = untilGreen <= 0;
            int seconds = green ? 0 : grid ? untilGreen - 30 : untilGreen;
            return new Drive424RacePhase {
                Label = green ? "Go" : (grid ? "Grid in " : "Start in ") + seconds + " s",
                Reds = green || seconds > 5 ? 0 : grid ? seconds : 6 - seconds,
                Green = green,
                Cue = green || seconds <= 5 ? start.ToString("F0", CultureInfo.InvariantCulture) + ":" + (green ? "green" : grid ? "grid" : "start") + ":" + seconds : null
            };
        }
    }
}
