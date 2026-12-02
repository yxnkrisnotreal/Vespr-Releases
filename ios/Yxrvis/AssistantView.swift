import SwiftUI

struct AssistantView: View {
    @Environment(AppModel.self) private var model
    @Environment(\.dynamicTypeSize) private var typeSize
    @FocusState private var composing: Bool

    var body: some View {
        @Bindable var model = model
        NavigationStack {
            VStack(spacing: 0) {
                ScrollViewReader { proxy in
                    ScrollView {
                        LazyVStack(spacing: 12) {
                            if model.dashboardVisible || model.messages.isEmpty {
                                home
                                ForEach((model.store.workspace.chats ?? []).filter { chat in
                                    model.store.workspace.chats?.first(where: { $0.thread == chat.thread })?.id == chat.id
                                }.reversed()) { chat in
                                    Button { model.resumeChat(chat.thread) } label: {
                                        Label(chat.question, systemImage: "bubble.left.and.bubble.right").lineLimit(1)
                                    }
                                }
                                if !model.messages.isEmpty {
                                    Button("Resume chat") { model.dashboardVisible = false }
                                }
                            } else {
                                ForEach(model.messages) { bubble($0).id($0.id) }
                            }
                        }
                        .padding(16)
                    }
                    .scrollDismissesKeyboard(.interactively)
                    .onChange(of: model.messages.last?.text) {
                        if let last = model.messages.last { proxy.scrollTo(last.id, anchor: .bottom) }
                    }
                }
                composer
            }
            .background(Theme.background)
            .modifier(DashboardEdgeGesture())
            .navigationTitle("Vespr")
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .topBarLeading) {
                    Button("Proton Mail", systemImage: "envelope") { model.showingMail = true }
                }
                ToolbarItem(placement: .topBarTrailing) {
                    Button("Analyze text", systemImage: "text.viewfinder") { model.showingImportedText = true }
                }
                if !model.dashboardVisible && !model.messages.isEmpty {
                    ToolbarItem(placement: .topBarLeading) { DashboardButton() }
                    ToolbarItem(placement: .topBarTrailing) {
                        Button("New chat", systemImage: "square.and.pencil") { model.newChat() }
                    }
                }
            }
            .sheet(isPresented: $model.showingMail) { MailView().presentationDragIndicator(.visible) }
            .sheet(isPresented: $model.showingImportedText) { ImportedTextView().presentationDragIndicator(.visible) }
            .sheet(isPresented: $model.showingApps) { PhoneAppsView().presentationDragIndicator(.visible) }
            .alert("Run shortcut?", isPresented: Binding(
                get: { model.shortcutToRun != nil },
                set: { if !$0 { model.shortcutToRun = nil } }
            )) {
                Button("Run") { model.runConfirmedShortcut() }
                Button("Cancel", role: .cancel) {}
            } message: {
                Text("“" + (model.shortcutToRun ?? "") + "” can use the actions you set up in Shortcuts. Its text output will appear in this chat.")
            }
            .alert("Open app?", isPresented: Binding(
                get: { model.appToOpen != nil },
                set: { if !$0 { model.appToOpen = nil } }
            )) {
                Button("Open") { model.openConfirmedApp() }
                Button("Cancel", role: .cancel) {}
            } message: {
                Text(model.appToOpen ?? "")
            }
            .onChange(of: model.focusRequests) { composing = true }
            .alert("Voice input", isPresented: Binding(get: { model.dictation.error != nil }, set: { _ in model.dictation.error = nil })) {
                Button("OK") {}
            } message: {
                Text(model.dictation.error ?? "")
            }
        }
    }

    private var greeting: String {
        let hour = Calendar.current.component(.hour, from: Date())
        return hour < 12 ? "Good morning." : hour < 18 ? "Good afternoon." : "Good evening."
    }

    @ViewBuilder private var home: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text("PERSONAL ASSISTANT").font(.caption.weight(.semibold)).kerning(1.2).foregroundStyle(Theme.mint)
            Text(greeting).font(.largeTitle.weight(.semibold))
            Text("What would you like to work on?").foregroundStyle(Theme.secondary)
        }
        .card()

        VStack(spacing: 8) {
            quickAction("Plan my day", "sun.max") { model.send("Plan my day") }
            quickAction("Weather near me", "cloud.sun") { model.send("Weather near me") }
            quickAction("Phone apps", "square.grid.2x2") { model.showingApps = true }
            quickAction("Analyze text or screenshot", "text.viewfinder") { model.showingImportedText = true }
            quickAction("Capture a note", "note.text") { model.prefill("Note: ") }
            quickAction("Set a reminder", "bell") { model.prefill("Remind me in 20 minutes to ") }
        }

        VStack(alignment: .leading, spacing: 10) {
            Text("At a glance").font(.headline)
            let layout = typeSize.isAccessibilitySize ? AnyLayout(VStackLayout(alignment: .leading, spacing: 8)) : AnyLayout(HStackLayout(spacing: 8))
            layout {
                glance(.task, "Open tasks", .tasks)
                glance(.note, "Saved notes", .notes)
                glance(.reminder, "Reminders", .reminders)
            }
        }
        .card()
    }

    private func quickAction(_ title: String, _ icon: String, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            HStack {
                Image(systemName: icon).foregroundStyle(Theme.mint).frame(width: 28)
                Text(title)
                Spacer()
                Image(systemName: "chevron.right").font(.footnote).foregroundStyle(Theme.secondary)
            }
            .frame(minHeight: 24)
            .card()
        }
        .buttonStyle(.plain)
    }

    private func glance(_ kind: Kind, _ label: String, _ tab: AppTab) -> some View {
        Button { model.tab = tab } label: {
            VStack(alignment: .leading, spacing: 2) {
                Text("\(model.count(kind))").font(.title2.weight(.semibold)).foregroundStyle(Theme.mint)
                Text(label).font(.caption).foregroundStyle(Theme.secondary)
            }
            .frame(maxWidth: .infinity, minHeight: 44, alignment: .leading)
            .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
    }

    private func bubble(_ message: Message) -> some View {
        VStack(alignment: .leading, spacing: 6) {
            Text(message.isUser ? "You" : "Vespr")
                .font(.caption.weight(.semibold))
                .foregroundStyle(message.isUser ? Theme.secondary : Theme.mint)
            Text(message.text).textSelection(.enabled)
            if message.showsWeatherSource {
                Link("Weather data by Open-Meteo", destination: CityWeather.attributionURL).font(.footnote)
            }
            if message.offersSetup {
                Button("Set up local AI") { model.tab = .localAI }.buttonStyle(MintButtonStyle()).padding(.top, 4)
            }
        }
        .card(fill: message.isUser ? Theme.userCard : Theme.card, border: message.isUser ? Theme.userBorder : Theme.border)
    }

    private var composer: some View {
        @Bindable var model = model
        return HStack(alignment: .bottom, spacing: 8) {
            // The system prompt truncates on narrow iPhones, so the placeholder is drawn here and allowed to shrink.
            TextField("Message", text: $model.draft, prompt: Text(" "), axis: .vertical)
                .lineLimit(1...5)
                .focused($composing)
                .overlay(alignment: .leading) {
                    if model.draft.isEmpty {
                        Text(model.dictation.listening ? "Listening…" : "Ask Vespr, or give a command…")
                            .foregroundStyle(Theme.secondary.opacity(0.6))
                            .lineLimit(1)
                            .minimumScaleFactor(0.6)
                            .allowsHitTesting(false)
                            .accessibilityHidden(true)
                    }
                }
                .accessibilityHint("Ask Vespr, or give a command")
                .padding(.horizontal, 12)
                .padding(.vertical, 10)
                .background(Theme.card, in: RoundedRectangle(cornerRadius: 11))
                .overlay(RoundedRectangle(cornerRadius: 11).stroke(Theme.border, lineWidth: 1))

            Button {
                model.dictation.toggle { heard in
                    model.draft += (model.draft.isEmpty || model.draft.hasSuffix(" ") ? "" : " ") + heard
                }
            } label: {
                Image(systemName: model.dictation.listening ? "mic.fill" : "mic")
                    .frame(width: 44, height: 44)
                    .foregroundStyle(model.dictation.listening ? Theme.mint : Theme.secondary)
            }
            .accessibilityLabel(model.dictation.listening ? "Stop listening" : "Dictate")

            Button {
                if model.generating { model.stop() } else { model.send() }
            } label: {
                Image(systemName: model.generating ? "stop.fill" : "arrow.up")
                    .font(.body.weight(.bold))
                    .foregroundStyle(Theme.onMint)
                    .frame(width: 44, height: 44)
                    .background(Theme.mint, in: RoundedRectangle(cornerRadius: 11))
            }
            .accessibilityLabel(model.generating ? "Stop reply" : "Send")
            .disabled(!model.generating && model.draft.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
        }
        .padding(.horizontal, 16)
        .padding(.vertical, 10)
        .background(Theme.background)
    }
}
