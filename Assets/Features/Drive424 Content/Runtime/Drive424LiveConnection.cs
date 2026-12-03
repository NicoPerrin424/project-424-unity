using System;
using Perrinn424.Utilities;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Perrinn.Drive424
{
    public sealed class Drive424LiveConnection : IDisposable
    {
        public const int Capacity = 10;
        const int Mac = Drive424PairProtocol.Mac;
        static readonly string[] Colours = Drive424AppearanceData.ColourIds;
        Drive424PairAdmission admission;
        Drive424SessionRecovery recovery;
        readonly Drive424RecoveryClient recoveryClient;
        readonly long packetBudget;
        readonly string displayName, paint;
        bool disposed, recovering;
        IDisposable realTimeLease;
        public int LeaseVersion { get; private set; }
        public int Slot => admission.slot;
        public bool Suspended => recoveryClient?.Suspended == true;
        public bool Alive => !disposed && (Suspended || Running);
        public bool CanManageSession => !disposed && recoveryClient?.CanManage == true;
        public Drive424RecoveryClient SessionControl => recoveryClient;
        public bool Authorized => Running && !recovering && (recovery == null || recovery.Authorized(Drive424PairClient.Now));
        public string Phase => Suspended ? "solo" : recovering ? "reconnecting" : recovery?.Phase(Drive424PairClient.Now) ?? "active";
        bool autopilotAllowed;
        public bool AutopilotAllowed => Suspended || autopilotAllowed && admission != null && admission.Valid;
        byte[] key, ticket, appearanceKey, encryptedAppearance;
        readonly Drive424PairClient[] peers = new Drive424PairClient[Capacity];
        readonly byte[][] leases = new byte[Capacity][];
        readonly double[] leaseTimes = new double[Capacity];
        readonly Drive424TrafficDriver[] drivers = new Drive424TrafficDriver[Capacity];
        UdpClient socket;
        Drive424LiveTimingSource timing;
        public Drive424RaceClock Race { get; private set; } = new Drive424RaceClock();
        public Drive424ReplayControl Replay { get; private set; }
        public Drive424RaceMenuControl RaceMenu { get; private set; }
        internal void AttachAfterReset(Perrinn424CarController car)
        {
#if UNITY_EDITOR
            if (editorEcho) { Drive424LiveRuntime.AttachEditorEcho(car, this); return; }
#endif
            if (!Alive || recoveryClient == null && !admission.Valid) { Dispose(); return; }
            Drive424LiveRuntime.Attach(car, admission, "", "white", this);
        }
        readonly double[] raceSends = new double[128];
        readonly uint[] sentSequences = new uint[128];
        double nextRaceHello, nextConnectionHello;
        uint sequence, pulseSequence;
        int sent;
        double nextSend, lastAuthority, lastPoll;
        #if UNITY_EDITOR
        bool editorEcho;
        public bool IsEditorEcho => editorEcho;
        public event Action<Drive424PairProtocol.State, double> EditorSnapshotSent;
        public static Drive424LiveConnection CreateEditorEcho() => new Drive424LiveConnection();
        Drive424LiveConnection()
        {
            editorEcho = true; peers[1] = new Drive424PairClient();
            drivers[1] = new Drive424TrafficDriver { displayName = "Car two", colourId = "white" };
        }
        public bool AcceptEditorEcho(Drive424PairProtocol.State state, double now) =>
            editorEcho && Editor.Drive424InputMotion.Valid(state) && peers[1].AcceptEditorEcho(state, now);
#endif
        public bool Running => !disposed && !Suspended && (socket != null || recovering && recoveryClient != null && !recoveryClient.Terminal)
#if UNITY_EDITOR
            || editorEcho
#endif
            ;
        public Drive424PairClient Peer(int slot) => peers[slot];
        public Drive424TrafficDriver Driver(int slot) => drivers[slot];

        public Drive424LiveConnection(Drive424PairAdmission value, string name, string colour)
        {
            if (!value.LiveSession || !value.Valid) throw new InvalidOperationException("Driving session expired.");
            displayName = name; paint = colour; packetBudget = value.PacketBudget;
            if (value.recovery != null) recoveryClient = new Drive424RecoveryClient(value);
            OpenAdmission(value);
            realTimeLease = TimeScaleController.RequireRealTime();
        }

        void OpenAdmission(Drive424PairAdmission value)
        {
            timing?.Dispose();
            timing = new Drive424LiveTimingSource();
            string name = displayName, colour = paint;
            if (!value.LiveSession || !value.Valid || admission != null && (value.accountUid != admission.accountUid || value.trackId != admission.trackId))
                throw new InvalidOperationException("Driving session identity changed.");
            recovery = new Drive424SessionRecovery(value.expiresAt, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Drive424PairClient.Now);
            Race = new Drive424RaceClock(); sequence = pulseSequence = 0; nextRaceHello = nextConnectionHello = nextSend = 0;
            Array.Clear(leases, 0, leases.Length); Array.Clear(leaseTimes, 0, leaseTimes.Length);
            Array.Clear(drivers, 0, drivers.Length); Array.Clear(peers, 0, peers.Length);
            autopilotAllowed = Drive424AutopilotPermission.Verify(value);
            admission = value;
            key = Convert.FromBase64String(value.key); ticket = Convert.FromBase64String(value.ticket);
            if (key.Length != 32 || ticket.Length < 40 || ticket.Length > 512)
                throw new InvalidOperationException("Invalid driving session.");
            using (var hmac = new HMACSHA256(key))
                appearanceKey = hmac.ComputeHash(Encoding.ASCII.GetBytes("drive424-session-appearance-v1"));
            var presentation = new byte[97];
            presentation[0] = (byte)Math.Max(0, Array.IndexOf(Colours, colour));
            string safeName = string.IsNullOrWhiteSpace(name) ? "Driver" : name;
            var characters = safeName.ToCharArray();
            Encoding.UTF8.GetEncoder().Convert(characters, 0, characters.Length, presentation, 1, 96, true,
                out _, out int written, out _);
            encryptedAppearance = Encrypt(presentation, written + 1);
            for (int i = 0; i < Capacity; i++) if (i != admission.slot) peers[i] = new Drive424PairClient();
            socket = new UdpClient(AddressFamily.InterNetwork);
            socket.Client.ReceiveBufferSize = 32768;
            socket.Connect(IPAddress.Parse(value.host), value.port);
            Replay = new Drive424ReplayControl(value, ticket, key, packet => {
                if (!Running) return;
                try { socket.Send(packet, packet.Length); } catch (SocketException) { BeginRecovery(); }
            }, () => Authorized);
            RaceMenu = new Drive424RaceMenuControl(value, ticket, key, packet => {
                if (!Running) return;
                try { socket.Send(packet, packet.Length); } catch (SocketException) { BeginRecovery(); }
            }, () => Authorized);
            value.key = null; value.ticket = null;
            lastPoll = lastAuthority = Drive424PairClient.Now;
        }

        byte[] Encrypt(byte[] plain, int count)
        {
            using (var aes = Aes.Create()) {
                aes.Key = appearanceKey; aes.GenerateIV();
                using (var cipher = aes.CreateEncryptor()) {
                    byte[] ciphertext = cipher.TransformFinalBlock(plain, 0, count);
                    var result = new byte[16 + ciphertext.Length];
                    aes.IV.CopyTo(result, 0); ciphertext.CopyTo(result, 16);
                    return result;
                }
            }
        }

        Drive424TrafficDriver ReadDriver(byte[] bytes, int header)
        {
            var fallback = new Drive424TrafficDriver { displayName = "Driver", colourId = "white" };
            int outputHeader = header + 24;
            int length = bytes.Length - outputHeader - Mac;
            if (length < 32 || length % 16 != 0) return fallback;
            try {
                using (var aes = Aes.Create()) {
                    aes.Key = appearanceKey;
                    var iv = new byte[16]; Array.Copy(bytes, outputHeader, iv, 0, 16); aes.IV = iv;
                    using (var decipher = aes.CreateDecryptor()) {
                        byte[] plain = decipher.TransformFinalBlock(bytes, outputHeader + 16, length - 16);
                        if (plain.Length < 2 || plain.Length > 97 || plain[0] >= Colours.Length) return fallback;
                        var name = new UTF8Encoding(false, true).GetString(plain, 1, plain.Length - 1).ToCharArray();
                        for (int i = 0; i < name.Length; i++)
                            if (char.IsControl(name[i]) || name[i] == '\u2028' || name[i] == '\u2029') name[i] = ' ';
                        string displayName = new string(name).Trim();
                        return new Drive424TrafficDriver { displayName = displayName.Length > 0 ? displayName : "Driver",
                            colourId = Colours[plain[0]] };
                    }
                }
            } catch (CryptographicException) { return fallback; }
              catch (DecoderFallbackException) { return fallback; }
        }

        public void Step(Perrinn424CarController car)
        {
            double now = Drive424PairClient.Now;
            if (Suspended) {
                recoveryClient.Poll(now, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), out _);
                return;
            }
            if (!Running) return;
#if UNITY_EDITOR
            if (editorEcho) { peers[1].ForgetStalePeer(now); return; }
#endif
            TimeScaleController.EnforceRealTime();
            double pollGap = now - lastPoll;
            lastPoll = now;
            if (sent >= packetBudget || recoveryClient == null && !admission.Valid) { Dispose(); return; }
            if (recovering) {
                if (recoveryClient.Poll(now, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), out var next)) {
                    try { OpenAdmission(next); recovering = false; LeaseVersion++; }
                    catch { BeginRecovery(); }
                }
                return;
            }
            foreach (var peer in peers) peer?.ForgetStalePeer(now);
            try {
                for (int i = 0; i < 24 && socket.Available > 0; i++) {
                    IPEndPoint remote = null;
                    var bytes = socket.Receive(ref remote);
                    if (bytes.Length == 66 && bytes[4] == 10) {
                        uint ack = BitConverter.ToUInt32(bytes, 5);
                        if (ack <= sequence && sentSequences[ack % 128] == ack
                            && recovery.Observe(bytes, key, sequence, now - raceSends[ack % 128], now)) {
                            pulseSequence = ack;
                            if (recovery.Closed) { BeginRecovery(); return; }
                        }
                        continue;
                    }
                    if (bytes.Length > 4 && bytes[4] == 16) { RaceMenu?.Observe(bytes); continue; }
                    if (bytes.Length > 4 && bytes[4] == 9) { Replay?.Observe(bytes); continue; }
                    if ((bytes.Length == 78 && bytes[4] == 6) || (bytes.Length == 86 && (bytes[4] == 14 || bytes[4] == 18))) {
                        uint ack = BitConverter.ToUInt32(bytes, 5);
                        if (ack <= sequence) Race.Observe(bytes, key, raceSends[ack % 128], now);
                        continue;
                    }
                    if (bytes.Length == 9 + Mac && bytes[0] == 68 && bytes[1] == 52 && bytes[2] == 83 && bytes[3] == 49
                        && (bytes[4] == 3 || bytes[4] == 4) && Drive424PairProtocol.Verify(bytes, key)) {
                        uint acknowledged = BitConverter.ToUInt32(bytes, 5);
                        if (acknowledged <= pulseSequence || acknowledged > sequence) continue;
                        pulseSequence = acknowledged;
                        if (bytes[4] == 4) { BeginRecovery(); return; }
                        if (sentSequences[acknowledged % 128] == acknowledged)
                            recovery.LegacyReceipt(acknowledged, now - raceSends[acknowledged % 128], now);
                        lastAuthority = now;
                        continue;
                    }
                    if (!Drive424PairProtocol.Decode(bytes, key, admission.slot, out var state, true)) continue;
                    int slot = state.slot;
                    int header = Drive424PairProtocol.LiveHeader(bytes);
                    double issuedAt = BitConverter.ToDouble(bytes, header + 16);
                    if (double.IsNaN(issuedAt) || double.IsInfinity(issuedAt) || issuedAt < leaseTimes[slot]) continue;
                    if (leases[slot] == null || issuedAt > leaseTimes[slot]) {
                        leaseTimes[slot] = issuedAt;
                        leases[slot] = new byte[16];
                        Array.Copy(bytes, header, leases[slot], 0, 16);
                        drivers[slot] = ReadDriver(bytes, header);
                        if (!state.replayBot) {
                            drivers[slot].liveSessionId = admission.sessionId;
                            drivers[slot].liveTrackId = admission.trackId;
                            drivers[slot].liveSlot = slot;
                            drivers[slot].liveLeaseId = BitConverter.ToString(leases[slot]).Replace("-", "").ToLowerInvariant();
                        }
                        peers[slot].ResetPeerLease();
                    } else {
                        bool same = true;
                        for (int j = 0; j < 16; j++) if (bytes[header + j] != leases[slot][j]) same = false;
                        if (!same) continue;
                    }
                    peers[slot].Accept(state, now, pollGap);
                }
                if (!recovery.Alive(now)) { BeginRecovery(); return; }
                if (now < nextSend) return;
                nextSend = now + .05;
                var stateToSend = Drive424PairClient.Capture(car);
                Send(stateToSend, now, false);
                timing.Observe(car);
                if (Authorized) {
                    var summary = timing.Summary.Packet(now, admission.slot, ticket, key);
                    if (summary != null) socket.Send(summary, summary.Length);
                }
                if (now >= nextConnectionHello) {
                    nextConnectionHello = now + 5;
                    var hello = new byte[8 + ticket.Length + Mac];
                    hello[0] = 68; hello[1] = 52; hello[2] = 83; hello[3] = 49; hello[4] = 11;
                    hello[5] = (byte)admission.slot;
                    BitConverter.GetBytes((ushort)ticket.Length).CopyTo(hello, 6);
                    ticket.CopyTo(hello, 8); Drive424PairProtocol.Sign(hello, key); socket.Send(hello, hello.Length);
                }
                if (now >= nextRaceHello) {
                    nextRaceHello = now + 5;
                    var hello = new byte[8 + ticket.Length + Mac];
                    hello[0] = 68; hello[1] = 52; hello[2] = 83; hello[3] = 49; hello[4] = 17;
                    hello[5] = (byte)admission.slot;
                    BitConverter.GetBytes((ushort)ticket.Length).CopyTo(hello, 6);
                    ticket.CopyTo(hello, 8); Drive424PairProtocol.Sign(hello, key);
                    socket.Send(hello, hello.Length);
                    // Separate opt-in preserves race/recovery support on older relays.
                    // At most one extra authenticated packet per five seconds; no retry loop.
                    hello[4] = 12; Drive424PairProtocol.Sign(hello, key);
                    socket.Send(hello, hello.Length);
                }
            } catch (SocketException) { BeginRecovery(); }
              catch (ObjectDisposedException) { BeginRecovery(); }
        }

        void Send(Drive424PairProtocol.State state, double now, bool stop)
        {
            sequence = Drive424PairClient.NextSequence(sequence, admission.SequenceOrigin, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            sent++;
            state.sequence = sequence; state.slot = admission.slot; state.timed = true;
            state.sentAt = now; state.sourceTime = Time.fixedTimeAsDouble;
            state.simulationRate = Mathf.Clamp(Time.timeScale, .001f, 2);
            state.poseAge = Math.Max(0, Math.Min(.25, (Drive424LiveFrameClock.AtPoll(now,Time.timeAsDouble) - Time.fixedTimeAsDouble) / state.simulationRate));
            int header = Drive424PairProtocol.TimedHeader;
            int inputHeader = header + Capacity * 12;
            var sample = Drive424PairProtocol.Encode(state, ticket, key, stop ? (byte)2 : (byte)0);
            var packet = new byte[inputHeader + ticket.Length + encryptedAppearance.Length + Mac];
            Array.Copy(sample, packet, header);
            packet[2] = 83;
            using (var writer = new BinaryWriter(new MemoryStream(packet))) {
                writer.BaseStream.Position = header;
                foreach (var peer in peers) {
                    writer.Write(peer != null && peer.HasSnapshot ? peer.Latest.sequence : 0u);
                    writer.Write(peer != null && peer.HasSnapshot ? peer.ReceivedAt : 0d);
                    if (!stop) peer?.Clock.Record(sequence, now);
                }
                writer.Write(ticket);
                writer.Write(encryptedAppearance);
            }
            Drive424PairProtocol.Sign(packet, key);
            raceSends[sequence % 128] = now;
            if (sentSequences != null) sentSequences[sequence % 128] = sequence;
            socket.Send(packet, packet.Length);
#if UNITY_EDITOR
            if (!stop) EditorSnapshotSent?.Invoke(state, now);
#endif
        }

        public bool LeaveSession()
        {
            if (!CanManageSession || !recoveryClient.Leave()) return false;
            CloseSocket(); recovering = false;
            foreach (var peer in peers) peer?.ResetPeerLease();
            realTimeLease?.Dispose(); realTimeLease = null;
            Race = new Drive424RaceClock(); LeaseVersion++;
            return true;
        }

        public bool JoinSession()
        {
            if (!CanManageSession || !recoveryClient.Join()) return false;
            realTimeLease = TimeScaleController.RequireRealTime();
            recovering = true; LeaseVersion++;
            return true;
        }

        void BeginRecovery()
        {
            if (disposed) return;
            CloseSocket();
            foreach (var peer in peers) peer?.ResetPeerLease();
            LeaseVersion++;
            if (recoveryClient == null) { Dispose(); return; }
            recovering = true;
        }

        void CloseSocket()
        {
            timing?.Dispose();
            if (socket == null) return;
            try {
                if (sent < packetBudget)
                    Send(new Drive424PairProtocol.State { rotation = Quaternion.identity }, Drive424PairClient.Now, true);
            } catch (SocketException) { }
              catch (ObjectDisposedException) { }
            finally {
                socket.Close(); socket = null;
                if (key != null) Array.Clear(key, 0, key.Length);
                if (ticket != null) Array.Clear(ticket, 0, ticket.Length);
                if (appearanceKey != null) Array.Clear(appearanceKey, 0, appearanceKey.Length);
            }
        }

        public void Dispose()
        {
            realTimeLease?.Dispose(); realTimeLease = null;
#if UNITY_EDITOR
            if (editorEcho) { editorEcho = false; peers[1].ResetPeerLease(); return; }
#endif
            if (disposed) return;
            disposed = true; CloseSocket(); recoveryClient?.Close();
        }
    }
}
