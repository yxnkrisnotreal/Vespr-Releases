import XCTest
@testable import Yxrvis

final class WifiRoundTripTests: XCTestCase {
    @MainActor func testPhysicalPeerRoundTrip() async throws {
        let resource = Bundle(for: Self.self).url(forResource: "wifi-test-invite", withExtension: "txt")
        guard let invitation = resource else { throw XCTSkip("Requires a temporary invitation from the Windows test peer.") }
        let client = WifiSyncClient(account: "physical-device-test")
        let store = Store(url: FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString))
        let kinds: [Kind] = [.task, .note, .reminder]
        XCTAssertTrue(store.update { workspace in
            workspace.chats = [ChatExchange(id: UUID().uuidString.replacingOccurrences(of: "-", with: "").lowercased(),
                thread: UUID().uuidString.replacingOccurrences(of: "-", with: "").lowercased(),
                created: Int64(Date().timeIntervalSince1970 * 1000), question: "iPhone test question", answer: "iPhone test answer")]
            for kind in kinds {
                workspace.items.append(Entry(kind: kind, text: "iPhone test " + kind.rawValue, created: Date(),
                                             due: kind == .reminder ? Date().addingTimeInterval(86400) : nil))
            }
        })
        await client.pair(try String(contentsOf: invitation, encoding: .utf8))
        XCTAssertTrue(client.status.hasPrefix("Paired"), client.status)
        let resumed = WifiSyncClient(account: "physical-device-test")
        await resumed.sync(store)
        for kind in kinds {
            XCTAssertTrue(store.workspace.items.contains { $0.kind == kind && $0.text == "PC test " + kind.rawValue }, resumed.status)
        }
        XCTAssertTrue(store.workspace.chats?.contains { $0.question == "PC test question" && $0.answer == "PC test answer" } == true, resumed.status)
        for entry in store.workspace.items where entry.kind == .reminder { ReminderNotifications.shared.cancel(entry.id) }
    }
}
