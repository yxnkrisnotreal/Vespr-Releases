import Foundation

/// Port of the Windows app's command parser. Patterns are kept character-for-character.
struct CommandParser {
    var now: () -> Date = Date.init
    var calendar = Calendar.current
    var items: () -> [Entry]
    /// Returns false when the entry could not be saved.
    var add: (Kind, String, Date?) -> Bool

    static let relative = #"in\s+(?<n>\d{1,6})\s*(?<unit>minutes?|mins?|hours?|hrs?|days?)"#
    static let atClock = #"(?:(?<day>today|tomorrow)\s+)?at\s+(?<clock>\d{1,2}(?::\d{2})?\s*(?:am|pm)?)"#
    static let reminderHelp = "Try “Remind me in 20 minutes to stretch” or “Remind me tomorrow at 9 am to call Sam.”"
    static let help = "You can say or type:\n• Add a task to book the dentist\n• Note: the parking spot is B12\n• Remind me in 20 minutes to stretch\n• Show my tasks\n• Plan my day\n\nWith Local AI installed, you can also ask me to draft, summarize, or brainstorm."
    static let saveFailed = "I couldn’t save that. Nothing was changed."

    /// Returns nil when the text is not a command.
    func run(_ raw: String) -> String? {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        let s = Self.regex(#"^(?:(?:hey\s+)?(?:vespr|vesper|yxrvis|yarvis)[, ]+)?(?:please\s+)?"#)
            .stringByReplacingMatches(in: trimmed, range: NSRange(trimmed.startIndex..., in: trimmed), withTemplate: "")
        let q = Self.trimEnd(s, "?.!").trimmingCharacters(in: .whitespacesAndNewlines)

        if Self.match(#"^(?:what(?:'s| is) (?:my |on my )?(?:agenda|schedule)(?: today| for today)?|(?:plan|show|summarize) my day|daily (?:brief|briefing)|my day)$"#, q) != nil {
            return items().brief(now: now())
        }
        if Self.match(#"^(?:help|what can you do|show commands)$"#, q) != nil { return Self.help }
        if Self.match(#"^(?:what time is it|(?:what(?:'s| is) )?the (?:current )?time|time)$"#, q) != nil {
            return "It’s " + Fmt.string(now(), "h:mm a") + "."
        }
        if Self.match(#"^(?:what(?:'s| is) (?:today's|the) date|what day is it|today's date|date)$"#, q) != nil {
            return Fmt.fullDate(now()) + "."
        }
        if let list = Self.match(#"^(?:(?:show|list|read)(?: me)?\s+(?:(?:my|all|the)\s+)?|my\s+)(?<kind>tasks|notes|reminders)$"#, q) {
            let kind = Kind.allCases.first { $0.plural.lowercased() == list["kind"].lowercased() }!
            return items().list(kind, limit: 12)
        }
        if let task = Self.match(#"^(?:(?:add|create|save)\s+(?:a\s+)?(?:task|todo|to-do)(?:\s+to)?|task|todo)\s*(?::\s*|\s+)(?<body>.+)$"#, s) {
            return save(.task, task["body"], "Task added.")
        }
        if let note = Self.match(#"^(?:note|(?:add|save|take|make|write)(?:\s+a)?\s+note(?:\s+that)?|remember\s+that)\s*(?::\s*|\s+)(?<body>.+)$"#, s) {
            return save(.note, note["body"], "Note saved.")
        }
        guard let reminder = Self.match(#"^(?:remind me|set (?:a )?reminder)\b[\s:]*([\s\S]*)$"#, s) else { return nil }

        let body = Self.trimEnd(reminder[1].trimmingCharacters(in: .whitespacesAndNewlines), ".?")
        let time = "(?:" + Self.relative + "|" + Self.atClock + ")"
        guard let m = Self.match("^" + time + #"\s+(?:to\s+|that\s+)?(?<body>.+)$"#, body)
                ?? Self.match(#"^(?:to\s+)?(?<body>.+?)\s+"# + time + "$", body) else { return Self.reminderHelp }

        let current = now()
        let due: Date
        if !m["n"].isEmpty {
            let unit = m["unit"].lowercased()
            let minutes = Int(m["n"])! * (unit.hasPrefix("d") ? 1440 : unit.hasPrefix("h") ? 60 : 1)
            if minutes == 0 || minutes > 525_600 { return "Choose a time between one minute and one year from now." }
            due = current.addingTimeInterval(Double(minutes) * 60)
        } else {
            // Accepts what .NET's "H", "H:mm", "htt", "h:mmtt" accept.
            let clock = m["clock"].lowercased().filter { !$0.isWhitespace }
            guard let c = Self.match(#"^(\d{1,2})(?::(\d{2}))?(am|pm)?$"#, clock) else { return Self.reminderHelp }
            var hour = Int(c[1])!
            let minute = Int(c[2]) ?? 0
            if c[3].isEmpty {
                guard hour <= 23 else { return Self.reminderHelp }
            } else {
                guard hour <= 12 else { return Self.reminderHelp }
                if c[3] == "am" { if hour == 12 { hour = 0 } } else if hour != 12 { hour += 12 }
            }
            guard minute <= 59 else { return Self.reminderHelp }

            var parts = calendar.dateComponents([.year, .month, .day], from: current)
            parts.hour = hour
            parts.minute = minute
            let day = m["day"].lowercased()
            if day == "tomorrow" || (day.isEmpty && (calendar.date(from: parts) ?? current) <= current) {
                parts.day! += 1
            }
            // A time inside a DST gap comes back shifted, so the hour or minute no longer matches.
            guard let date = calendar.date(from: parts), date > current,
                  calendar.component(.hour, from: date) == hour,
                  calendar.component(.minute, from: date) == minute else {
                return "Choose a future time that exists on your local clock."
            }
            due = date
        }
        let content = m["body"].trimmingCharacters(in: .whitespacesAndNewlines)
        guard add(.reminder, content, due) else { return Self.saveFailed }
        return "Reminder set for " + Fmt.when(due) + ".\n" + content
    }

    private func save(_ kind: Kind, _ body: String, _ confirmation: String) -> String {
        let text = body.trimmingCharacters(in: .whitespacesAndNewlines)
        return add(kind, text, nil) ? confirmation + "\n" + text : Self.saveFailed
    }

    // MARK: Regex helpers (.NET flags IgnoreCase | Singleline)

    struct Match {
        let result: NSTextCheckingResult
        let source: NSString
        subscript(name: String) -> String { text(result.range(withName: name)) }
        subscript(index: Int) -> String { text(result.range(at: index)) }
        private func text(_ r: NSRange) -> String { r.location == NSNotFound ? "" : source.substring(with: r) }
    }

    private static func regex(_ pattern: String) -> NSRegularExpression {
        try! NSRegularExpression(pattern: pattern, options: [.caseInsensitive, .dotMatchesLineSeparators])
    }

    private static func match(_ pattern: String, _ text: String) -> Match? {
        let ns = text as NSString
        return regex(pattern).firstMatch(in: text, range: NSRange(location: 0, length: ns.length))
            .map { Match(result: $0, source: ns) }
    }

    private static func trimEnd(_ text: String, _ characters: String) -> String {
        var t = Substring(text)
        while let last = t.last, characters.contains(last) { t.removeLast() }
        return String(t)
    }
}
