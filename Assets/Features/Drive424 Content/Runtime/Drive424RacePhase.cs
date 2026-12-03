using System;
using System.Globalization;

namespace Perrinn.Drive424
{
    public struct Drive424RacePhase
    {
        public string Label, Cue;
        public int Reds;
        public bool Green, LightsVisible;
        public static Drive424RacePhase At(double start, double utc, double finalRed = 0, double firstRed = 0)
        {
            if (start <= 0) return default;
            if (utc >= start + 1000) return default;
            double scheduled = firstRed > 0 ? firstRed : finalRed > 0 ? finalRed : start;
            int untilGreen = (int)Math.Ceiling((scheduled - utc) / 1000);
            if (untilGreen > 90) return new Drive424RacePhase { Label = "Next race in " + (int)Math.Ceiling(untilGreen / 60d) + " min" };
            bool green = utc >= start, grid = !green && untilGreen > 30;
            int seconds = green ? 0 : grid ? untilGreen - 30 : Math.Max(0, untilGreen);
            int reds = green || seconds > 5 ? 0 : grid ? seconds : 6 - seconds;
            if (!grid && !green && finalRed > 0)
                reds = utc < finalRed - 4000 ? 0 : Math.Min(5, 1 + (int)Math.Floor((utc - finalRed + 4000) / 1000));
            return new Drive424RacePhase {
                Label = green ? "Go" : !grid && finalRed > 0
                    ? (reds > 0 ? "Start" : "Lights in " + seconds + " s")
                    : (grid ? "Grid in " : "Start in ") + seconds + " s",
                Reds = reds,
                Green = green,
                // Begin with the five-second warning before grid placement,
                // then retain the unlit lamps while waiting for the start.
                LightsVisible = utc >= scheduled - 35000,
                Cue = green || reds > 0 ? start.ToString("F0", CultureInfo.InvariantCulture) + ":" + (green ? "green" : grid ? "grid" : "start") + ":" + reds : null
            };
        }
    }
}
