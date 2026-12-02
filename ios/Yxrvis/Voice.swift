import AVFoundation
import Observation
import Speech
import UserNotifications

/// One spoken utterance, handed back as text for review. Never sends anything itself.
@Observable final class Dictation {
    private(set) var listening = false
    var error: String?

    private let recognizer = SFSpeechRecognizer(locale: Locale(identifier: "en-US"))
    private let audio = AVAudioEngine()
    private var request: SFSpeechAudioBufferRecognitionRequest?
    private var task: SFSpeechRecognitionTask?
    private var silence: Task<Void, Never>?
    private var heard = ""
    private var deliver: ((String) -> Void)?

    func toggle(onText: @escaping (String) -> Void) {
        if listening { finish(); return }
        Task { @MainActor in
            let speech = await withCheckedContinuation { c in SFSpeechRecognizer.requestAuthorization { c.resume(returning: $0) } }
            guard speech == .authorized, await AVAudioApplication.requestRecordPermission() else {
                error = "Allow Microphone and Speech Recognition for Vespr in Settings to dictate."
                return
            }
            guard let recognizer, recognizer.isAvailable else {
                error = "Speech recognition is not available right now."
                return
            }
            do {
                let session = AVAudioSession.sharedInstance()
                try session.setCategory(.record, mode: .measurement, options: .duckOthers)
                try session.setActive(true, options: .notifyOthersOnDeactivation)
                let request = SFSpeechAudioBufferRecognitionRequest()
                request.shouldReportPartialResults = true
                request.requiresOnDeviceRecognition = recognizer.supportsOnDeviceRecognition
                self.request = request
                let input = audio.inputNode
                input.installTap(onBus: 0, bufferSize: 1024, format: input.outputFormat(forBus: 0)) { buffer, _ in
                    request.append(buffer)
                }
                audio.prepare()
                try audio.start()
            } catch {
                self.error = "The microphone could not be started."
                finish()
                return
            }
            heard = ""
            deliver = onText
            listening = true
            restartSilenceTimer(seconds: 6)  // give up if nothing is said
            task = recognizer.recognitionTask(with: request!) { result, error in
                DispatchQueue.main.async {
                    guard self.listening else { return }
                    if let result {
                        self.heard = result.bestTranscription.formattedString
                        self.restartSilenceTimer(seconds: 1.5)  // a pause ends the utterance
                    }
                    if error != nil || result?.isFinal == true { self.finish() }
                }
            }
        }
    }

    private func restartSilenceTimer(seconds: Double) {
        silence?.cancel()
        silence = Task { @MainActor in
            try? await Task.sleep(for: .seconds(seconds))
            if !Task.isCancelled { finish() }
        }
    }

    private func finish() {
        silence?.cancel()
        if audio.isRunning { audio.stop() }
        audio.inputNode.removeTap(onBus: 0)
        request?.endAudio()
        task?.cancel()
        request = nil
        task = nil
        listening = false
        try? AVAudioSession.sharedInstance().setActive(false, options: .notifyOthersOnDeactivation)
        let text = heard.trimmingCharacters(in: .whitespacesAndNewlines)
        heard = ""
        if !text.isEmpty { deliver?(text) }
        deliver = nil
    }
}

final class Speaker {
    private let synth = AVSpeechSynthesizer()

    func say(_ text: String) {
        synth.stopSpeaking(at: .immediate)
        try? AVAudioSession.sharedInstance().setCategory(.playback, mode: .spokenAudio, options: .duckOthers)
        synth.speak(AVSpeechUtterance(string: text.replacingOccurrences(of: "Vespr", with: "Vesper")))
    }

    func stop() { synth.stopSpeaking(at: .immediate) }
}

/// Local notifications for reminders; the entry id is the notification identifier.
final class ReminderNotifications: NSObject, UNUserNotificationCenterDelegate {
    static let shared = ReminderNotifications()

    /// Asks for permission the first time it is called. Returns false when notifications are not allowed.
    func schedule(_ entry: Entry) async -> Bool {
        let center = UNUserNotificationCenter.current()
        guard let due = entry.due, (try? await center.requestAuthorization(options: [.alert, .sound])) == true else { return false }
        let content = UNMutableNotificationContent()
        content.title = "Vespr reminder"
        content.body = entry.text
        content.sound = .default
        let trigger = UNTimeIntervalNotificationTrigger(timeInterval: max(1, due.timeIntervalSinceNow), repeats: false)
        return (try? await center.add(UNNotificationRequest(identifier: entry.id, content: content, trigger: trigger))) != nil
    }

    func cancel(_ id: String) {
        UNUserNotificationCenter.current().removePendingNotificationRequests(withIdentifiers: [id])
    }

    func userNotificationCenter(_ center: UNUserNotificationCenter, willPresent notification: UNNotification) async -> UNNotificationPresentationOptions {
        [.banner, .list, .sound]
    }
}
