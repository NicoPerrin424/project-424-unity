#if UNITY_EDITOR
using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace Perrinn.Drive424.Editor
{
    sealed class Drive424LiveTimingRecorder
    {
        public const int MaximumSeconds = 300;
        public const int MaximumSnapshots = MaximumSeconds * 20 * (Drive424LiveConnection.Capacity - 1);
        const int CoverageSamplesPerSecond = 4;
        const int MaximumCoverageRows = (MaximumSeconds * CoverageSamplesPerSecond + 2) * (Drive424LiveConnection.Capacity - 1);

        [Serializable] struct Metadata
        {
            public string kind, protocol;
            public int schemaVersion, controlHz;
        }
        [Serializable] struct Snapshot
        {
            public string kind;
            public int slot;
            public uint sequence, epoch;
            public double peerSentAt, processedAtMs, pollGapMs, poseAgeMs;
        }
        [Serializable] struct Coverage
        {
            public string kind;
            public int slot;
            public double processedAtMs, physicsSeconds, cloneSeconds, collisionEnabledSeconds;
        }
        [Serializable] struct Footer
        {
            public string kind, reason;
            public int snapshots, coverageRows;
        }

        readonly Drive424LiveRuntime session;
        readonly Drive424LiveConnection connection;
        readonly Drive424LiveCollisionProbe probe;
        readonly double[] cloneSeconds = new double[Drive424LiveConnection.Capacity];
        readonly double[] enabledSeconds = new double[Drive424LiveConnection.Capacity];
        readonly Coverage[] coverage = new Coverage[MaximumCoverageRows];
        double physicsSeconds, nextCoverage;
        int coverageCount;
        readonly string directory;
        readonly double start;
        Snapshot[] pending = new Snapshot[MaximumSnapshots];
        Task<string> saving;
        int count;
        public bool Recording => pending != null;
        public bool Finished => saving?.IsCompleted == true;
        public string SavedPath => Finished ? saving.GetAwaiter().GetResult() : null;
        public int Count => count;

        public Drive424LiveTimingRecorder(Drive424LiveRuntime session, string directory, double start)
        {
            this.session = session;
            connection = session.Connection;
            probe = session.gameObject.AddComponent<Drive424LiveCollisionProbe>();
            probe.Sample = ObserveCoverage;
            this.directory = directory;
            this.start = start;
            for (int slot = 0; slot < Drive424LiveConnection.Capacity; slot++)
                if (connection.Peer(slot) is Drive424PairClient peer) peer.SnapshotProcessed += Observe;
        }

        void Observe(Drive424PairProtocol.State state, double processed, double pollGap, uint epoch)
        {
            if (!Recording) return;
            if (processed - start >= MaximumSeconds) { Stop("time-limit"); return; }
            pending[count++] = new Snapshot {
                kind = "receive", slot = state.slot, sequence = state.sequence, epoch = epoch,
                peerSentAt = state.sentAt, processedAtMs = Milliseconds(processed - start),
                pollGapMs = Milliseconds(pollGap), poseAgeMs = Milliseconds(state.poseAge)
            };
            if (count == MaximumSnapshots) Stop("snapshot-limit");
        }

        void ObserveCoverage(double now, float stepSeconds)
        {
            if (!Recording || session == null || !session.Running) return;
            if (now - start >= MaximumSeconds) { Stop("time-limit"); return; }
            physicsSeconds += stepSeconds;
            for (int slot = 0; slot < Drive424LiveConnection.Capacity; slot++) {
                if (!session.TryGetLocalCollisionAvailability(slot, out bool enabled)) continue;
                cloneSeconds[slot] += stepSeconds;
                if (enabled) enabledSeconds[slot] += stepSeconds;
            }
            if (now >= nextCoverage) {
                AddCoverage(now);
                nextCoverage = now + 1.0 / CoverageSamplesPerSecond;
            }
        }

        void AddCoverage(double now)
        {
            for (int slot = 0; slot < Drive424LiveConnection.Capacity; slot++) {
                if (connection.Peer(slot) == null) continue;
                coverage[coverageCount++] = new Coverage {
                    kind = "collisionCoverage", slot = slot, processedAtMs = Milliseconds(now - start),
                    physicsSeconds = Math.Round(physicsSeconds, 6), cloneSeconds = Math.Round(cloneSeconds[slot], 6),
                    collisionEnabledSeconds = Math.Round(enabledSeconds[slot], 6)
                };
            }
        }

        public void CheckTime(double now)
        {
            if (Recording && now - start >= MaximumSeconds) Stop("time-limit");
        }

        public void Stop(string reason)
        {
            if (!Recording) return;
            for (int slot = 0; slot < Drive424LiveConnection.Capacity; slot++)
                if (connection.Peer(slot) is Drive424PairClient peer) peer.SnapshotProcessed -= Observe;

            if (probe != null) {
                probe.Sample = null;
                UnityEngine.Object.Destroy(probe);
            }
            AddCoverage(Drive424PairClient.Now);
            var snapshots = pending;
            pending = null;
            int length = count, rows = coverageCount;
            saving = Task.Run(() => WriteCapture(directory, snapshots, length, coverage, rows, reason));
        }

        public void WaitForSave() => saving?.Wait(2000);

        static double Milliseconds(double seconds) => Math.Round(seconds * 1000, 3);

        static string WriteCapture(string directory, Snapshot[] snapshots, int length, Coverage[] coverage, int rows, string reason)
        {
            string temporary = null;
            try {
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, "live-receiver-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)
                    + "-" + Guid.NewGuid().ToString("N") + ".jsonl");
                temporary = path + ".tmp";
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false))) {
                    writer.WriteLine(JsonUtility.ToJson(new Metadata { kind = "metadata", schemaVersion = 2, protocol = "D4S1", controlHz = 50 }));
                    for (int i = 0; i < length; i++) writer.WriteLine(JsonUtility.ToJson(snapshots[i]));
                    for (int i = 0; i < rows; i++) writer.WriteLine(JsonUtility.ToJson(coverage[i]));
                    writer.WriteLine(JsonUtility.ToJson(new Footer { kind = "end", snapshots = length, coverageRows = rows, reason = reason }));
                }
                File.Move(temporary, path);
                return path;
            } catch (IOException) { return null; }
              catch (UnauthorizedAccessException) { return null; }
            finally {
                if (temporary != null) {
                    try { File.Delete(temporary); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }
    }
}
#endif
