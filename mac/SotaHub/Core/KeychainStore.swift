import Foundation
import Security

/// Keeps the GitHub sign-in in the Mac's keychain, where other apps can't read it without asking.
struct KeychainStore: SecretStore {
    let service: String

    private var entry: [CFString: Any] {
        [kSecClass: kSecClassGenericPassword, kSecAttrService: service, kSecAttrAccount: "GitHub"]
    }

    func read() -> Data? {
        var found: CFTypeRef?
        let status = SecItemCopyMatching(entry.merging([kSecReturnData: true]) { $1 } as CFDictionary, &found)
        return status == errSecSuccess ? found as? Data : nil
    }

    func save(_ secret: Data) throws {
        // Made anew instead of changed, because a changed entry would still belong to an older version of SotaHub.
        delete()
        let status = SecItemAdd(entry.merging([kSecValueData: secret]) { $1 } as CFDictionary, nil)
        guard status == errSecSuccess else {
            let reason = SecCopyErrorMessageString(status, nil) as String? ?? "error \(status)"
            throw HubError("The sign-in couldn't be saved in the keychain: \(reason)")
        }
    }

    func delete() {
        SecItemDelete(entry as CFDictionary)
    }
}
