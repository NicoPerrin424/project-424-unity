using System;
using System.IO;
using System.Security.Cryptography;
using NUnit.Framework;
using Perrinn.Drive424;

namespace Perrinn424.TelemetryLapSystem.Editor.Tests
{
    public class Drive424LapEligibilityTests
    {
        [Test]
        public void PermittedCustomSetupCompetesButMidLapChangesStayLatched()
        {
            var lap = new Drive424LapEligibility();
            lap.Begin(false, false, true, true);
            Assert.That(lap.OfficialSetupOnly, Is.False);
            Assert.That(lap.Qualifies(true,true,false,true,1000,100), Is.True);
            lap.Observe(false,false,false);lap.Observe(false,false,true);
            Assert.That(lap.PermittedSetupOnly, Is.False);
            Assert.That(lap.Qualifies(true,true,false,true,1000,100), Is.False);
            lap.Begin(false,false,true,true);
            Assert.That(lap.Qualifies(true,true,false,true,1000,100), Is.True);
            lap.Observe(true,false,true);lap.Observe(false,false,true);
            Assert.That(lap.Qualifies(true,true,false,true,1000,100), Is.False);
        }

        [Test]
        public void AssistanceAndSetupChangesStayLatchedUntilTheNextLap()
        {
            var lap = new Drive424LapEligibility();
            Assert.That(lap.Qualifies(true, true, false, true, 1000, 100), Is.False);
            lap.Begin(false, true, true);
            Assert.That(lap.Qualifies(true, true, false, true, 1000, 100), Is.True);
            lap.Observe(true, true);lap.Observe(false, true);
            Assert.That(lap.AutopilotUsed, Is.True);
            Assert.That(lap.Qualifies(true, true, false, true, 1000, 100), Is.False);
            lap.Begin(false, true, true);lap.Observe(false, false);lap.Observe(false, true);
            Assert.That(lap.OfficialSetupOnly, Is.False);
            lap.Begin(false, true, true);
            Assert.That(lap.Qualifies(true, true, false, true, 1000, 100), Is.True);
            Assert.That(lap.Qualifies(true, false, false, true, 1000, 100), Is.False);
            Assert.That(lap.Qualifies(true, true, true, true, 1000, 100), Is.False);
            Assert.That(lap.Qualifies(true, true, false, false, 1000, 100), Is.False);
            Assert.That(lap.Qualifies(true, true, false, true, 180001, 100), Is.False);
            Assert.That(lap.Qualifies(true, true, false, true, 1000, 1801), Is.False);
        }

        [Test]
        public void ContactAndCoverageLossDisqualifyOnlyTheAffectedLap()
        {
            var lap = new Drive424LapEligibility();
            lap.ObserveCollision();
            lap.Begin(false, true, true);
            Assert.That(lap.CollisionObserved, Is.False);
            lap.ObserveCollision();
            Assert.That(lap.CollisionObserved, Is.True);
            Assert.That(lap.Qualifies(true, true, false, true, 1000, 100), Is.False);
            lap.Begin(false, true, true);
            Assert.That(lap.Qualifies(true, true, false, true, 1000, 100), Is.True);
            lap.ObserveCollisionCoverage(false);
            lap.ObserveCollisionCoverage(true);
            Assert.That(lap.Qualifies(true, true, false, true, 1000, 100), Is.False);
        }

        [Test]
        public void CompletedRecordingHasItsOwnIdHashAndAtomicallyPublishedMetadata()
        {
            string directory = Path.Combine(Path.GetTempPath(), "drive424-lap-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                var writer = new TelemetryLapFileWriter(new[] { "Speed" }, new[] { "km/h" }, _ => directory);
                writer.StartRecording();writer.WriteRow(new[] { 100f });writer.WriteRow(new[] { 101f });
                writer.StopRecordingAndSaveFile(true, false, 100);
                writer.WriteMetadata(new TelemetryLapMetadata { lapId = writer.LapId, csvSha256 = writer.CsvSha256 });
                Assert.That(writer.LapId.Length, Is.EqualTo(32));
                Assert.That(writer.CompletedAt, Is.Not.EqualTo(default(DateTimeOffset)));
                var beforeMidnight = new DateTimeOffset(2026, 11, 7, 23, 59, 59, TimeSpan.FromHours(1));
                Assert.That(Drive424LapSession.DirectoryForDay(beforeMidnight), Does.EndWith("2026-11-07"));
                Assert.That(Drive424LapSession.DirectoryForDay(beforeMidnight.AddSeconds(2)), Does.EndWith("2026-11-08"));
                Assert.That(writer.CsvBytes, Is.EqualTo(new FileInfo(writer.FullPath).Length));
                using (var sha = SHA256.Create())
                    Assert.That(writer.CsvSha256, Is.EqualTo(BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(writer.FullPath))).Replace("-", "").ToLowerInvariant()));
                Assert.That(File.Exists(writer.MetadataFullPath), Is.True);
                Assert.That(File.Exists(writer.MetadataFullPath + ".tmp"), Is.False);
            }
            finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
        }

        [TestCase("nordschleife")]
        [TestCase("silverstone")]
        [TestCase("le-mans")]
        [TestCase("goodwood")]
        [TestCase("spa-francorchamps")]
        public void LocalRecordingSessionDoesNotRequireACompetition(string track)
        {
            string path = Path.Combine(Path.GetTempPath(), "drive424-session-" + Guid.NewGuid().ToString("N"));
            try
            {
                var session = new Drive424LapSession { schemaVersion = 2, sessionId = new string('a', 32),
                    accountUid = "driver", trackId = track, releaseId = new string('b', 20) };
                string json = UnityEngine.JsonUtility.ToJson(session);
                File.WriteAllText(path, json);
                Drive424LapSession.Load(path, Drive424Competition.Hash(json));
                Assert.That(Drive424LapSession.Current.trackId, Is.EqualTo(track));
                Assert.That(Drive424LapSession.Current.competition, Is.Null);
                session.schemaVersion = 1;
                json = UnityEngine.JsonUtility.ToJson(session);File.WriteAllText(path, json);
                Assert.Throws<InvalidDataException>(() => Drive424LapSession.Load(path, Drive424Competition.Hash(json)));
                Assert.That(Drive424LapSession.Current, Is.Null);
            }
            finally { Drive424LapSession.Clear();File.Delete(path); }
        }

        [Test]
        public void CompatibilityIdentityChangesOnlyWithCompetitionInputs()
        {
            var value = new Drive424Competition { trackId = "nordschleife", physicsRevision = "1", setupRevision = "1",
                geometryRevision = "1", timingRevision = "1", setupFingerprint = new string('a', 64) };
            string before = value.Identity();
            value.timingRevision = "2";
            Assert.That(value.Identity(), Is.Not.EqualTo(before));
            var setup = new Perrinn424RuntimeSetup.Setup();
            var altered = new Perrinn424RuntimeSetup.Setup { hydraulicBrakeBalance = 0.4f };
            Assert.That(setup.Matches(altered), Is.False);
        }
    }
}
