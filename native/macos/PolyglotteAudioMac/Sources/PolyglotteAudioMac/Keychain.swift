import Foundation
import Security

/// Generic passwords in the user's login keychain.
///
/// The file-based keychain is used on purpose: the data-protection keychain needs a
/// keychain-access-groups entitlement, which an ad hoc signed app does not have.
enum Keychain {
    private static func query(_ service: String, _ account: String) -> [String: Any] {
        [
            kSecClass as String: kSecClassGenericPassword,
            kSecAttrService as String: service,
            kSecAttrAccount as String: account,
        ]
    }

    static func save(service: String, account: String, value: String) -> OSStatus {
        let data = Data(value.utf8)
        let base = query(service, account)
        var status = SecItemUpdate(base as CFDictionary, [kSecValueData as String: data] as CFDictionary)
        guard status == errSecItemNotFound else { return status }
        var add = base
        add[kSecValueData as String] = data
        add[kSecAttrLabel as String] = service
        add[kSecAttrAccessible as String] = kSecAttrAccessibleAfterFirstUnlock
        status = SecItemAdd(add as CFDictionary, nil)
        if status == errSecParam || status == errSecMissingEntitlement {
            // Some keychains reject kSecAttrAccessible: store without it rather than fail.
            add[kSecAttrAccessible as String] = nil
            status = SecItemAdd(add as CFDictionary, nil)
        }
        return status
    }

    static func load(service: String, account: String) -> (String?, OSStatus) {
        var search = query(service, account)
        search[kSecReturnData as String] = true
        search[kSecMatchLimit as String] = kSecMatchLimitOne
        var result: CFTypeRef?
        let status = SecItemCopyMatching(search as CFDictionary, &result)
        guard status == errSecSuccess else { return (nil, status) }
        guard let data = result as? Data, let text = String(data: data, encoding: .utf8) else { return (nil, errSecDecode) }
        return (text, errSecSuccess)
    }

    /// Success when the item is gone, including when it never existed.
    static func delete(service: String, account: String) -> OSStatus {
        let status = SecItemDelete(query(service, account) as CFDictionary)
        return status == errSecItemNotFound ? errSecSuccess : status
    }
}
