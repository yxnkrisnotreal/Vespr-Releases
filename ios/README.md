# Vespr for iPhone

Vespr is a SwiftUI app for iOS 17 and later. On a paired Wi-Fi network, it syncs tasks, notes, reminders, and recent conversations with Vespr for Windows.

## Run it in the simulator

1. Open `Yxrvis.xcodeproj` in Xcode.
2. Pick the **Yxrvis** scheme and an iPhone simulator, then press Run.

Tasks, notes, reminders and the command parser all work in the simulator. **The local AI model does not**: llama.cpp
release `b11887` (the build the Windows app pins) ships an iPhone framework but no simulator one, so in the simulator
the Local AI tab can download the model but replies say they need a real iPhone.

Tests: `xcodebuild test -scheme Yxrvis -destination 'platform=iOS Simulator,name=iPhone 17'`

## Put it on a real iPhone

1. Connect the iPhone and select it as the run destination.
2. In Xcode, select the project, then the **Yxrvis** target, then **Signing & Capabilities**, and choose your **Team**.
   If Xcode says the bundle identifier is taken, change `app.yxrvis.Yxrvis` to something of your own.
3. Press Run. On first launch, trust the developer profile on the phone if asked (Settings, General, VPN & Device Management).
4. In the app, open **Local AI** and tap **Download** (1.12 GB, keep the app open while it downloads).

## How it is put together

| File | What it holds |
| --- | --- |
| `Yxrvis/Parser.swift` | The command parser, ported from the Windows C# source, with the clock injected |
| `Yxrvis/Model.swift` | `Entry`, `workspace.json` storage (atomic writes), list and daily-brief text |
| `Yxrvis/AppModel.swift` | Chat session, sending, prompts for the model, reminders sweep |
| `Yxrvis/LlamaEngine.swift` | llama.cpp in-process (context 3072, temperature 0.45, 360 tokens, 60 s idle unload) |
| `Yxrvis/ModelDownloader.swift` | Resumable model download with SHA-256 check |
| `Yxrvis/Voice.swift` | Dictation, read aloud, reminder notifications |
| `Scripts/llama.sh` | Build step: downloads llama.cpp `b11887`, verifies its checksum, embeds it for iPhone builds |

The first build downloads llama.cpp (68 MB) into `Vendor/`, which is not committed.

Debug builds accept launch environment variables for smoke tests, for example
`SIMCTL_CHILD_YXRVIS_SEND="Add a task to book the dentist" xcrun simctl launch booted app.yxrvis.Yxrvis`
(`YXRVIS_TAB=tasks` opens a tab, `YXRVIS_DOWNLOAD=1` starts the model download).
