using System;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;

namespace Perrinn.Drive424
{
    [Serializable]
    public sealed class Drive424PairAdmission
    {
        public int version, port, slot;
        public Drive424TrafficDriver remoteDriver;
        public string protocol, accountUid, sessionId, trackId, host, ticket, key, leaseId;
        public const long Lifetime = 28800000, OneHourLifetime = 3600000, LegacyLifetime = 600000;
        public long expiresAt, issuedAt;
        public long SequenceOrigin => issuedAt == 0 ? expiresAt - LegacyLifetime : issuedAt;
        public long PacketBudget => (expiresAt - SequenceOrigin) / 50;
        public bool LiveSession => protocol == "D4S1";
        public bool Valid => version == 1 && (LiveSession
                ? slot >= 0 && slot < 5 && leaseId != null && System.Text.RegularExpressions.Regex.IsMatch(leaseId, "^[a-f0-9]{32}$")
                : protocol == "D4P1" && (slot == 0 || slot == 1))
            && host == "34.153.161.55" && port == 42486 && !string.IsNullOrEmpty(accountUid)
            && sessionId != null && System.Text.RegularExpressions.Regex.IsMatch(sessionId, "^[a-f0-9]{32}$")
            && (trackId == "nordschleife" || trackId == "silverstone" || trackId == "le-mans")
            && expiresAt > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            && expiresAt <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + Lifetime
            && (LiveSession ? issuedAt > 0 && issuedAt < expiresAt && issuedAt <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 5000
                && expiresAt - issuedAt <= Lifetime : issuedAt == 0 ? expiresAt <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + LegacyLifetime
                : issuedAt <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 5000 && (expiresAt - issuedAt == Lifetime || expiresAt - issuedAt == OneHourLifetime));
    }
    public static class Drive424PairProtocol
    {
        public const int Header = 96, TimedHeader = 120, VisualHeader = 128, Mac = 32;
        public enum RearLightMode : byte { Unknown, Off, Steady, Flashing }
        public static int LiveHeader(byte[] packet) => packet[45] == 2 ? VisualHeader : TimedHeader;
        public struct State
        {
            public uint sequence, ackSequence;
            public bool timed;
            public double ackReceivedAt, poseAge;
            public float simulationRate;
            public double sentAt, sourceTime;
            public short steer, gear;
            public ushort throttle, brake;
            public bool lift;
            public RearLightMode rearLightMode;
            public float rearLightPhase, drsAngle;
            public bool hasDrsAngle;
            public int slot;
            public Vector3 position, velocity, angularVelocity;
            public Quaternion rotation;
        }
        public static byte[] Encode(State state, byte[] ticket, byte[] key, byte direction = 0, bool visual = false)
        {
            if (visual && !state.timed) throw new ArgumentException("Visual snapshots require timing.");
            int header = visual ? VisualHeader : state.timed ? TimedHeader : Header;
            var bytes = new byte[header + ticket.Length + Mac];
            using (var writer = new BinaryWriter(new MemoryStream(bytes))) {
                writer.Write(new byte[] { 68, 52, 80, 49 }); writer.Write(direction); writer.Write((ushort)ticket.Length);
                writer.Write(state.sequence); writer.Write(state.sentAt); writer.Write(state.steer);
                writer.Write(state.throttle); writer.Write(state.brake); writer.Write(state.gear); writer.Write(state.lift);
                Write(writer, state.position); writer.Write(Mathf.DeltaAngle(0, state.rotation.eulerAngles.y));
                writer.Write((byte)state.slot); writer.Write((byte)(visual ? 2 : state.timed ? 1 : 0)); writer.Write(new byte[2]); writer.Write(state.sourceTime);
                writer.Write(state.rotation.x); writer.Write(state.rotation.y); writer.Write(state.rotation.z); writer.Write(state.rotation.w);
                Write(writer, state.velocity); Write(writer, state.angularVelocity);
                if (state.timed) { writer.Write(state.ackSequence); writer.Write(state.ackReceivedAt); writer.Write(state.poseAge); writer.Write(state.simulationRate); }
                if (visual) {
                    writer.Write((byte)state.rearLightMode); writer.Write((byte)(state.hasDrsAngle ? 1 : 0));
                    writer.Write((ushort)Mathf.RoundToInt((state.rearLightMode == RearLightMode.Flashing ? Mathf.Repeat(state.rearLightPhase, .25f) / .25f : 0) * 65535));
                    writer.Write(state.hasDrsAngle ? state.drsAngle : 0);
                }
                writer.Write(ticket);
            }
            Sign(bytes, key); return bytes;
        }
        static void Write(BinaryWriter writer, Vector3 value) { writer.Write(value.x); writer.Write(value.y); writer.Write(value.z); }
        static Vector3 Read(BinaryReader reader) => new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
        public static void Sign(byte[] bytes, byte[] key)
        {
            using (var hmac = new HMACSHA256(key)) hmac.ComputeHash(bytes, 0, bytes.Length - Mac).CopyTo(bytes, bytes.Length - Mac);
        }
        public static bool Decode(byte[] bytes, byte[] key, int ownSlot, out State state, bool live = false)
        {
            state = default;
            if (bytes == null || bytes.Length < Header + Mac || bytes[0] != 68 || bytes[1] != 52
                || bytes[2] != (live ? 83 : 80) || bytes[3] != 49 || bytes[4] != 1
                || bytes[5] != 0 || bytes[6] != 0 || bytes[45] > (live ? 2 : 1) || bytes[46] != 0 || bytes[47] != 0) return false;
            if (live ? bytes[44] >= 5 || bytes[44] == ownSlot || bytes[45] < 1
                || bytes.Length < LiveHeader(bytes) + 24 + Mac || bytes.Length > LiveHeader(bytes) + 24 + 144 + Mac
                : bytes[44] != 1 - ownSlot || bytes.Length != (bytes[45] == 1 ? TimedHeader : Header) + Mac) return false;
            if (!Verify(bytes, key)) return false;
            using (var reader = new BinaryReader(new MemoryStream(bytes))) {
                reader.BaseStream.Position = 7; state.sequence = reader.ReadUInt32(); state.sentAt = reader.ReadDouble();
                state.steer = reader.ReadInt16(); state.throttle = reader.ReadUInt16(); state.brake = reader.ReadUInt16();
                state.gear = reader.ReadInt16(); state.lift = reader.ReadBoolean(); state.position = Read(reader);
                reader.ReadSingle(); state.slot = reader.ReadByte(); reader.ReadBytes(3); state.sourceTime = reader.ReadDouble();
                state.rotation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                state.velocity = Read(reader); state.angularVelocity = Read(reader);
                state.timed = bytes[45] >= 1;
                if (state.timed) { state.ackSequence = reader.ReadUInt32(); state.ackReceivedAt = reader.ReadDouble(); state.poseAge = reader.ReadDouble(); state.simulationRate = reader.ReadSingle(); }
            }
            if (live && bytes[45] == 2) {
                state.rearLightMode = (RearLightMode)bytes[120]; state.hasDrsAngle = bytes[121] == 1;
                state.rearLightPhase = BitConverter.ToUInt16(bytes, 122) / 65535f * .25f;
                state.drsAngle = BitConverter.ToSingle(bytes, 124);
                if (bytes[120] > 3 || bytes[121] > 1
                    || (state.rearLightMode != RearLightMode.Flashing && state.rearLightPhase != 0)
                    || !Finite(state.drsAngle) || Math.Abs(state.drsAngle) > 180
                    || (!state.hasDrsAngle && state.drsAngle != 0)) return false;
            }
            if (state.timed && (!Finite(state.ackReceivedAt) || state.ackReceivedAt < 0
                || (state.ackSequence == 0) != (state.ackReceivedAt == 0)
                || !Finite(state.poseAge) || state.poseAge < 0 || state.poseAge > .25
                || !Finite(state.simulationRate) || state.simulationRate <= 0 || state.simulationRate > 2)) return false;
            if (!Finite(state.sentAt) || !Finite(state.sourceTime) || state.sentAt < 0 || state.sourceTime < 0 || state.sequence == 0
                || Math.Abs((int)state.steer) > 10000 || state.throttle > 10000 || state.brake > 10000 || state.gear < 0 || state.gear > 2
                || !Finite(state.position) || !Finite(state.velocity) || !Finite(state.angularVelocity)
                || state.position.sqrMagnitude > 1e12f || state.velocity.sqrMagnitude > 22500 || state.angularVelocity.sqrMagnitude > 900) return false;
            float norm = Quaternion.Dot(state.rotation, state.rotation);
            return !float.IsNaN(norm) && !float.IsInfinity(norm) && Mathf.Abs(norm - 1) <= .01f;
        }
        public static bool Verify(byte[] bytes, byte[] key)
        {
            if (bytes.Length < Mac) return false;
            byte[] expected;
            using (var hmac = new HMACSHA256(key)) expected = hmac.ComputeHash(bytes, 0, bytes.Length - Mac);
            int difference = 0;
            for (int i = 0; i < Mac; i++) difference |= expected[i] ^ bytes[bytes.Length - Mac + i];
            return difference == 0;
        }
        static bool Finite(double number) => !double.IsNaN(number) && !double.IsInfinity(number);
        static bool Finite(Vector3 value) => Finite(value.x) && Finite(value.y) && Finite(value.z);
    }
}
