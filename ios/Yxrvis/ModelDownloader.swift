import CryptoKit
import Foundation
import Observation

/// Downloads the GGUF model to Application Support as a .part file, resumes with HTTP Range,
/// and only renames it into place once its SHA-256 matches.
/// shortcut: foreground URLSession, so the download pauses if iOS suspends the app; switch to a background session if that matters.
@Observable final class ModelDownloader: NSObject, URLSessionDataDelegate {
    static let source = URL(string: "https://huggingface.co/Qwen/Qwen2.5-1.5B-Instruct-GGUF/resolve/main/qwen2.5-1.5b-instruct-q4_k_m.gguf")!
    static let sha256 = "6a1a2eb6d15622bf3c96857206351ba97e1af16c30d7a74ee38970e434e9407e"
    static let checksumMismatch = "The download did not match its published checksum. Choose Download to try again."

    enum State: Equatable { case idle, downloading, verifying, failed(String) }

    private(set) var state = State.idle
    private(set) var received: Int64 = 0
    private(set) var total: Int64 = 1_120_000_000
    private(set) var installed = false

    let fileURL: URL
    private let partURL: URL
    private var session: URLSession?
    private var handle: FileHandle?
    private var written: Int64 = 0

    override init() {
        var dir = Store.supportDirectory.appendingPathComponent("Models", isDirectory: true)
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        var values = URLResourceValues()
        values.isExcludedFromBackup = true
        try? dir.setResourceValues(values)
        fileURL = dir.appendingPathComponent("qwen2.5-1.5b-instruct-q4_k_m.gguf")
        partURL = fileURL.appendingPathExtension("part")
        super.init()
        installed = FileManager.default.fileExists(atPath: fileURL.path)
        received = partSize
    }

    private var partSize: Int64 {
        ((try? FileManager.default.attributesOfItem(atPath: partURL.path))?[.size] as? NSNumber)?.int64Value ?? 0
    }

    var progressText: String {
        "Language model · \(received / 1_000_000) MB of \(String(format: "%.2f GB", Double(total) / 1e9))"
    }

    func start() {
        guard state != .downloading, state != .verifying, !installed else { return }
        if !FileManager.default.fileExists(atPath: partURL.path) {
            FileManager.default.createFile(atPath: partURL.path, contents: nil)
        }
        written = partSize
        received = written
        var request = URLRequest(url: Self.source)
        if written > 0 { request.setValue("bytes=\(written)-", forHTTPHeaderField: "Range") }
        // Callbacks arrive on the main queue; chunks are small, and progress is published at most once per MB.
        session = URLSession(configuration: .ephemeral, delegate: self, delegateQueue: .main)
        session?.dataTask(with: request).resume()
        state = .downloading
    }

    func pause() {
        session?.invalidateAndCancel()
    }

    func urlSession(_ session: URLSession, dataTask: URLSessionDataTask, didReceive response: URLResponse,
                    completionHandler: @escaping (URLSession.ResponseDisposition) -> Void) {
        let status = (response as? HTTPURLResponse)?.statusCode ?? 0
        do {
            let h = try FileHandle(forWritingTo: partURL)
            switch status {
            case 206:
                try h.seekToEnd()
            case 200:  // server ignored the Range header: start again
                try h.truncate(atOffset: 0)
                written = 0
            case 416:  // nothing left to fetch: the .part file is already complete
                try h.close()
                completionHandler(.cancel)
                return
            default:
                throw EngineError(message: "The server answered with status \(status).")
            }
            handle = h
            if response.expectedContentLength > 0 { total = written + response.expectedContentLength }
            completionHandler(.allow)
        } catch {
            failure = error.localizedDescription
            completionHandler(.cancel)
        }
    }

    private var failure: String?

    func urlSession(_ session: URLSession, dataTask: URLSessionDataTask, didReceive data: Data) {
        do {
            try handle?.write(contentsOf: data)
            written += Int64(data.count)
            if written - received >= 1_000_000 { received = written }
        } catch {
            failure = "The download could not be written. \(error.localizedDescription)"
            dataTask.cancel()
        }
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, didCompleteWithError error: Error?) {
        try? handle?.close()
        handle = nil
        session.finishTasksAndInvalidate()
        received = partSize
        let status = (task.response as? HTTPURLResponse)?.statusCode
        if let failure {
            self.failure = nil
            state = .failed("The download stopped. \(failure) Choose Download to continue.")
        } else if error == nil || status == 416 {
            verify()
        } else if (error as? URLError)?.code == .cancelled {
            state = .idle  // paused; the .part file stays for resume
        } else {
            state = .failed("The download was interrupted. Choose Download to continue.")
        }
    }

    private func verify() {
        state = .verifying
        let part = partURL, final = fileURL
        Task.detached(priority: .utility) {
            let ok = Self.hash(of: part) == Self.sha256
            if ok { try? FileManager.default.moveItem(at: part, to: final) } else { try? FileManager.default.removeItem(at: part) }
            await MainActor.run {
                self.installed = FileManager.default.fileExists(atPath: final.path)
                self.received = 0
                self.state = self.installed ? .idle : .failed(Self.checksumMismatch)
            }
        }
    }

    static func hash(of url: URL) -> String? {
        guard let h = try? FileHandle(forReadingFrom: url) else { return nil }
        defer { try? h.close() }
        var sha = SHA256()
        while let chunk = try? h.read(upToCount: 1 << 20), !chunk.isEmpty { sha.update(data: chunk) }
        return sha.finalize().map { String(format: "%02x", $0) }.joined()
    }
}
