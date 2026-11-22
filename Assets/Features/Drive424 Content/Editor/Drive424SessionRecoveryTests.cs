using System;
using NUnit.Framework;
using Perrinn.Drive424;

public sealed class Drive424SessionRecoveryTests
{
    const long Utc = 1800000000000;
    static readonly byte[] Key = new byte[32];
    static byte[] Receipt(uint sequence, long at, long permission, long seat, byte phase)
    {
        var bytes = new byte[66]; bytes[0] = 68; bytes[1] = 52; bytes[2] = 83; bytes[3] = 49; bytes[4] = 10;
        BitConverter.GetBytes(sequence).CopyTo(bytes, 5); BitConverter.GetBytes((double)at).CopyTo(bytes, 9);
        BitConverter.GetBytes((double)permission).CopyTo(bytes, 17); BitConverter.GetBytes((double)seat).CopyTo(bytes, 25);
        bytes[33] = phase; Drive424PairProtocol.Sign(bytes, Key); return bytes;
    }
    [Test] public void DelayedRenewalRecoversWithoutExtendingPermissionOrLosingTheValidSeat()
    {
        var state = new Drive424SessionRecovery(Utc + 28800000, Utc, 0);
        Assert.That(state.Phase(0), Is.EqualTo("joining"));
        Assert.That(state.Observe(Receipt(1, Utc, Utc + 10000, Utc + 25000, 0), Key, 1, 0, 0), Is.True);
        Assert.That(state.Authorized(10), Is.False); Assert.That(state.Alive(13), Is.True);
        Assert.That(state.Phase(13), Is.EqualTo("reconnecting"));
        state.Observe(Receipt(2, Utc + 13000, 0, Utc + 25000, 1), Key, 2, 0, 13);
        Assert.That(state.Authorized(14), Is.False); Assert.That(state.Alive(25), Is.False);
        state.Observe(Receipt(3, Utc + 14000, Utc + 24000, Utc + 39000, 0), Key, 3, 0, 14);
        Assert.That(state.Phase(14), Is.EqualTo("active"));
        state.Observe(Receipt(4, Utc + 15000, 0, Utc + 39000, 2), Key, 4, 0, 15);
        Assert.That(state.Closed, Is.True); Assert.That(state.Alive(15), Is.False);
    }
    [Test] public void DelayedPacketsCannotProlongServerDeadlinesAndStartupHasAFixedLimit()
    {
        var state = new Drive424SessionRecovery(Utc + 28800000, Utc, 0);
        Assert.That(state.Alive(179), Is.True); Assert.That(state.Alive(180), Is.False);
        state.Observe(Receipt(1, Utc, Utc + 10000, Utc + 25000, 0), Key, 1, 6.5, 6.5);
        Assert.That(state.Authorized(9.9), Is.True); Assert.That(state.Authorized(10), Is.False);
        Assert.That(state.Alive(24.9), Is.True); Assert.That(state.Alive(25), Is.False);
        Assert.That(state.Observe(Receipt(1, Utc + 10000, Utc + 20000, Utc + 35000, 0), Key, 2, 0, 10), Is.False);
        var tampered = Receipt(2, Utc + 10000, Utc + 20000, Utc + 35000, 0); tampered[17] ^= 1;
        Assert.That(state.Observe(tampered, Key, 2, 0, 10), Is.False);
    }
    [Test] public void AdmissionExpiryAndMalformedPermissionCannotBeOverriddenByReceipts()
    {
        var state = new Drive424SessionRecovery(Utc + 20000, Utc, 0);
        Assert.That(state.Observe(Receipt(1, Utc, Utc + 11000, Utc + 20000, 0), Key, 1, 0, 0), Is.False);
        Assert.That(state.Observe(Receipt(1, Utc, Utc + 10000, Utc + 25000, 0), Key, 1, 0, 0), Is.False);
        Assert.That(state.Observe(Receipt(1, Utc, Utc + 10000, Utc + 20000, 0), Key, 1, 0, 0), Is.True);
        Assert.That(state.Alive(20), Is.False);
    }
}
