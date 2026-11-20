using System;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using VehiclePhysics;

namespace Perrinn.Drive424
{
    public static class Drive424AutopilotPermission
    {
        [Serializable] sealed class PublicKey { public string modulus, exponent; }
        static PublicKey publicKey;

        public static bool Allowed(VehicleBase car)
        {
            if (!car) return true;
            var live = car.GetComponent<Drive424LiveRuntime>();
            var pair = car.GetComponent<Drive424PairRuntime>();
#if UNITY_EDITOR
            if (live && live.Running && live.Connection.IsEditorEcho) return true;
#endif
            return (!live || !live.Running || live.Connection.AutopilotAllowed)
                && (!pair || !pair.Running || pair.Client.AutopilotAllowed);
        }

        public static bool Verify(Drive424PairAdmission admission)
        {
            if (publicKey == null) {
                var asset = Resources.Load<TextAsset>("Drive424AutopilotPublicKey");
                if (!asset) return false;
                publicKey = JsonUtility.FromJson<PublicKey>(asset.text);
            }
            return Verify(admission, publicKey.modulus, publicKey.exponent);
        }

        internal static bool Verify(Drive424PairAdmission admission, string modulus, string exponent)
        {
            try {
                if (admission == null || !admission.Valid || admission.autopilotGrant == null
                    || admission.autopilotGrant.Length != 344) return false;
                var message = string.Join("\n", "drive424-session-autopilot-v1", admission.protocol,
                    admission.accountUid, admission.sessionId, admission.trackId,
                    admission.slot.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    admission.issuedAt.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    admission.expiresAt.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    admission.leaseId ?? "", admission.ticket);
                using (var rsa = RSA.Create()) {
                    rsa.ImportParameters(new RSAParameters { Modulus = Convert.FromBase64String(modulus),
                        Exponent = Convert.FromBase64String(exponent) });
                    return rsa.VerifyData(Encoding.UTF8.GetBytes(message), Convert.FromBase64String(admission.autopilotGrant),
                        HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                }
            } catch (Exception error) when (error is ArgumentException || error is FormatException || error is CryptographicException) {
                return false;
            }
        }
    }
}
