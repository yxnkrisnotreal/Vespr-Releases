@preconcurrency import CoreLocation
import Foundation

struct WeatherCoordinates: Equatable {
    let latitude: Double
    let longitude: Double

    init(latitude: Double, longitude: Double) {
        // Round before handing coordinates to the network client, even if
        // the user changes this app's accuracy setting to Precise.
        self.latitude = (latitude * 10).rounded() / 10
        self.longitude = (longitude * 10).rounded() / 10
    }
}

@MainActor
final class WeatherLocation: NSObject, @preconcurrency CLLocationManagerDelegate {
    enum Failure: LocalizedError {
        case permission, unavailable

        var errorDescription: String? {
            switch self {
            case .permission:
                "Allow location access for Vespr in Settings, or say Weather in followed by a city."
            case .unavailable:
                "I couldn’t get your current location. Try again, or say Weather in followed by a city."
            }
        }
    }

    private let manager = CLLocationManager()
    private var waiting: CheckedContinuation<WeatherCoordinates, Error>?
    private var permissionRequested = false
    private var fixRequested = false
    private var timeout: Task<Void, Never>?

    override init() {
        super.init()
        manager.desiredAccuracy = kCLLocationAccuracyReduced
        manager.delegate = self
    }

    func current() async throws -> WeatherCoordinates {
        try await withTaskCancellationHandler {
            try Task.checkCancellation()
            return try await withCheckedThrowingContinuation { continuation in
                waiting = continuation
                advance()
            }
        } onCancel: {
            Task { @MainActor in self.finish(.failure(CancellationError())) }
        }
    }

    func locationManagerDidChangeAuthorization(_ manager: CLLocationManager) {
        advance()
    }

    func locationManager(_ manager: CLLocationManager, didUpdateLocations locations: [CLLocation]) {
        guard let location = locations.last, location.horizontalAccuracy >= 0,
              CLLocationCoordinate2DIsValid(location.coordinate) else {
            finish(.failure(Failure.unavailable))
            return
        }
        finish(.success(WeatherCoordinates(latitude: location.coordinate.latitude,
                                           longitude: location.coordinate.longitude)))
    }

    func locationManager(_ manager: CLLocationManager, didFailWithError error: Error) {
        let failure: Failure = (error as? CLError)?.code == .denied ? .permission : .unavailable
        finish(.failure(failure))
    }

    private func advance() {
        guard waiting != nil else { return }
        switch manager.authorizationStatus {
        case .notDetermined:
            guard !permissionRequested else { return }
            permissionRequested = true
            manager.requestWhenInUseAuthorization()
        case .authorizedWhenInUse, .authorizedAlways:
            guard !fixRequested else { return }
            fixRequested = true
            timeout = Task { [weak self] in
                do { try await Task.sleep(for: .seconds(20)) } catch { return }
                self?.finish(.failure(Failure.unavailable))
            }
            manager.requestLocation()
        case .denied, .restricted:
            finish(.failure(Failure.permission))
        @unknown default:
            finish(.failure(Failure.unavailable))
        }
    }

    private func finish(_ result: Result<WeatherCoordinates, Error>) {
        guard let waiting else { return }
        self.waiting = nil
        timeout?.cancel()
        timeout = nil
        manager.stopUpdatingLocation()
        waiting.resume(with: result)
    }
}
