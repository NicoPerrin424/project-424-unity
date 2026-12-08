using System;
using System.Collections;
using System.Reflection;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using NUnit.Framework;
using Perrinn424.AutopilotSystem;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using VehiclePhysics.UI;
using Object = UnityEngine.Object;

namespace Perrinn.Drive424.EditorTools
{
    public sealed class Drive424AutopilotTests
    {
        static readonly string[] SessionKinds = { "pair", "live", "pair-admin", "live-admin" };
        static Drive424PairAdmission Admission(bool live) => new Drive424PairAdmission { serverTime = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            version = 1, protocol = live ? "D4S1" : "D4P1", slot = 0,
            accountUid = "test-driver", sessionId = new string('a',32), leaseId = live ? new string('b',32) : null,
            trackId = "silverstone", host = "34.153.161.55", port = 42486,
            issuedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            expiresAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + 3600000,
            key = Convert.ToBase64String(new byte[32]), ticket = Convert.ToBase64String(new byte[64])
        };
        static string Message(Drive424PairAdmission a) => string.Join("\n", "drive424-session-autopilot-v1",
            a.protocol,a.accountUid,a.sessionId,a.trackId,a.slot.ToString(),a.issuedAt.ToString(),
            a.expiresAt.ToString(),a.leaseId??"",a.ticket);
        static bool Verify(Drive424PairAdmission a, string modulus, string exponent) =>
            (bool)typeof(Drive424AutopilotPermission).GetMethod("Verify",BindingFlags.Static|BindingFlags.NonPublic)
                .Invoke(null,new object[] { a,modulus,exponent });
        [TestCase(false)] [TestCase(true)]
        public void SignedPermissionRejectsMissingTamperedExpiredAndWrongSession(bool live)
        {
            using(var rsa = new RSACryptoServiceProvider(2048)) {

                var key = rsa.ExportParameters(false);
                string modulus = Convert.ToBase64String(key.Modulus), exponent = Convert.ToBase64String(key.Exponent);
                var a = Admission(live);
                // Keep the legacy pair's exact one-hour contract.
                a.expiresAt = a.issuedAt + 3600000;
                Assert.That(Verify(a,modulus,exponent),Is.False);
                a.autopilotGrant = Convert.ToBase64String(rsa.SignData(Encoding.UTF8.GetBytes(Message(a)),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1));
                Assert.That(a.Valid,Is.True);
                Assert.That(a.autopilotGrant.Length,Is.EqualTo(344));
                Assert.That(Verify(a,modulus,exponent),Is.True);
                a.slot = 1;
                Assert.That(Verify(a,modulus,exponent),Is.False);
                a.slot = 0; a.accountUid = "other";
                Assert.That(Verify(a,modulus,exponent),Is.False);
                a.accountUid = "test-driver"; a.autopilotGrant = "invalid";
                Assert.That(Verify(a,modulus,exponent),Is.False);
                a.expiresAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()-1;
                Assert.That(Verify(a,modulus,exponent),Is.False);
            }
        }
        [UnityTearDown] public IEnumerator Cleanup()
        {
            if(UnityEditor.EditorApplication.isPlaying) yield return new ExitPlayMode();
        }
        [UnityTest] public IEnumerator SessionDisengagesAndBlocksAutopilotAndMenuUntilDisconnect([ValueSource(nameof(SessionKinds))] string kind)
        {
            EditorSceneManager.OpenScene("Assets/Scenes/424 Silverstone Scene.unity");
            foreach(var behaviour in Object.FindObjectsOfType<MonoBehaviour>())
                if(behaviour.GetType().Name=="MotionSystemsPlatform" || behaviour.GetType().Name=="TelemetryLapWriter") behaviour.enabled=false;
            yield return new EnterPlayMode();
            yield return null;
            CheckSession(kind);
            yield return new ExitPlayMode();
        }
        void CheckSession(string kind)
        {
            bool live=kind.StartsWith("live"), admin=kind.EndsWith("admin");
            var car = Object.FindObjectOfType<Perrinn424CarController>();
            Assert.That(car,Is.Not.Null,"Scene must retain its owned driving car.");
            var autopilot = car.GetComponentInChildren<BaseAutopilot>();
            Assert.That(autopilot,Is.Not.Null);
            var type=typeof(VRInputSettings).Assembly.GetType("VehiclePhysics.UI.VRDrivingActions");
            Assert.That(type,Is.Not.Null);
            var actions=Activator.CreateInstance(type,new object[] { Camera.main });
            Func<bool> available=()=>(bool)type.GetProperty("AutopilotAvailable").GetValue(actions);
            Func<bool> toggle=()=>(bool)type.GetMethod("ToggleAutopilot").Invoke(actions,null);
            Assert.That(autopilot.CanActivate,Is.True);
            autopilot.ToggleStatus();
            Assert.That(autopilot.IsOn,Is.True);
            var a = Admission(live); a.expiresAt = a.issuedAt + 3600000;
            using(var rsa=new RSACryptoServiceProvider(2048)) {

                if(admin) {
                    var key=rsa.ExportParameters(false);
                    var field=typeof(Drive424AutopilotPermission).GetField("publicKey",BindingFlags.Static|BindingFlags.NonPublic);
                    var value=Activator.CreateInstance(field.FieldType,true);
                    field.FieldType.GetField("modulus").SetValue(value,Convert.ToBase64String(key.Modulus));
                    field.FieldType.GetField("exponent").SetValue(value,Convert.ToBase64String(key.Exponent));
                    field.SetValue(null,value);
                    a.autopilotGrant=Convert.ToBase64String(rsa.SignData(Encoding.UTF8.GetBytes(Message(a)),HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1));
                }
            }
            MonoBehaviour session;
            if(live) session=Drive424LiveRuntime.Attach(car,a,"Driver","white",null);
            else { Drive424PairRuntime.Attach(car,a); session=car.GetComponent<Drive424PairRuntime>(); }
            Assert.That(autopilot.IsOn,Is.EqualTo(admin),"Joining must immediately disengage existing autopilot.");
            Assert.That(autopilot.CanActivate,Is.EqualTo(admin),"An empty session still restricts autopilot.");
            if(autopilot.IsOn) autopilot.ToggleStatus();
            autopilot.ToggleStatus();
            Assert.That(autopilot.IsOn,Is.EqualTo(admin),"Keyboard and programmatic activation must be blocked.");
            Assert.That(available(),Is.EqualTo(admin),"Both menus share this availability.");
            Assert.That(toggle(),Is.EqualTo(admin));
            if(!admin) Assert.That(type.GetProperty("AutopilotLabel").GetValue(actions),Is.EqualTo("Autopilot: Unavailable"));
            var menuButton=Object.FindObjectsOfType<Button>().Single(b=>b.name=="Menu");
            menuButton.onClick.Invoke();
            var menu=menuButton.transform.parent.Find("Desktop driving menu");
            var autopilotButton=menu.GetComponentsInChildren<Button>(true).Single(b=>b.name=="Autopilot: Off");
            Assert.That(autopilotButton.interactable,Is.EqualTo(admin),"The displayed button reflects session permission.");
            var connection=session.GetType().GetMethod("DetachForReset",BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic).Invoke(session,null);
            Object.DestroyImmediate(session);
            connection.GetType().GetMethod("AttachAfterReset",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(connection,new object[] {car});
            session=live?(MonoBehaviour)car.GetComponent<Drive424LiveRuntime>():car.GetComponent<Drive424PairRuntime>();
            Assert.That(autopilot.CanActivate,Is.EqualTo(admin),"The same admission retains its permission after reset.");
            session.enabled=false;
            Assert.That(autopilot.CanActivate,Is.True);
            Assert.That(available(),Is.True);
            autopilot.ToggleStatus();
            Assert.That(autopilot.IsOn,Is.True,"Solo access returns after leaving the session.");
        }
    }
}
