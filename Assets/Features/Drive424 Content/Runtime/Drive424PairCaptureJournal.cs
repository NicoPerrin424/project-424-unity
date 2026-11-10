using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
namespace Perrinn.Drive424
{
    // One bounded worker/256 value records, <=32 MiB, <=10 minutes, no retry or Unity objects.
    public sealed class Drive424PairCaptureJournal : IDisposable
    {
        public const int QueueCapacity = 256;
        struct Record { public bool sample; public Drive424PairCapture.Sample value; public string name; public double t; }
        [Serializable] struct Event { public string kind, name; public double t; }
        [Serializable] struct End { public string kind, reason; public int samples, events; public bool complete; }
        readonly BlockingCollection<Record> queue = new BlockingCollection<Record>(QueueCapacity);
        readonly double start;
        volatile string error, reason;
        int finished, expectedSamples, expectedEvents;
        public string Path { get; }
        public string Error => error;
        public Task Completion { get; }
        public Drive424PairCaptureJournal(string path, Drive424PairCapture.Metadata metadata, double now)
        {
            Path = path; start = now;
            Completion = Task.Run(() => Write(metadata));
        }
        public bool Add(Drive424PairCapture.Sample value, double now)
        {
            value.kind = "sample"; value.t = now - start;
            return Enqueue(new Record { sample = true, value = value });
        }
        public bool Mark(string name, double now) => Enqueue(new Record { name = name, t = now - start });
        bool Enqueue(Record record)
        {
            if (error != null || Volatile.Read(ref finished) != 0) return false;
            try { if (queue.TryAdd(record)) return true; }
            catch (InvalidOperationException) { return false; }
            error = "capture-queue-limit"; Finish("capture-queue-limit", 0, 0); return false;
        }
        public void Finish(string stopReason, int samples, int events)
        {
            if (Interlocked.CompareExchange(ref finished, 1, 0) != 0) return;
            reason = stopReason; expectedSamples = samples; expectedEvents = events; queue.CompleteAdding();
        }
        void Write(Drive424PairCapture.Metadata metadata)
        {
            try {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path));
                using (var stream = new FileStream(Path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false))) {
                    long bytes = 0; int samples = 0, events = 0; bool truncated = false;
                    Action<string> line = value => { bytes += Encoding.UTF8.GetByteCount(value) + 1; writer.Write(value); writer.Write('\n'); };
                    line(JsonUtility.ToJson(metadata)); writer.Flush();
                    double nextFlush = Drive424PairClient.Now + 1;
                    while (!queue.IsCompleted) {
                        double now = Drive424PairClient.Now;
                        if (now - start >= Drive424PairCapture.MaximumSeconds + 5) {
                            error = "capture-time-limit"; truncated = true; break;
                        }
                        if (queue.TryTake(out var record, 250)) {
                            string json = record.sample ? JsonUtility.ToJson(record.value)
                                : JsonUtility.ToJson(new Event { kind = "event", name = record.name, t = record.t });
                            if (bytes + Encoding.UTF8.GetByteCount(json) + 1024 > Drive424PairCapture.MaximumBytes) {
                                error = "capture-byte-limit"; truncated = true; break;
                            }
                            line(json); if (record.sample) samples++; else events++;
                        }
                        if (now >= nextFlush) { writer.Flush(); nextFlush = now + 1; }
                    }
                    line(JsonUtility.ToJson(new End { kind = "end", reason = reason ?? error ?? "journal-ended",
                        samples = samples, events = events, complete = !truncated && error == null && Volatile.Read(ref finished) != 0
                            && samples == expectedSamples && events == expectedEvents }));
                    writer.Flush();
                }
            } catch (Exception) { error = "capture-write-failed"; }
        }
        public void Dispose() { if (Completion.IsCompleted) queue.Dispose(); }
    }
}
