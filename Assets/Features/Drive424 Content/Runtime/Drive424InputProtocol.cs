#if UNITY_EDITOR
using System;
using System.Security.Cryptography;
using UnityEngine;

namespace Perrinn.Drive424.Editor
{
    // D4I2 preserves pose-only compatibility; D4I3 adds world X/Z velocity only.
    public static class Drive424InputProtocol
    {
        public const int Header = 44, VelocityHeader = 52, Mac = 32;
        public enum Gear : short { Reverse = 0, Neutral = 1, Drive = 2 }
        public struct State
        {
            public uint sequence;
            public double sentAt;
            public short steer;
            public Gear gear;
            public ushort throttle, brake;
            public bool lift;
            public Vector3 position;
            public float heading;
            public bool hasHorizontalVelocity;
            public Vector2 horizontalVelocity;
        }
        public static byte[] Encode(State state, byte[] ticket, byte[] key, byte direction = 0)
        {
            if (!BitConverter.IsLittleEndian || ticket.Length < 40 || ticket.Length > 768 || key.Length != 32
                || !Valid(state) || direction > 2) throw new ArgumentException("Invalid input packet.");
            int header = state.hasHorizontalVelocity ? VelocityHeader : Header;
            var packet = new byte[header + ticket.Length + Mac];
            packet[0] = 68; packet[1] = 52; packet[2] = 73; packet[3] = state.hasHorizontalVelocity ? (byte)51 : (byte)50; packet[4] = direction;
            Put(packet, 5, BitConverter.GetBytes((ushort)ticket.Length)); Put(packet, 7, BitConverter.GetBytes(state.sequence));
            Put(packet, 11, BitConverter.GetBytes(state.sentAt)); Put(packet, 19, BitConverter.GetBytes(state.steer));
            Put(packet, 21, BitConverter.GetBytes(state.throttle)); Put(packet, 23, BitConverter.GetBytes(state.brake));
            Put(packet, 25, BitConverter.GetBytes((short)state.gear)); packet[27] = state.lift ? (byte)1 : (byte)0;
            Put(packet, 28, BitConverter.GetBytes(state.position.x)); Put(packet, 32, BitConverter.GetBytes(state.position.y));
            Put(packet, 36, BitConverter.GetBytes(state.position.z)); Put(packet, 40, BitConverter.GetBytes(state.heading));
            if (state.hasHorizontalVelocity) {
                Put(packet, 44, BitConverter.GetBytes(state.horizontalVelocity.x));
                Put(packet, 48, BitConverter.GetBytes(state.horizontalVelocity.y));
            }
            Buffer.BlockCopy(ticket, 0, packet, header, ticket.Length);
            using (var mac = new HMACSHA256(key)) Put(packet, packet.Length - Mac, mac.ComputeHash(packet, 0, packet.Length - Mac));
            return packet;
        }
        public static bool Decode(byte[] packet, byte[] ticket, byte[] key, out State state)
        {
            state = default;
            if (packet == null || packet.Length < Header + Mac || key.Length != 32) return false;
            bool hasVelocity = packet[3] == 51;
            int header = hasVelocity ? VelocityHeader : Header;
            if (packet.Length != header + ticket.Length + Mac || packet.Length > 1024
                || packet[0] != 68 || packet[1] != 52 || packet[2] != 73 || (packet[3] != 50 && packet[3] != 51) || packet[4] != 1
                || BitConverter.ToUInt16(packet, 5) != ticket.Length || packet[27] > 1) return false;
            int difference = 0;
            for (int i = 0; i < ticket.Length; i++) difference |= packet[header + i] ^ ticket[i];
            using (var mac = new HMACSHA256(key)) {
                var expected = mac.ComputeHash(packet, 0, packet.Length - Mac);
                for (int i = 0; i < Mac; i++) difference |= expected[i] ^ packet[packet.Length - Mac + i];
            }
            if (difference != 0) return false;
            state = new State { sequence = BitConverter.ToUInt32(packet, 7), sentAt = BitConverter.ToDouble(packet, 11),
                steer = BitConverter.ToInt16(packet, 19), throttle = BitConverter.ToUInt16(packet, 21),
                brake = BitConverter.ToUInt16(packet, 23), gear = (Gear)BitConverter.ToInt16(packet, 25), lift = packet[27] == 1,
                position = new Vector3(BitConverter.ToSingle(packet, 28), BitConverter.ToSingle(packet, 32), BitConverter.ToSingle(packet, 36)),
                heading = BitConverter.ToSingle(packet, 40), hasHorizontalVelocity = hasVelocity,
                horizontalVelocity = hasVelocity ? new Vector2(BitConverter.ToSingle(packet, 44), BitConverter.ToSingle(packet, 48)) : Vector2.zero };
            return Valid(state);
        }
        static bool Valid(State state) => state.sequence > 0 && !double.IsNaN(state.sentAt) && !double.IsInfinity(state.sentAt)
            && state.sentAt >= 0 && state.steer >= -10000 && state.steer <= 10000 && state.throttle <= 10000
            && state.brake <= 10000 && (short)state.gear >= 0 && (short)state.gear <= 2
            && Finite(state.position.x) && Finite(state.position.y) && Finite(state.position.z)
            && Finite(state.heading) && state.heading >= -180 && state.heading <= 180
            && (!state.hasHorizontalVelocity || ValidHorizontalVelocity(state.horizontalVelocity));
        public static bool ValidHorizontalVelocity(Vector2 velocity) => Finite(velocity.x) && Finite(velocity.y)
            && (double)velocity.x * velocity.x + (double)velocity.y * velocity.y <= 22500d;
        static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        static void Put(byte[] target, int offset, byte[] value) => Buffer.BlockCopy(value, 0, target, offset, value.Length);
    }
}
#endif
