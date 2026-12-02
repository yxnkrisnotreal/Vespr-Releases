import XCTest
@testable import Yxrvis

final class ParserTests: XCTestCase {
    var items: [Entry] = []
    var now = Date()
    var parser: CommandParser!
    let cal = Calendar.current

    override func setUp() {
        items = []
        now = cal.date(from: DateComponents(year: 2026, month: 6, day: 15, hour: 10, minute: 0))!
        parser = CommandParser(now: { self.now }, items: { self.items }, add: { kind, text, due in
            self.items.append(Entry(kind: kind, text: text, created: self.now, due: due))
            return true
        })
    }

    private func at(day offset: Int, _ hour: Int, _ minute: Int = 0) -> Date {
        cal.date(byAdding: .day, value: offset, to: cal.date(bySettingHour: hour, minute: minute, second: 0, of: now)!)!
    }

    func testTask() {
        XCTAssertEqual(parser.run("Add a task to book the dentist"), "Task added.\nbook the dentist")
        XCTAssertEqual(items.map(\.kind), [.task])
        XCTAssertEqual(parser.run("todo: buy milk"), "Task added.\nbuy milk")
    }

    func testNoteWithWakeWord() {
        XCTAssertEqual(parser.run("Hey Yxrvis, please note: the parking spot is B12"), "Note saved.\nthe parking spot is B12")
        XCTAssertEqual(parser.run("Remember that Sam likes tea"), "Note saved.\nSam likes tea")
        XCTAssertEqual(items.map(\.kind), [.note, .note])
    }

    func testRelativeReminder() {
        let due = now.addingTimeInterval(20 * 60)
        XCTAssertEqual(parser.run("Remind me in 20 minutes to stretch"), "Reminder set for \(Fmt.when(due)).\nstretch")
        XCTAssertEqual(items.first?.due, due)
        XCTAssertEqual(Fmt.when(due), "Mon, Jun 15 · 10:20 AM")
    }

    func testTomorrowAtNine() {
        XCTAssertEqual(parser.run("Remind me tomorrow at 9 am to call Sam."), "Reminder set for Tue, Jun 16 · 9:00 AM.\ncall Sam")
        XCTAssertEqual(items.first?.due, at(day: 1, 9))
    }

    func testTimeAtEnd() {
        XCTAssertEqual(parser.run("Remind me to call Sam at 5:30pm"), "Reminder set for Mon, Jun 15 · 5:30 PM.\ncall Sam")
        XCTAssertEqual(parser.run("Set a reminder: stretch in 2 hours"), "Reminder set for Mon, Jun 15 · 12:00 PM.\nstretch")
        XCTAssertEqual(items.map(\.due), [at(day: 0, 17, 30), at(day: 0, 12)])
    }

    func testBareClockAlreadyPassedRollsToTomorrow() {
        XCTAssertEqual(parser.run("Remind me at 9 to stand up"), "Reminder set for Tue, Jun 16 · 9:00 AM.\nstand up")
        XCTAssertEqual(items.first?.due, at(day: 1, 9))
    }

    func testRejections() {
        let range = "Choose a time between one minute and one year from now."
        XCTAssertEqual(parser.run("Remind me in 0 minutes to blink"), range)
        XCTAssertEqual(parser.run("Remind me in 366 days to renew"), range)
        XCTAssertEqual(parser.run("Remind me today at 8am to wake"), "Choose a future time that exists on your local clock.")
        XCTAssertEqual(parser.run("Remind me at 25 to x"), CommandParser.reminderHelp)
        XCTAssertEqual(parser.run("Remind me sometime"), CommandParser.reminderHelp)
        XCTAssertTrue(items.isEmpty)
    }

    func testLists() {
        XCTAssertEqual(parser.run("Show my tasks"), "No open tasks yet.")
        XCTAssertEqual(parser.run("my notes?"), "No notes yet.")
        XCTAssertEqual(parser.run("list reminders"), "No reminders yet.")

        _ = parser.run("task first")
        now += 60
        _ = parser.run("task second")
        _ = parser.run("remind me in 2 hours to later")
        _ = parser.run("remind me in 5 min to sooner")
        XCTAssertEqual(parser.run("show me all tasks"), "• second\n• first")
        XCTAssertEqual(parser.run("My reminders"),
                       "• sooner  (Mon, Jun 15 · 10:06 AM)\n• later  (Mon, Jun 15 · 12:01 PM)")
        XCTAssertEqual(parser.run("Plan my day"),
                       "Here’s your day, Monday, June 15.\n\nOpen tasks\n• second\n• first\n\nUpcoming reminders\n• sooner  (Mon, Jun 15 · 10:06 AM)\n• later  (Mon, Jun 15 · 12:01 PM)")

        for i in 0..<11 { now += 1; _ = parser.run("task extra \(i)") }
        XCTAssertTrue(parser.run("show tasks")!.hasSuffix("\n+1 more in Tasks."))
    }

    func testClockAndDate() {
        XCTAssertEqual(parser.run("What time is it?"), "It’s 10:00 AM.")
        XCTAssertEqual(parser.run("what's today's date"), "Monday, June 15, 2026.")
    }

    func testOrdinaryChatIsNotACommand() {
        XCTAssertNil(parser.run("Write me a short poem about rain"))
        XCTAssertNil(parser.run("What is the capital of France?"))
        XCTAssertNil(parser.run("notes on the meeting were good"))
        XCTAssertTrue(items.isEmpty)
    }
}
