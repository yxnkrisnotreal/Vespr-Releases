import Foundation
import Observation

enum Kind: String, Codable, CaseIterable {
    case task = "Task", note = "Note", reminder = "Reminder"
    var plural: String { rawValue + "s" }
}

struct Entry: Codable, Identifiable, Equatable {
    var id = UUID().uuidString
    var kind: Kind
    var text: String
    var done = false
    var created: Date
    var due: Date?

    enum CodingKeys: String, CodingKey {
        case id = "Id", kind = "Kind", text = "Text", done = "Done", created = "Created", due = "Due"
    }
}

struct Workspace: Codable {
    var items: [Entry] = []
    var readAloud = false
    var chats: [ChatExchange]?
    var syncDevice: String?
    var syncRows: [SyncRow]?

    enum CodingKeys: String, CodingKey { case items = "Items", readAloud = "ReadAloud", syncDevice, syncRows, chats }
}

enum Fmt {
    /// Fixed English formats, matching the Windows app's "h:mm tt" style output.
    static func string(_ date: Date, _ format: String) -> String {
        let f = DateFormatter()
        f.locale = Locale(identifier: "en_US_POSIX")
        f.dateFormat = format
        return f.string(from: date)
    }
    static func when(_ date: Date) -> String { string(date, "EEE, MMM d · h:mm a") }
    static func fullDate(_ date: Date) -> String { string(date, "EEEE, MMMM d, yyyy") }
}

extension [Entry] {
    func list(_ kind: Kind, limit: Int) -> String {
        let open = filter { $0.kind == kind && !$0.done }.sorted {
            kind == .reminder ? ($0.due ?? .distantFuture) < ($1.due ?? .distantFuture) : $0.created > $1.created
        }
        if open.isEmpty {
            return kind == .task ? "No open tasks yet." : "No \(kind.plural.lowercased()) yet."
        }
        var lines = open.prefix(limit).map { e in
            "• " + e.text + (kind == .reminder && e.due != nil ? "  (\(Fmt.when(e.due!)))" : "")
        }
        if open.count > limit { lines.append("+\(open.count - limit) more in \(kind.plural).") }
        return lines.joined(separator: "\n")
    }

    func brief(now: Date) -> String {
        "Here’s your day, \(Fmt.string(now, "EEEE, MMMM d")).\n\nOpen tasks\n" + list(.task, limit: 5)
            + "\n\nUpcoming reminders\n" + list(.reminder, limit: 4)
    }
}

@Observable final class Store {
    private(set) var workspace = Workspace()
    /// Set when workspace.json exists but cannot be read; all writes are refused so the file is never overwritten.
    private(set) var loadError: String?
    var saveError: String?
    private let url: URL

    static let supportDirectory = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]

    init(url: URL = Store.supportDirectory.appendingPathComponent("workspace.json")) {
        self.url = url
        guard FileManager.default.fileExists(atPath: url.path) else { return }
        do {
            workspace = try Self.decoder.decode(Workspace.self, from: Data(contentsOf: url))
        } catch {
            loadError = "Your saved workspace could not be read, so nothing will be changed or saved. (\(error.localizedDescription))"
        }
    }

    /// Writes the whole file atomically, and only then publishes the new state.
    @discardableResult func update(_ change: (inout Workspace) -> Void) -> Bool {
        guard loadError == nil else { return false }
        var copy = workspace
        change(&copy)
        do {
            try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
            try Self.encoder.encode(copy).write(to: url, options: .atomic)
            workspace = copy
            return true
        } catch {
            saveError = "That change could not be saved. \(error.localizedDescription)"
            return false
        }
    }

    // ISO 8601 with fractional seconds, so "newest first" survives a reload.
    private static let iso: ISO8601DateFormatter = {
        let f = ISO8601DateFormatter()
        f.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        return f
    }()
    private static let encoder: JSONEncoder = {
        let e = JSONEncoder()
        e.outputFormatting = [.prettyPrinted]
        e.dateEncodingStrategy = .custom { date, enc in
            var c = enc.singleValueContainer()
            try c.encode(iso.string(from: date))
        }
        return e
    }()
    private static let decoder: JSONDecoder = {
        let d = JSONDecoder()
        d.dateDecodingStrategy = .custom { dec in
            let s = try dec.singleValueContainer().decode(String.self)
            if let date = iso.date(from: s) ?? ISO8601DateFormatter().date(from: s) { return date }
            throw DecodingError.dataCorrupted(.init(codingPath: dec.codingPath, debugDescription: "Bad date \(s)"))
        }
        return d
    }()
}

struct SyncRow: Codable, Equatable {
    var id: String
    var revision: Int64
    var writer: String
    var kind: Kind?
    var text: String?
    var done = false
    var created: Int64 = 0
    var due: Int64 = 0

    func sameContent(as other: Self) -> Bool {
        kind == other.kind && text == other.text && done == other.done && created == other.created && due == other.due
    }
}

struct ChatExchange: Codable, Equatable, Identifiable {
    var id: String
    var thread: String
    var created: Int64
    var question: String
    var answer: String
    static func recent(_ records: [Self]) -> [Self] {
        Array(records.sorted { ($0.created, $0.id) < ($1.created, $1.id) }.suffix(100))
    }
}

private struct SyncFile: Codable {
    var chats: [ChatExchange]? = nil
    var version: Int
    var rows: [SyncRow]
}

extension Store {
    private func syncKey(_ id: String) throws -> String {
        let key = id.replacingOccurrences(of: "-", with: "").lowercased()
        guard key.utf8.count == 32, key.utf8.allSatisfy({ (48...57).contains($0) || (97...102).contains($0) }) else {
            throw CocoaError(.fileReadCorruptFile)
        }
        return key
    }

    func sync(in folder: URL) throws {
        guard loadError == nil else { throw CocoaError(.fileReadCorruptFile) }
        let fm = FileManager.default
        var snapshots: [Data] = []
        let files = try fm.contentsOfDirectory(at: folder, includingPropertiesForKeys: [.fileSizeKey, .ubiquitousItemDownloadingStatusKey])
        for url in files {
            let name = url.lastPathComponent
            if name.hasPrefix(".vesper-sync-") && name.hasSuffix(".json.icloud") {
                let actual = folder.appendingPathComponent(String(name.dropFirst().dropLast(7)))
                try fm.startDownloadingUbiquitousItem(at: actual)
                throw CocoaError(.ubiquitousFileUnavailable)
            }
            guard name.hasPrefix("vesper-sync-"), url.pathExtension == "json" else { continue }
            let info = try url.resourceValues(forKeys: [.fileSizeKey, .ubiquitousItemDownloadingStatusKey])
            if info.ubiquitousItemDownloadingStatus == .notDownloaded {
                try fm.startDownloadingUbiquitousItem(at: url)
                throw CocoaError(.ubiquitousFileUnavailable)
            }
            guard (info.fileSize ?? 0) <= 16 * 1024 * 1024 else { throw CocoaError(.fileReadTooLarge) }
            snapshots.append(try Data(contentsOf: url))
        }
        let data = try merge(snapshots, paired: false)
        guard let device = workspace.syncDevice else { throw CocoaError(.fileWriteUnknown) }
        try data.write(to: folder.appendingPathComponent("vesper-sync-\(device).json"), options: .atomic)
    }

    func merge(_ snapshots: [Data], paired: Bool = true) throws -> Data {
        guard loadError == nil else { throw CocoaError(.fileReadCorruptFile) }
        let device = try syncKey(workspace.syncDevice ?? UUID().uuidString)
        var rows: [String: SyncRow] = [:]
        for row in workspace.syncRows ?? [] { rows[row.id] = row }
        var entries: [String: Entry] = [:]
        for entry in workspace.items { entries[try syncKey(entry.id)] = entry }
        func millis(_ date: Date?) -> Int64 { date.map { Int64(($0.timeIntervalSince1970 * 1000).rounded()) } ?? 0 }
        for key in Set(entries.keys).union(rows.keys) {
            let item = entries[key]
            var row = SyncRow(id: key, revision: 1, writer: device, kind: item?.kind, text: item?.text,
                              done: item?.done ?? false, created: millis(item?.created), due: millis(item?.due))
            if let old = rows[key] {
                if row.sameContent(as: old) { continue }
                guard old.revision < Int64.max - 1 else { throw CocoaError(.fileReadCorruptFile) }
                row.revision = old.revision + 1
            }
            rows[key] = row
        }
        var chats: [String: ChatExchange] = [:]
        for chat in workspace.chats ?? [] { chats[chat.id] = chat }
        for snapshot in snapshots {
            guard snapshot.count <= 16 * 1024 * 1024 else { throw CocoaError(.fileReadTooLarge) }
            let file = try JSONDecoder().decode(SyncFile.self, from: snapshot)
            guard file.version == 1 else { throw CocoaError(.fileReadCorruptFile) }
            if paired {
                for chat in file.chats ?? [] {
                    guard try syncKey(chat.id) == chat.id, try syncKey(chat.thread) == chat.thread,
                          chat.created > 0, !chat.question.isEmpty, !chat.answer.isEmpty else { throw CocoaError(.fileReadCorruptFile) }
                    if chats[chat.id] == nil { chats[chat.id] = chat }
                }
            }
            for row in file.rows {
                guard try syncKey(row.id) == row.id, try syncKey(row.writer) == row.writer,
                      row.revision > 0, row.revision < Int64.max,
                      (0...253402300799999).contains(row.created), (0...253402300799999).contains(row.due),
                      row.kind == nil || (row.text != nil && row.created > 0 && (row.kind != .reminder || row.due > 0))
                else { throw CocoaError(.fileReadCorruptFile) }
                if let old = rows[row.id], (old.revision, old.writer) >= (row.revision, row.writer) { continue }
                rows[row.id] = row
            }
        }
        let merged = rows.values.sorted { $0.id < $1.id }
        let items = merged.compactMap { row -> Entry? in
            guard let kind = row.kind, let text = row.text else { return nil }
            return Entry(id: entries[row.id]?.id ?? row.id, kind: kind, text: text, done: row.done,
                         created: Date(timeIntervalSince1970: Double(row.created) / 1000),
                         due: row.due == 0 ? nil : Date(timeIntervalSince1970: Double(row.due) / 1000))
        }.sorted { $0.created < $1.created }
        let recent = ChatExchange.recent(Array(chats.values))
        let data = try JSONEncoder().encode(SyncFile(chats: paired ? recent : nil, version: 1, rows: merged))
        guard data.count <= 16 * 1024 * 1024 else { throw CocoaError(.fileReadTooLarge) }
        if workspace.syncDevice == device && workspace.syncRows == merged && workspace.items == items && (workspace.chats ?? []) == recent { return data }
        guard update({ $0.chats = recent; $0.syncDevice = device; $0.syncRows = merged; $0.items = items }) else { throw CocoaError(.fileWriteUnknown) }
        return data
    }
}
