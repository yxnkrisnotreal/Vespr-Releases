import XCTest
@testable import Yxrvis

final class LocationWeatherTests: XCTestCase {
    func testRequestsWithoutCityUseNearbyWeather() {
        XCTAssertEqual(PhoneCommand("Weather near me"), .weather(""))
        XCTAssertEqual(PhoneCommand("Weather in Tucson"), .weather("Tucson"))
        XCTAssertTrue(PhoneToolRequest.isNearbyUmbrellaQuestion("Do I need an umbrella?"))
        XCTAssertTrue(PhoneToolRequest.isNearbyUmbrellaQuestion("Should I bring an umbrella tomorrow?"))
        XCTAssertFalse(PhoneToolRequest.isNearbyUmbrellaQuestion("Do I need an umbrella in Tucson?"))
        XCTAssertEqual(PhoneToolRequest.parse(#"{"tool":"weather","argument":"here"}"#,
                                              userInput: "Will it rain here?"), .weather(""))
    }

    func testForecastCoordinatesAreRoundedBeforeNetworkUse() {
        let coordinates = WeatherCoordinates(latitude: 33.4484, longitude: -112.0740)
        XCTAssertEqual(coordinates.latitude, 33.4)
        XCTAssertEqual(coordinates.longitude, -112.1)
    }
}
