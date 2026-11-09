using System;
using System.Security.Cryptography;
using UnityEngine;

namespace Perrinn.Drive424
{
    // Little-endian v1 datagram. The ticket is encrypted by the issuer; movement is
    // authenticated, transient, and contains no profile name or Firebase credential.
    public static class Drive424EchoProtocol
    {
        public const int Header = 71, Mac = 32;
        public struct Snapshot
        {
            public uint sequence;
            public double sentAt;
            public Vector3 position, velocity, angularVelocity;
            public Quaternion rotation;
        }
        public static byte[] Encode(Snapshot state, byte[] ticket, byte[] key, byte direction = 0)
        {
            if (!BitConverter.IsLittleEndian || ticket.Length > 768 || key.Length != 32) throw new ArgumentException("Invalid echo session.");
            var packet = new byte[Header + ticket.Length + Mac];
            packet[0] = 68; packet[1] = 52; packet[2] = 69; packet[3] = 49; packet[4] = direction;
            Put(packet, 5, BitConverter.GetBytes((ushort)ticket.Length)); Put(packet, 7, BitConverter.GetBytes(state.sequence));
            Put(packet, 11, BitConverter.GetBytes(state.sentAt));
            Vector(packet, 19, state.position);
            Put(packet, 31, BitConverter.GetBytes(state.rotation.x)); Put(packet, 35, BitConverter.GetBytes(state.rotation.y));
            Put(packet, 39, BitConverter.GetBytes(state.rotation.z)); Put(packet, 43, BitConverter.GetBytes(state.rotation.w));
            Vector(packet, 47, state.velocity); Vector(packet, 59, state.angularVelocity);
            Buffer.BlockCopy(ticket, 0, packet, Header, ticket.Length);
            using (var mac = new HMACSHA256(key)) Put(packet, packet.Length - Mac, mac.ComputeHash(packet, 0, packet.Length - Mac));
            return packet;
        }
        public static bool Decode(byte[] packet, byte[] ticket, byte[] key, out Snapshot state)
        {
            state = default;
            if (packet == null || packet.Length != Header + ticket.Length + Mac || packet.Length > 1024
                || packet[0] != 68 || packet[1] != 52 || packet[2] != 69 || packet[3] != 49 || packet[4] != 1
                || BitConverter.ToUInt16(packet, 5) != ticket.Length) return false;
            int difference = 0;
            for (int i = 0; i < ticket.Length; i++) difference |= packet[Header + i] ^ ticket[i];
            using (var mac = new HMACSHA256(key)) {
                var expected = mac.ComputeHash(packet, 0, packet.Length - Mac);
                for (int i = 0; i < Mac; i++) difference |= expected[i] ^ packet[packet.Length - Mac + i];
            }
            if (difference != 0) return false;
            state.sequence = BitConverter.ToUInt32(packet, 7); state.sentAt = BitConverter.ToDouble(packet, 11);
            state.position = Vector(packet, 19); state.rotation = new Quaternion(BitConverter.ToSingle(packet, 31), BitConverter.ToSingle(packet, 35), BitConverter.ToSingle(packet, 39), BitConverter.ToSingle(packet, 43));
            state.velocity = Vector(packet, 47); state.angularVelocity = Vector(packet, 59);
            if (double.IsNaN(state.sentAt) || double.IsInfinity(state.sentAt) || state.sentAt < 0) return false;
            for (int offset = 19; offset < Header; offset += 4) {
                float value = BitConverter.ToSingle(packet, offset);
                if (float.IsNaN(value) || float.IsInfinity(value)) return false;
            }
            float norm = Quaternion.Dot(state.rotation, state.rotation);
            return state.sequence > 0 && norm > .9f && norm < 1.1f;
        }
        public static void Predict(Snapshot state, float age, out Vector3 position, out Quaternion rotation)
        {
            age = Mathf.Clamp(age, 0, .1f); // Prediction never grows without a bound.
            position = state.position + state.velocity * age;
            float speed = state.angularVelocity.magnitude;
            rotation = speed < .00001f ? state.rotation : Quaternion.AngleAxis(speed * age * Mathf.Rad2Deg, state.angularVelocity / speed) * state.rotation;
        }
        static void Put(byte[] target, int offset, byte[] value) { Buffer.BlockCopy(value, 0, target, offset, value.Length); }
        static void Vector(byte[] target, int offset, Vector3 value) { Put(target, offset, BitConverter.GetBytes(value.x)); Put(target, offset + 4, BitConverter.GetBytes(value.y)); Put(target, offset + 8, BitConverter.GetBytes(value.z)); }
        static Vector3 Vector(byte[] source, int offset) { return new Vector3(BitConverter.ToSingle(source, offset), BitConverter.ToSingle(source, offset + 4), BitConverter.ToSingle(source, offset + 8)); }
    }
}
