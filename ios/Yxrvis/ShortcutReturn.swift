import Foundation

enum ShortcutReturn {
    static let scheme = "app-yxrvis-callback"
    enum Status: String { case success, cancel, error }

    static func start(name: String, nonce: UUID) -> URL? {
        guard PhoneApp.shortcut(name) != nil else { return nil }
        var url = URLComponents()
        url.scheme = "shortcuts"
        url.host = "x-callback-url"
        url.path = "/run-shortcut"
        let callbacks: [Status] = [.success, .cancel, .error]
        let items = [URLQueryItem(name: "name", value: name)] + callbacks.map { status in
            URLQueryItem(name: "x-\(status.rawValue)",
                         value: "\(scheme)://shortcut/\(status.rawValue)?nonce=\(nonce.uuidString)")
        }
        let allowed = CharacterSet(charactersIn: "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~")
        url.percentEncodedQuery = items.compactMap { item in
            item.value?.addingPercentEncoding(withAllowedCharacters: allowed).map { item.name + "=" + $0 }
        }.joined(separator: "&")
        return url.url
    }

    static func accept(_ url: URL, nonce: UUID) -> (Status, String)? {
        guard url.absoluteString.utf8.count <= 64_000,
              url.scheme == scheme, url.host == "shortcut",
              let status = Status(rawValue: String(url.path.dropFirst())),
              let query = URLComponents(url: url, resolvingAgainstBaseURL: false)?.queryItems,
              query.filter({ $0.name == "nonce" }).map(\.value) == [nonce.uuidString] else { return nil }
        let result = status == .success ? query.first(where: { $0.name == "result" })?.value ?? "" : ""
        return (status, String(result.prefix(4_000)))
    }
}
