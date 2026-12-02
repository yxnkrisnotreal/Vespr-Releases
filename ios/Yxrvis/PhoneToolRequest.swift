import Foundation

/// A single proposed tool call from the model. The original user message
/// remains the authority for any argument that will be sent off-device.
enum PhoneToolRequest: Equatable {
    case weather(String)
    case apps
    case openApp(String)
    case shortcut(String)

    static func shouldRoute(_ input: String) -> Bool {
        guard input.utf8.count <= 800 else { return false }
        return input.range(
            of: #"\b(weather|forecast|rain|snow|temperature|sunny|apps?|shortcuts?|launch|open|windy|umbrella|maps|spotify|whatsapp|mail|messages)\b"#,
            options: [.regularExpression, .caseInsensitive]
        ) != nil
    }

    static func isNearbyUmbrellaQuestion(_ input: String) -> Bool {
        input.range(
            of: #"\A(?:do i need|should i (?:bring|take|carry|pack)) an umbrella(?: (?:today|tomorrow|tonight|now))?[?.!]?\z"#,
            options: [.regularExpression, .caseInsensitive]
        ) != nil
    }

    static func prompt(_ input: String) -> [ChatTurn] {
        let names = PhoneApp.supported.map(\.name).joined(separator: ", ")
        let system = """
        Classify the user's request. Return exactly one JSON object, without code fences or explanations.
        {"tool":"weather","argument":"CITY"} for live weather. Copy the city from the user, or use "" if absent.
        {"tool":"apps"} to list which supported apps can open on this iPhone.
        {"tool":"open","argument":"APP"} to open a supported app. Supported names: \(names).
        {"tool":"shortcut","argument":"NAME"} to run an explicitly named Apple Shortcut. Copy its exact name.
        {"tool":"none"} for everything else, including general questions about apps or weather.
        Examples:
        Is it going to rain in Phoenix tomorrow? -> {"tool":"weather","argument":"Phoenix"}
        Will I need an umbrella today? -> {"tool":"weather","argument":""}
        What is the forecast near me? -> {"tool":"weather","argument":""}
        Which apps can you launch? -> {"tool":"apps"}
        Could you bring up Maps? -> {"tool":"open","argument":"Maps"}
        Please run my Drive Home shortcut -> {"tool":"shortcut","argument":"Drive Home"}
        Why does snow form? -> {"tool":"none"}
        """
        return [ChatTurn(role: "system", content: system),
                ChatTurn(role: "user", content: input.replacingOccurrences(of: "<|", with: "< |"))]
    }

    static func parse(_ output: String, userInput: String) -> Self? {
        struct Call: Decodable {
            let tool: String
            let argument: String?
        }
        guard output.utf8.count <= 700,
              let call = try? JSONDecoder().decode(Call.self, from: Data(output.utf8)) else { return nil }
        let argument = call.argument?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        // Don't send invented places or workspace text to the forecast service.
        func isQuotedByUser(_ text: String) -> Bool {
            userInput.range(of: text, options: [.caseInsensitive, .diacriticInsensitive]) != nil
        }
        switch call.tool {
        case "weather":
            if ["", "here", "near me", "my location", "current location"].contains(argument.lowercased()) {
                return .weather("")
            }
            guard (2...120).contains(argument.count), isQuotedByUser(argument),
                  argument.range(of: #"\A[\p{L}\p{M}\p{N} ,.'’()\-]+\z"#, options: .regularExpression) != nil else { return nil }
            return .weather(argument)
        case "apps":
            return argument.isEmpty ? .apps : nil
        case "open":
            guard !argument.isEmpty, isQuotedByUser(argument),
                  let app = PhoneApp.supported.first(where: { $0.name.caseInsensitiveCompare(argument) == .orderedSame }) else { return nil }
            return .openApp(app.name)
        case "shortcut":
            guard PhoneApp.shortcut(argument) != nil, isQuotedByUser(argument) else { return nil }
            return .shortcut(argument)
        default:
            return nil
        }
    }
}
