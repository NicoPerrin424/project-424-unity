// Release tooling only. The private RSA key remains in macOS Keychain.
import Foundation
import Security

let tag = Data("com.perrinn.drive424.update-signing.v1".utf8)
func fail(_ message: String) -> Never {
    FileHandle.standardError.write(Data((message + "\n").utf8))
    exit(1)
}
func storedKey(create: Bool) -> SecKey {
    let query: [String: Any] = [kSecClass as String: kSecClassKey,
        kSecAttrApplicationTag as String: tag, kSecAttrKeyType as String: kSecAttrKeyTypeRSA,
        kSecAttrKeyClass as String: kSecAttrKeyClassPrivate, kSecReturnRef as String: true]
    var found: CFTypeRef?
    let status = SecItemCopyMatching(query as CFDictionary, &found)
    if status == errSecSuccess { return (found as! SecKey) }
    guard status == errSecItemNotFound, create else { fail("Release key unavailable in macOS Keychain (status \(status)).") }
    var error: Unmanaged<CFError>?
    let attributes: [String: Any] = [kSecAttrKeyType as String: kSecAttrKeyTypeRSA,
        kSecAttrKeySizeInBits as String: 3072,
        kSecPrivateKeyAttrs as String: [kSecAttrIsPermanent as String: true,
            kSecAttrApplicationTag as String: tag, kSecAttrLabel as String: "PERRINN Drive 424 update signing",
            kSecAttrIsExtractable as String: false]]
    guard let key = SecKeyCreateRandomKey(attributes as CFDictionary, &error) else {
        fail("Could not create the release key in macOS Keychain.")
    }
    return key
}
let arguments = Array(CommandLine.arguments.dropFirst())
guard arguments.count == 1, ["init", "public", "sign"].contains(arguments[0]) else { fail("Use init, public or sign.") }
let key = storedKey(create: arguments[0] == "init")
if arguments[0] == "sign" {
    let message = FileHandle.standardInput.readData(ofLength: 1025)
    guard !message.isEmpty, message.count <= 1024 else { fail("Invalid signing message size.") }
    var error: Unmanaged<CFError>?
    guard let result = SecKeyCreateSignature(key, .rsaSignatureMessagePKCS1v15SHA256, message as CFData, &error) else {
        fail("Keychain release signing failed or was declined.")
    }
    print((result as Data).base64EncodedString())
} else {
    var error: Unmanaged<CFError>?
    guard let publicKey = SecKeyCopyPublicKey(key),
          let data = SecKeyCopyExternalRepresentation(publicKey, &error) else { fail("Could not read the public key.") }
    print((data as Data).base64EncodedString())
}
