import Network
import CryptoKit
import Security
import SwiftUI

@MainActor @Observable final class WifiSyncClient {
    var status = "Pair with your PC to start syncing."
    private var busy = false
    private var connection: NWConnection?
    private let key: [String: Any]
    init(account: String = "desktop") {
        key = [
        kSecClass as String: kSecClassGenericPassword,
        kSecAttrService as String: "app.yxrvis.wifi-sync",
        kSecAttrAccount as String: account
        ]
    }
    struct Peer: Codable {
        let host: String
        let pin: Data
        let credential: Data
    }
    private func saved() -> Peer? {
        var query = key
        query[kSecReturnData as String] = true
        var result: CFTypeRef?
        guard SecItemCopyMatching(query as CFDictionary, &result) == errSecSuccess,
              let data = result as? Data else { return nil }
        return try? JSONDecoder().decode(Peer.self, from: data)
    }
    private func save(_ peer: Peer) throws {
        let data = try JSONEncoder().encode(peer)
        let fields: [String: Any] = [kSecValueData as String: data,
            kSecAttrAccessible as String: kSecAttrAccessibleWhenUnlockedThisDeviceOnly]
        let updated = SecItemUpdate(key as CFDictionary, fields as CFDictionary)
        if updated == errSecItemNotFound {
            guard SecItemAdd(key.merging(fields){ _, new in new } as CFDictionary,nil) == errSecSuccess else { throw CocoaError(.fileWriteUnknown) }
        } else if updated != errSecSuccess { throw CocoaError(.fileWriteUnknown) }
    }
    func stop() { connection?.cancel() }
    private func exchange(_ peer: Peer, request: Data, pairing: Bool) async throws -> Data {
        let tls = NWProtocolTLS.Options()
        let pin = peer.pin
        sec_protocol_options_set_verify_block(tls.securityProtocolOptions, { _, trust, complete in
            let ref = sec_trust_copy_ref(trust).takeRetainedValue()
            guard let chain = SecTrustCopyCertificateChain(ref) as? [SecCertificate], let cert = chain.first else { complete(false); return }
            complete(Data(SHA256.hash(data: SecCertificateCopyData(cert) as Data)) == pin)
        }, .global())
        let options = NWParameters(tls: tls)
        options.requiredInterfaceType = .wifi
        let conn = NWConnection(host: NWEndpoint.Host(peer.host), port: 49327, using: options)
        connection = conn
        defer { conn.cancel(); connection = nil }
        let timeout = Task { try await Task.sleep(for: .seconds(12)); conn.cancel() }
        defer { timeout.cancel() }
        conn.start(queue: .global())
        try await withCheckedThrowingContinuation { (resume: CheckedContinuation<Void, Error>) in
            conn.send(content: request, completion: .contentProcessed { error in
                if let error { resume.resume(throwing: error) } else { resume.resume() }
            })
        }
        func read(_ count: Int) async throws -> Data {
            var bytes = Data()
            while bytes.count < count {
                let remaining = count - bytes.count
                let part: Data = try await withCheckedThrowingContinuation { resume in
                    conn.receive(minimumIncompleteLength: 1, maximumLength: remaining) { data, _, _, error in
                        if let data, !data.isEmpty { resume.resume(returning: data) }
                        else { resume.resume(throwing: error.map { $0 as Error } ?? CocoaError(.fileReadUnknown)) }
                    }
                }
                bytes.append(part)
            }
            return bytes
        }
        if pairing { return try await read(1) }
        let length = try await read(4).reduce(0) { $0 * 256 + Int($1) }
        guard (1...16*1024*1024).contains(length) else { throw CocoaError(.fileReadCorruptFile) }
        return try await read(length)
    }
    func pair(_ input: String) async {
        guard !busy else { return }
        busy = true; defer { busy = false }
        do {
            let parts = input.trimmingCharacters(in: .whitespacesAndNewlines).components(separatedBy: "|")
            guard parts.count == 3, parts[0].hasSuffix(".local"), parts[0].split(separator: ".").count == 2,
                  let pin = Data(base64Encoded: parts[1]), pin.count == 32,
                  let token = Data(base64Encoded: parts[2]), token.count == 32 else { throw CocoaError(.validationMissingMandatoryProperty) }
            var bytes = [UInt8](repeating: 0, count: 32)
            guard SecRandomCopyBytes(kSecRandomDefault,bytes.count,&bytes) == errSecSuccess else { throw CocoaError(.fileWriteUnknown) }
            let peer = Peer(host: parts[0], pin: pin, credential: Data(bytes))
            guard try await exchange(peer, request: Data([1])+token+peer.credential, pairing: true) == Data([1]) else { throw CocoaError(.fileReadUnknown) }
            try save(peer)
            status = "Paired. Keep Vespr open to sync."
        } catch { status = "Pairing failed. Check the code and Wi-Fi. " + error.localizedDescription }
    }
    func sync(_ store: Store) async {
        guard !busy, let peer = saved() else { return }
        busy = true; defer { busy = false }
        do {
            let data = try store.merge([])
            var size = UInt32(data.count).bigEndian
            let packet = Data([2])+peer.credential+withUnsafeBytes(of: &size){ Data($0) }+data
            let received = try await exchange(peer,request: packet,pairing: false)
            let before = store.workspace.items
            _ = try store.merge([received])
            let after = store.workspace.items
            for entry in before where entry.kind == .reminder && !after.contains(entry) { ReminderNotifications.shared.cancel(entry.id) }
            for entry in after where entry.kind == .reminder && !entry.done && !before.contains(entry) {
                if let due = entry.due, due > Date() { _ = await ReminderNotifications.shared.schedule(entry) }
            }
            status = "Synced " + Date().formatted(date: .omitted,time: .standard)
        } catch { status = "Waiting for PC on Wi-Fi. " + error.localizedDescription }
    }
}
