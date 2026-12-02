import SwiftUI
import UniformTypeIdentifiers

struct LocalAIView: View {
    @Environment(AppModel.self) private var model

    @State private var invitation = ""


    private var status: String {
        let d = model.downloader
        switch d.state {
        case .downloading: return d.progressText
        case .verifying: return "Checking the download…"
        case .failed(let reason): return reason
        case .idle:
            if d.installed {
                if !LlamaEngine.available { return "Installed. Replies need a real iPhone; this simulator build has no llama.cpp." }
                return model.modelLoaded ? "Ready · loaded in memory" : "Installed · loads when you ask"
            }
            return d.received > 0 ? "Paused · " + d.progressText : "Not installed · 1.12 GB download, kept on this iPhone"
        }
    }

    var body: some View {
        let d = model.downloader
        NavigationStack {
            ScrollView {
                VStack(spacing: 12) {
                    VStack(alignment: .leading, spacing: 10) {
                        Text("Qwen2.5 · 1.5B Instruct").font(.headline)
                        Text(status).font(.subheadline).foregroundStyle(Theme.secondary)
                        if d.state == .downloading {
                            ProgressView(value: Double(d.received), total: Double(max(d.total, 1)))
                        }
                        if d.installed {
                            if model.pendingQuestion != nil {
                                Button("Continue with my question") { model.continuePendingQuestion() }.buttonStyle(MintButtonStyle())
                            } else {
                                Button("Open assistant") { model.tab = .assistant }.buttonStyle(MintButtonStyle())
                            }
                            if model.modelLoaded {
                                Button("Unload model now") { model.unloadModel() }.frame(minHeight: 44)
                            }
                        } else if d.state == .downloading {
                            Button("Pause download") { d.pause() }.buttonStyle(MintButtonStyle())
                        } else if d.state != .verifying {
                            Button("Download") { d.start() }.buttonStyle(MintButtonStyle())
                        }
                    }
                    .card()

                    VStack(alignment: .leading, spacing: 10) {
                        Text("Voice").font(.headline)
                        Toggle("Read replies aloud", isOn: Binding(
                            get: { model.store.workspace.readAloud },
                            set: { on in model.store.update { $0.readAloud = on } }))
                    }
                    .card()
                    VStack(alignment: .leading, spacing: 8) {
                        Text("Wi-Fi sync").font(.headline)
                        SecureField("Pairing code from Vespr on PC", text: $invitation)
                        Button("Pair with PC") {
                            let code = invitation
                            invitation = ""
                            Task { await model.wifiSync.pair(code) }
                        }.disabled(invitation.isEmpty)
                        Text(model.wifiSync.status).font(.footnote)
                        Text("Shares tasks, notes, reminders, and recent conversations with your paired PC.").font(.footnote)
                    }.card()
                }
                .padding(16)
            }
            .background(Theme.background)
            .modifier(DashboardEdgeGesture())
            .navigationTitle("Local AI")
            .toolbar { ToolbarItem(placement: .topBarTrailing) { DashboardButton() } }
        }
    }
}
