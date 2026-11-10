using System;
using System.IO;
using System.Globalization;
using System.Collections.Generic;
using Perrinn424;

// Dry mono powertrain comparison, not a Unity cockpit/track capture.
// Compiles with the exact production synthesis class; no duplicated sound algorithm.
class RenderReview
{
    const int Rate = 48000;
    static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    class Row { public double time; public float frontRpm, rearRpm, frontTorque, rearTorque; }

    static void Main(string[] args)
    {
        string root = args[0], output = args[1];
        double start = double.Parse(args[2], Invariant), duration = double.Parse(args[3], Invariant);
        if (start < 0 || duration <= 0 || duration > 60) throw new ArgumentException("Choose 0–60 seconds.");
        Directory.CreateDirectory(output);
        var rows = new List<Row>();
        string csv = Path.Combine(root, "Assets/Replays/Telemetry CSV/Telemetry 2021-06-07 1550 UTC - 01 MGUs and Platform.csv");
        using (var reader = new StreamReader(csv))
        {
            reader.ReadLine();
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                var fields = line.Split(',');
                double time = double.Parse(fields[0], Invariant);
                if (rows.Count > 0 && time <= rows[rows.Count - 1].time) break; // first complete run only
                rows.Add(new Row { time = time, frontRpm = F(fields[4]), rearRpm = F(fields[5]),
                    frontTorque = F(fields[12]), rearTorque = F(fields[13]) });
            }
        }
        if (rows.Count < 2 || start < rows[0].time || start + duration > rows[rows.Count - 1].time)
            throw new ArgumentException("Section must lie inside the recorded run.");
        float[] loop; int loopRate;
        ReadWave(Path.Combine(root, "Assets/Vehicle Physics Pro/Sample Assets/Art/Audio/gearwhine.wav"), out loop, out loopRate);
        int count = (int)(duration * Rate), cursor = 0;
        var before = new float[count]; var after = new float[count];
        var front = new MguMotorSound(Rate); var rear = new MguMotorSound(Rate, 425);
        var fb = new float[960]; var rb = new float[960];
        double frontPosition = 0, rearPosition = 0;
        var sourceRows = new List<string> { "TIME,FRONT_RPM,REAR_RPM,FRONT_TORQUE,REAR_TORQUE" };
        var timer = System.Diagnostics.Stopwatch.StartNew();
        for (int offset = 0; offset < count; offset += fb.Length)
        {
            double time = start + (double)offset / Rate;
            while (cursor + 1 < rows.Count - 1 && rows[cursor + 1].time <= time) cursor++;
            Row a = rows[cursor], b = rows[cursor + 1];
            float fraction = (float)((time - a.time) / (b.time - a.time));
            float fr = Lerp(a.frontRpm, b.frontRpm, fraction), rr = Lerp(a.rearRpm, b.rearRpm, fraction);
            float ft = Lerp(a.frontTorque, b.frontTorque, fraction), rt = Lerp(a.rearTorque, b.rearTorque, fraction);
            sourceRows.Add(string.Join(",", time.ToString("F3", Invariant), fr.ToString(Invariant),
                rr.ToString(Invariant), ft.ToString(Invariant), rt.ToString(Invariant)));
            front.SetOperatingPoint(fr, ft, 400); rear.SetOperatingPoint(rr, rt, 400);
            front.Render(fb); rear.Render(rb);
            for (int j = 0; j < fb.Length && offset + j < count; j++)
            {
                // Original prefab gain laws, including Unity AudioSource pitch/volume clamps.
                double fp = Math.Min(3, .007 * Math.Abs(fr)), rp = Math.Min(3, .007 * Math.Abs(rr));
                double fv = Math.Min(1, .2 + .003 * Math.Abs(ft)) * Math.Min(1, fp / .05);
                double rv = Math.Min(1, .2 + .003 * Math.Abs(rt)) * Math.Min(1, rp / .05);
                before[offset + j] = (float)(.5 * (ReadLoop(loop, frontPosition) * fv + ReadLoop(loop, rearPosition) * rv));
                after[offset + j] = .5f * .65f * (fb[j] + rb[j]);
                frontPosition = (frontPosition + fp * loopRate / Rate) % loop.Length;
                rearPosition = (rearPosition + rp * loopRate / Rate) % loop.Length;
            }
        }
        Console.WriteLine("Render milliseconds: " + timer.ElapsedMilliseconds);
        Fade(before); Fade(after);
        double beforeRms = Rms(before), afterRms = Rms(after);
        double target = Math.Min(.12, Math.Min(beforeRms * .9 / Peak(before), afterRms * .9 / Peak(after)));
        Scale(before, target / beforeRms); Scale(after, target / afterRms);
        WriteWave(Path.Combine(output, "424-before.wav"), before);
        WriteWave(Path.Combine(output, "424-after.wav"), after);
        var comparison = new float[before.Length + Rate + after.Length];
        Array.Copy(before, comparison, before.Length);
        Array.Copy(after, 0, comparison, before.Length + Rate, after.Length);
        WriteWave(Path.Combine(output, "424-before-then-after.wav"), comparison);
        File.WriteAllLines(Path.Combine(output, "telemetry-section.csv"), sourceRows);
        Console.WriteLine("Section " + start + "–" + (start + duration) + " s; matched RMS " + target.ToString("F4", Invariant));
        Console.WriteLine("Peaks: before=" + Peak(before).ToString("F4", Invariant) + ", after=" + Peak(after).ToString("F4", Invariant));
    }

    static float F(string s) => float.Parse(s, Invariant);
    static float Lerp(float a, float b, float f) => a + (b - a) * f;
    static double ReadLoop(float[] data, double position)
    {
        int index = (int)position;
        return data[index] + (data[(index + 1) % data.Length] - data[index]) * (position - index);
    }
    static double Rms(float[] values) { double sum = 0; foreach (float v in values) sum += v * v; return Math.Sqrt(sum / values.Length); }
    static double Peak(float[] values) { double peak = 0; foreach (float v in values) peak = Math.Max(peak, Math.Abs(v)); return peak; }
    static void Scale(float[] values, double gain) { for (int i = 0; i < values.Length; i++) values[i] *= (float)gain; }
    static void Fade(float[] values)
    {
        for (int i = 0; i < Rate / 50; i++)
        {
            float gain = (float)i / (Rate / 50);
            values[i] *= gain; values[values.Length - 1 - i] *= gain;
        }
    }
    static void ReadWave(string path, out float[] data, out int rate)
    {
        using (var reader = new BinaryReader(File.OpenRead(path)))
        {
            reader.ReadBytes(12); rate = 0; data = null;
            while (reader.BaseStream.Position < reader.BaseStream.Length)
            {
                string id = new string(reader.ReadChars(4)); int size = reader.ReadInt32();
                long end = reader.BaseStream.Position + size + (size & 1);
                if (id == "fmt ")
                {
                    if (reader.ReadInt16() != 1 || reader.ReadInt16() != 1) throw new Exception("Expected mono PCM.");
                    rate = reader.ReadInt32(); reader.ReadInt32(); reader.ReadInt16();
                    if (reader.ReadInt16() != 16) throw new Exception("Expected 16-bit WAV.");
                }
                if (id == "data")
                {
                    data = new float[size / 2];
                    for (int i = 0; i < data.Length; i++) data[i] = reader.ReadInt16() / 32768f;
                }
                reader.BaseStream.Position = end;
            }
            if (data == null || rate == 0) throw new Exception("Invalid WAV.");
        }
    }
    static void WriteWave(string path, float[] data)
    {
        using (var writer = new BinaryWriter(File.Create(path)))
        {
            writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF")); writer.Write(36 + data.Length * 2);
            writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt ")); writer.Write(16);
            writer.Write((short)1); writer.Write((short)1); writer.Write(Rate); writer.Write(Rate * 2);
            writer.Write((short)2); writer.Write((short)16); writer.Write(System.Text.Encoding.ASCII.GetBytes("data"));
            writer.Write(data.Length * 2);
            foreach (float value in data) writer.Write((short)Math.Round(Math.Max(-1, Math.Min(1, value)) * 32767));
        }
    }
}
