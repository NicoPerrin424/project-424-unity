using System;
using System.IO;
using NUnit.Framework;
using Perrinn424.TelemetryLapSystem;
using UnityEngine;

namespace Perrinn.Drive424.EditorTools
{
    public sealed class Drive424CompetitionTests
    {
        [TestCase("nordschleife")]
        [TestCase("silverstone")]
        [TestCase("le-mans")]
        [TestCase("spa-francorchamps")]
        public void OfficialCircuitExportIsDeterministicAndSessionRoundTrips(string track)
        {
            string previousTrack = Environment.GetEnvironmentVariable("DRIVE424_TRACK");
            string previousSettings = Environment.GetEnvironmentVariable("DRIVE424_SETTINGS_OUTPUT");
            string proof = Environment.GetEnvironmentVariable("DRIVE424_COMPETITION_PROOF_ROOT");
            string directory = Path.Combine(proof ?? Path.GetTempPath(), "drive424-competition-" + track);
            Directory.CreateDirectory(directory);
            try
            {
                Environment.SetEnvironmentVariable("DRIVE424_TRACK", track);
                Environment.SetEnvironmentVariable("DRIVE424_SETTINGS_OUTPUT", Path.Combine(directory, "car-settings.json"));
                Drive424CompetitionExporter.Export();
                string output = Path.Combine(directory, "competition.json");
                string first = File.ReadAllText(output);
                Drive424CompetitionExporter.Export();
                Assert.That(File.ReadAllText(output), Is.EqualTo(first));
                var definition = JsonUtility.FromJson<Drive424Competition>(first);
                definition.Validate();
                Assert.That(definition.trackId, Is.EqualTo(track));
                var session = new Drive424LapSession { schemaVersion = 1, sessionId = new string('a', 32), accountUid = "driver",
                    trackId = track, releaseId = new string('b', 20), competition = definition };
                Assert.That(session.HasContentVersions, Is.False);
                session.contentVersions = new Drive424ContentIdentity {
                    circuit = new Drive424ContentVersion { id = new string('c', 64) },
                    carModel = new Drive424ContentVersion { id = new string('d', 64) },
                    carSettings = new Drive424ContentVersion { id = new string('e', 64) }
                };
                string json = JsonUtility.ToJson(session);
                string path = Path.Combine(directory, "session.json");
                File.WriteAllText(path, json);
                Drive424LapSession.Load(path, Drive424Competition.Hash(json));
                Assert.That(Drive424LapSession.Current.accountUid, Is.EqualTo("driver"));
                Assert.That(Drive424LapSession.Current.HasContentVersions, Is.True);
                Assert.Throws<InvalidDataException>(() => Drive424LapSession.Load(path, new string('f', 64)));
                Assert.That(Drive424LapSession.Current, Is.Null);
                session.accountUid = "perrinn-key-v1-" + new string('a', 64);
                json = JsonUtility.ToJson(session);File.WriteAllText(path, json);
                Assert.Throws<InvalidDataException>(() => Drive424LapSession.Load(path, Drive424Competition.Hash(json)));
            }
            finally
            {
                Drive424LapSession.Clear();
                Environment.SetEnvironmentVariable("DRIVE424_TRACK", previousTrack);
                Environment.SetEnvironmentVariable("DRIVE424_SETTINGS_OUTPUT", previousSettings);
                if (proof == null) Directory.Delete(directory, true);
            }
        }
    }
}
