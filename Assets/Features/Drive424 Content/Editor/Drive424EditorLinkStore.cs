#if UNITY_EDITOR
using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Perrinn.Drive424.Editor
{
    // The repository and EditorPrefs never contain an account credential.
    internal static class Drive424EditorLinkStore
    {
        [Serializable] internal sealed class Credential
        {
            public int version = 1;
            public string token, accountUid;
            public string Id => Digest(token);
            public bool Valid => version == 1 && token != null && System.Text.RegularExpressions.Regex.IsMatch(token, "^[a-f0-9]{64}$")
                && (string.IsNullOrEmpty(accountUid) || System.Text.RegularExpressions.Regex.IsMatch(accountUid, "^[A-Za-z0-9_-]{1,128}$"));
        }
        internal interface IVault { string Read(string account); void Write(string account, string value); void Delete(string account); }
        internal static IVault Vault = new SystemVault();
        static string Account => Digest(Path.GetFullPath(Application.dataPath));
        internal static string Digest(string text)
        {
            using (var sha = SHA256.Create()) return Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(text)));
        }
        static string Hex(byte[] bytes) => BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
        internal static Credential Create()
        {
            var bytes = new byte[32]; using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
            var value = new Credential { token = Hex(bytes) }; Array.Clear(bytes, 0, bytes.Length);
            return value;
        }
        internal static Credential Load()
        {
            var raw = Vault.Read(Account); if (raw == null) return null;
            var value = JsonUtility.FromJson<Credential>(raw);
            if (value == null || !value.Valid) throw new InvalidOperationException("Editor link unavailable.");
            return value;
        }
        internal static void Save(Credential value)
        {
            if (value == null || !value.Valid) throw new InvalidOperationException("Editor link unavailable.");
            Vault.Write(Account, JsonUtility.ToJson(value));
        }
        internal static void Delete() => Vault.Delete(Account);

        internal sealed class SystemVault : IVault
        {
            const string Service = "com.perrinn.drive424.editor";
            static bool Mac => Application.platform == RuntimePlatform.OSXEditor;
            static bool Windows => Application.platform == RuntimePlatform.WindowsEditor;
            static Exception Unavailable() => new InvalidOperationException("Secure editor storage unavailable.");
            public string Read(string account)
            {
                if (Mac) {
                    var service = Encoding.UTF8.GetBytes(Service); var user = Encoding.UTF8.GetBytes(account);
                    int result = SecKeychainFindGenericPassword(IntPtr.Zero, (uint)service.Length, service, (uint)user.Length, user,
                        out uint length, out IntPtr data, out IntPtr item);
                    if (result == -25300) return null;
                    if (result != 0) throw Unavailable();
                    try {
                        if (length > 2048) throw Unavailable();
                        var bytes = new byte[length]; Marshal.Copy(data, bytes, 0, bytes.Length);
                        try { return Encoding.UTF8.GetString(bytes); } finally { Array.Clear(bytes, 0, bytes.Length); }
                    } finally { SecKeychainItemFreeContent(IntPtr.Zero, data); if (item != IntPtr.Zero) CFRelease(item); }
                }
                if (Windows) {
                    if (!CredRead(Service + "/" + account, 1, 0, out IntPtr pointer)) {
                        if (Marshal.GetLastWin32Error() == 1168) return null;
                        throw Unavailable();
                    }
                    try {
                        var credential = Marshal.PtrToStructure<WindowsCredential>(pointer);
                        if (credential.Size > 2048) throw Unavailable();
                        var bytes = new byte[credential.Size]; Marshal.Copy(credential.Blob, bytes, 0, bytes.Length);
                        try { return Encoding.UTF8.GetString(bytes); } finally { Array.Clear(bytes, 0, bytes.Length); }
                    } finally { CredFree(pointer); }
                }
                throw Unavailable();
            }
            public void Write(string account, string value)
            {
                var bytes = Encoding.UTF8.GetBytes(value);
                if (bytes.Length > 2048) throw Unavailable();
                try {
                    if (Mac) {
                        var service = Encoding.UTF8.GetBytes(Service); var user = Encoding.UTF8.GetBytes(account);
                        int found = SecKeychainFindGenericPassword(IntPtr.Zero, (uint)service.Length, service, (uint)user.Length, user,
                            out uint length, out IntPtr data, out IntPtr item);
                        if (found == 0) {
                            SecKeychainItemFreeContent(IntPtr.Zero, data);
                            try { if (SecKeychainItemModifyAttributesAndData(item, IntPtr.Zero, (uint)bytes.Length, bytes) != 0) throw Unavailable(); }
                            finally { CFRelease(item); }
                        } else if (found == -25300) {
                            if (SecKeychainAddGenericPassword(IntPtr.Zero, (uint)service.Length, service, (uint)user.Length, user,
                                (uint)bytes.Length, bytes, out item) != 0) throw Unavailable();
                            if (item != IntPtr.Zero) CFRelease(item);
                        } else throw Unavailable();
                        return;
                    }
                    if (Windows) {
                        IntPtr data = Marshal.AllocHGlobal(bytes.Length);
                        try {
                            Marshal.Copy(bytes, 0, data, bytes.Length);
                            var credential = new WindowsCredential { Type = 1, Target = Service + "/" + account,
                                Size = (uint)bytes.Length, Blob = data, Persist = 2, User = "PERRINN Unity Editor" };
                            if (!CredWrite(ref credential, 0)) throw Unavailable();
                        } finally {
                            Marshal.Copy(new byte[bytes.Length], 0, data, bytes.Length); Marshal.FreeHGlobal(data);
                        }
                        return;
                    }
                    throw Unavailable();
                } finally { Array.Clear(bytes, 0, bytes.Length); }
            }
            public void Delete(string account)
            {
                if (Mac) {
                    var service = Encoding.UTF8.GetBytes(Service); var user = Encoding.UTF8.GetBytes(account);
                    int result = SecKeychainFindGenericPassword(IntPtr.Zero, (uint)service.Length, service, (uint)user.Length, user,
                        out uint length, out IntPtr data, out IntPtr item);
                    if (result == -25300) return;
                    if (result != 0) throw Unavailable();
                    SecKeychainItemFreeContent(IntPtr.Zero, data);
                    try { if (SecKeychainItemDelete(item) != 0) throw Unavailable(); } finally { CFRelease(item); }
                    return;
                }
                if (Windows) {
                    if (!CredDelete(Service + "/" + account, 1, 0) && Marshal.GetLastWin32Error() != 1168) throw Unavailable();
                    return;
                }
                throw Unavailable();
            }
            const string Security = "/System/Library/Frameworks/Security.framework/Security";
            [DllImport(Security)] static extern int SecKeychainFindGenericPassword(IntPtr keychain, uint serviceLength, byte[] service,
                uint accountLength, byte[] account, out uint length, out IntPtr data, out IntPtr item);
            [DllImport(Security)] static extern int SecKeychainAddGenericPassword(IntPtr keychain, uint serviceLength, byte[] service,
                uint accountLength, byte[] account, uint length, byte[] data, out IntPtr item);
            [DllImport(Security)] static extern int SecKeychainItemModifyAttributesAndData(IntPtr item, IntPtr attributes, uint length, byte[] data);
            [DllImport(Security)] static extern int SecKeychainItemFreeContent(IntPtr attributes, IntPtr data);
            [DllImport(Security)] static extern int SecKeychainItemDelete(IntPtr item);
            [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")] static extern void CFRelease(IntPtr item);
            [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct WindowsCredential
            {
                public uint Flags, Type;
                public string Target, Comment;
                public long Written;
                public uint Size;
                public IntPtr Blob;
                public uint Persist, AttributeCount;
                public IntPtr Attributes;
                public string Alias, User;
            }
            [DllImport("Advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)] static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);
            [DllImport("Advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)] static extern bool CredWrite(ref WindowsCredential credential, uint flags);
            [DllImport("Advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)] static extern bool CredDelete(string target, uint type, uint flags);
            [DllImport("Advapi32.dll")] static extern void CredFree(IntPtr credential);
        }
    }
}
#endif
