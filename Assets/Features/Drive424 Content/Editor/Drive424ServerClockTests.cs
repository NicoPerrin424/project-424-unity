using NUnit.Framework;
using Perrinn.Drive424;

public sealed class Drive424ServerClockTests
{
    [Test] public void ElapsedTimeAdvancesServerTimeWithoutReadingTheDeviceCalendar()
    {
        double elapsed = 100;
        foreach (long server in new long[] { 1700000000000, 1900000000000 }) {
            var clock = new Drive424ServerClock(server, 99, () => elapsed);
            Assert.That(clock.Now, Is.EqualTo(server + 1000));
            elapsed += 60;
            Assert.That(clock.Now, Is.EqualTo(server + 61000));
            elapsed = 100;
        }
    }
    [Test] public void MissingMalformedOrRewoundTimeCannotAuthorizeACapability()
    {
        foreach (long server in new long[] { 0, -1, long.MaxValue })
            Assert.That(new Drive424ServerClock(server).Ready, Is.False);
        double elapsed = 100;
        var clock = new Drive424ServerClock(1800000000000, 99, () => elapsed);
        elapsed = 98;
        Assert.That(clock.Now, Is.EqualTo(long.MaxValue));
    }
    [Test] public void AdmissionsRemainValidWithServerDatesYearsAwayFromTheDevice()
    {
        foreach (long server in new long[] { 1700000000000, 1900000000000 }) {
            var admission = new Drive424PairAdmission { version=1,protocol="D4S1",slot=0,accountUid="driver",
                trackId="silverstone",sessionId=new string('b',32),leaseId=new string('c',32),
                issuedAt=server,serverTime=server,expiresAt=server+3600000,host="34.153.161.55",port=42486 };
            Assert.That(admission.Valid, Is.True);
        }
    }
    [Test] public void EchoUsesTheServerSampleInsteadOfTheDeviceCalendar()
    {
        foreach(long server in new long[]{1700000000000,1900000000000}) {
            var value=new Drive424EchoAdmission {version=1,accountUid="driver",trackId="silverstone",host="34.153.161.55",port=42486,
                serverTime=server,expiresAt=server+60000,key=System.Convert.ToBase64String(new byte[32]),ticket=System.Convert.ToBase64String(new byte[40])};
            var bytes=System.Text.Encoding.UTF8.GetBytes(UnityEngine.JsonUtility.ToJson(value));
            Assert.That(Drive424EchoAdmission.Parse(bytes,"driver","silverstone").Valid,Is.True);
        }
    }
}
