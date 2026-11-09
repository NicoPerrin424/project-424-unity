#if UNITY_EDITOR
using System;
using System.IO;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using Perrinn.Drive424;

public class Drive424EchoAdmissionTests
{
    [Test]
    public void AdmissionRequiresMatchingOwnerCircuitAndLiveExpiry()
    {
        var value = new Drive424EchoAdmission { version = 1, accountUid = "admin", trackId = "le-mans", host = "34.89.1.2", port = 42486,
            expiresAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 60000,
            ticket = Convert.ToBase64String(new byte[100]), key = Convert.ToBase64String(new byte[32]) };
        var bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(value));
        Assert.That(Drive424EchoAdmission.Parse(bytes, "admin", "le-mans").Valid, Is.True);
        Assert.Throws<InvalidDataException>(() => Drive424EchoAdmission.Parse(bytes, "other", "le-mans"));
        Assert.Throws<InvalidDataException>(() => Drive424EchoAdmission.Parse(bytes, "admin", "silverstone"));
        value.expiresAt = 1;
        Assert.Throws<InvalidDataException>(() => Drive424EchoAdmission.Parse(Encoding.UTF8.GetBytes(JsonUtility.ToJson(value)), "admin", "le-mans"));
        Assert.Throws<InvalidDataException>(() => Drive424EchoAdmission.Parse(new byte[4097], "admin", "le-mans"));
    }
}
#endif
