import SwiftUI
import UIKit

enum PhoneCommand: Equatable {
    case weather(String)
    case open(String)
    case shortcut(String)
    case apps

    init?(_ message: String) {
        var input = message.trimmingCharacters(in: .whitespacesAndNewlines)
        if input.last == "?" { input.removeLast() }
        let lower = input.lowercased()
        if lower == "apps" || lower == "show apps" { self = .apps; return }
        if ["weather", "forecast", "weather here", "local weather", "weather near me"].contains(lower) { self = .weather(""); return }
        for prefix in ["what’s the weather in ", "what's the weather in ", "weather in ", "forecast for "] {
            if lower.hasPrefix(prefix) {
                self = .weather(String(input.dropFirst(prefix.count)).trimmingCharacters(in: .whitespaces))
                return
            }
        }
        for prefix in ["open ", "run shortcut "] where lower.hasPrefix(prefix) {
            let name = String(input.dropFirst(prefix.count)).trimmingCharacters(in: .whitespaces)
            guard !name.isEmpty else { return nil }
            self = prefix == "open " ? .open(name) : .shortcut(name)
            return
        }
        return nil
    }
}

struct PhoneApp: Identifiable {
    let name: String
    let scheme: String
    let icon: String
    var id: String { scheme }
    var url: URL { URL(string: scheme == "sms" || scheme == "mailto" ? "\(scheme):" : "\(scheme)://")! }

    static let supported: [Self] = [
        .init(name: "Maps", scheme: "maps", icon: "map"),
        .init(name: "Messages", scheme: "sms", icon: "message"),
        .init(name: "Mail", scheme: "mailto", icon: "envelope"),
        .init(name: "Shortcuts", scheme: "shortcuts", icon: "square.stack"),
        .init(name: "Spotify", scheme: "spotify", icon: "music.note"),
        .init(name: "WhatsApp", scheme: "whatsapp", icon: "bubble.left.and.bubble.right")
    ]

    static func shortcut(_ name: String) -> URL? {
        guard !name.isEmpty, name.count <= 160 else { return nil }
        var components = URLComponents()
        components.scheme = "shortcuts"
        components.host = "run-shortcut"
        // Encode '+' too. Some query decoders interpret it as a space.
        let allowed = CharacterSet.alphanumerics.union(CharacterSet(charactersIn: "-._~"))
        guard let encoded = name.addingPercentEncoding(withAllowedCharacters: allowed) else { return nil }
        components.percentEncodedQuery = "name=" + encoded
        return components.url
    }
}

struct CityWeather {
    static let attributionURL = URL(string: "https://open-meteo.com/")!

    private struct Search: Decodable {
        let results: [Place]?
    }

    private struct Place: Decodable {
        let name: String
        let latitude: Double
        let longitude: Double
        let admin1: String?
        let country: String?

        var label: String { [name, admin1, country].compactMap { $0 }.joined(separator: ", ") }
    }

    private struct Forecast: Decodable {
        struct Current: Decodable {
            let time: String
            let temperature_2m: Double
            let apparent_temperature: Double
            let weather_code: Int
        }
        struct Daily: Decodable {
            let time: [String]
            let weather_code: [Int?]
            let temperature_2m_max: [Double?]
            let temperature_2m_min: [Double?]
            let precipitation_probability_max: [Int?]
        }
        struct Hourly: Decodable {
            let time: [String]
            let precipitation_probability: [Int?]
        }
        let current: Current
        let daily: Daily
        let hourly: Hourly?
    }

    enum Failure: LocalizedError {
        case noCity, unavailable
        var errorDescription: String? {
            switch self {
            case .noCity: "I couldn’t find that city. Try its full name or add the state or country."
            case .unavailable: "Weather is unavailable right now. Check your connection and try again."
            }
        }
    }

    static func report(for city: String) async throws -> String {
        let parts = city.split(separator: ",").map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }
        guard let name = parts.first, (2...120).contains(city.count) else { throw Failure.noCity }
        let session = URLSession(configuration: .ephemeral)
        defer { session.finishTasksAndInvalidate() }
        let search: Search = try await load("geocoding-api.open-meteo.com", "/v1/search",
                                           ["name": name, "count": "20", "language": "en"], using: session)
        let qualifiers = parts.dropFirst()
        let key: (String) -> String = { $0.folding(options: [.caseInsensitive, .diacriticInsensitive], locale: Locale(identifier: "en_US")) }
        let place = search.results?.first { result in
            let region = key([result.admin1, result.country].compactMap { $0 }.joined(separator: ", "))
            return qualifiers.allSatisfy { region.contains(key($0)) }
        }
        guard let place else { throw Failure.noCity }
        return try await report(latitude: place.latitude, longitude: place.longitude, label: place.label, using: session)
    }

    static func report(near coordinates: WeatherCoordinates) async throws -> String {
        let session = URLSession(configuration: .ephemeral)
        defer { session.finishTasksAndInvalidate() }
        return try await report(latitude: coordinates.latitude, longitude: coordinates.longitude,
                                label: "Near you · approximate location", using: session)
    }

    private static func report(latitude: Double, longitude: Double, label: String, using session: URLSession) async throws -> String {
        let fahrenheit = Locale.current.measurementSystem == .us
        let forecast: Forecast = try await load("api.open-meteo.com", "/v1/forecast", [
            "latitude": String(latitude), "longitude": String(longitude),
            "current": "temperature_2m,apparent_temperature,weather_code",
            "daily": "weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max",
            "hourly": "precipitation_probability",
            "forecast_days": "3", "timezone": "auto",
            "temperature_unit": fahrenheit ? "fahrenheit" : "celsius"
        ], using: session)

        let unit = fahrenheit ? "°F" : "°C"
        func temperature(_ value: Double) -> String {
            value.formatted(.number.precision(.fractionLength(0))) + unit
        }
        let now = forecast.current
        var lines = [label, "\(condition(now.weather_code)) · \(temperature(now.temperature_2m)) · Feels like \(temperature(now.apparent_temperature))"]
        if let hourly = forecast.hourly {
            let nextSix = zip(hourly.time, hourly.precipitation_probability)
                .drop(while: { $0.0 < now.time }).prefix(6)
            if let chance = nextSix.compactMap({ $0.1 }).max() {
                lines.append("Next six hours · up to \(chance)% chance of precipitation")
            }
        }
        let daily = forecast.daily
        for (index, date) in daily.time.prefix(3).enumerated() {
            guard daily.weather_code.indices.contains(index),
                  daily.temperature_2m_max.indices.contains(index),
                  daily.temperature_2m_min.indices.contains(index),
                  let code = daily.weather_code[index],
                  let high = daily.temperature_2m_max[index], let low = daily.temperature_2m_min[index] else { continue }
            let day = index == 0 ? "Today" : index == 1 ? "Tomorrow" : date
            var line = "\(day) · \(condition(code)) · \(temperature(high)) / \(temperature(low))"
            if daily.precipitation_probability_max.indices.contains(index), let chance = daily.precipitation_probability_max[index] {
                line += " · \(chance)% precipitation"
            }
            lines.append(line)
        }
        return lines.joined(separator: "\n")
    }

    private static func load<T: Decodable>(_ host: String, _ path: String, _ values: [String: String], using session: URLSession) async throws -> T {
        var components = URLComponents()
        components.scheme = "https"
        components.host = host
        components.path = path
        components.queryItems = values.sorted { $0.key < $1.key }.map { URLQueryItem(name: $0.key, value: $0.value) }
        guard let url = components.url else { throw Failure.unavailable }
        let (data, response) = try await session.data(for: URLRequest(url: url, timeoutInterval: 12))
        guard (response as? HTTPURLResponse)?.statusCode == 200 else { throw Failure.unavailable }
        return try JSONDecoder().decode(T.self, from: data)
    }

    private static func condition(_ code: Int) -> String {
        switch code {
        case 0: "Clear"
        case 1, 2: "Partly cloudy"
        case 3: "Overcast"
        case 45, 48: "Fog"
        case 51...57: "Drizzle"
        case 61...67, 80...82: "Rain"
        case 71...77, 85, 86: "Snow"
        case 95...99: "Thunderstorms"
        default: "Conditions unavailable"
        }
    }
}

struct PhoneAppsView: View {
    @Environment(\.dismiss) private var dismiss
    @Environment(\.openURL) private var openURL
    @State private var installed: [PhoneApp] = []
    @State private var failed = false

    var body: some View {
        NavigationStack {
            List {
                Section("Available on this iPhone") {
                    if installed.isEmpty { Text("No supported app handlers found.").foregroundStyle(.secondary) }
                    ForEach(installed) { app in
                        Button { openURL(app.url) { accepted in failed = !accepted } } label: {
                            Label(app.name, systemImage: app.icon)
                        }
                    }
                }
                Section("Shortcuts") {
                    Text("Create an Open App action or another workflow in Apple Shortcuts. Then type “Run shortcut” followed by its name in Vespr.")
                    Button("Open Shortcuts") {
                        if let url = URL(string: "shortcuts://") { openURL(url) { accepted in failed = !accepted } }
                    }
                }
            }
            .navigationTitle("Phone Apps")
            .toolbar { DashboardButton() }
            .onAppear { installed = PhoneApp.supported.filter { UIApplication.shared.canOpenURL($0.url) } }
            .alert("Couldn’t open this app", isPresented: $failed) { Button("OK") {} }
        }
    }
}
