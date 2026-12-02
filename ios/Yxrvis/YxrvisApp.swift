import SwiftUI

enum Theme {
    static let background = Color(uiColor: .systemGroupedBackground)
    static let card = Color(uiColor: .secondarySystemGroupedBackground)
    static let border = Color(uiColor: .separator)
    static let text = Color.primary
    static let secondary = Color.secondary
    static let mint = adaptive(light: 0x176448, dark: 0xA0E8BF)
    static let onMint = adaptive(light: 0xFFFFFF, dark: 0x11271D)
    static let userCard = adaptive(light: 0xE4F3EA, dark: 0x192121)
    static let userBorder = adaptive(light: 0xAAC6B5, dark: 0x2A3533)

    private static func adaptive(light: UInt32, dark: UInt32) -> Color {
        Color(uiColor: UIColor { traits in
            let rgb = traits.userInterfaceStyle == .dark ? dark : light
            return UIColor(red: CGFloat(rgb >> 16) / 255, green: CGFloat((rgb >> 8) & 255) / 255,
                           blue: CGFloat(rgb & 255) / 255, alpha: 1)
        })
    }
}
extension View {
    func card(fill: Color = Theme.card, border: Color = Theme.border) -> some View {
        padding(14)
            .frame(maxWidth: .infinity, alignment: .leading)
            .background(fill, in: RoundedRectangle(cornerRadius: 11))
            .overlay(RoundedRectangle(cornerRadius: 11).stroke(border, lineWidth: 1))
    }
}

struct DashboardEdgeGesture: ViewModifier {
    @Environment(AppModel.self) private var model
    @Environment(\.layoutDirection) private var direction

    func body(content: Content) -> some View {
        GeometryReader { geometry in
            content.simultaneousGesture(
                DragGesture(minimumDistance: 24).onEnded { drag in
                    let rtl = direction == .rightToLeft
                    let start = rtl ? geometry.size.width - drag.startLocation.x : drag.startLocation.x
                    let travel = drag.translation.width * (rtl ? -1 : 1)
                    if start <= 22, travel > 75, travel > 2 * abs(drag.translation.height) {
                        model.goToDashboard()
                    }
                }
            )
        }
    }
}

struct DashboardButton: View {
    @Environment(AppModel.self) private var model

    var body: some View {
        Button("Dashboard", systemImage: "house") { model.goToDashboard() }
    }
}

struct MintButtonStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .font(.body.weight(.semibold))
            .foregroundStyle(Theme.onMint)
            .padding(.horizontal, 16)
            .frame(minHeight: 44)
            .background(Theme.mint.opacity(configuration.isPressed ? 0.7 : 1), in: RoundedRectangle(cornerRadius: 11))
    }
}

@main
struct YxrvisApp: App {
    @State private var model = AppModel()
    @Environment(\.scenePhase) private var phase

    var body: some Scene {
        WindowGroup {
            @Bindable var model = model
            TabView(selection: Binding(get: { model.tab }, set: { selected in
                if selected == .assistant { model.goToDashboard() }
                else { model.tab = selected }
            })) {
                AssistantView()
                    .tabItem { Label("Dashboard", systemImage: "house") }.tag(AppTab.assistant)
                EntryListView(kind: .task)
                    .tabItem { Label("Tasks", systemImage: "checklist") }.tag(AppTab.tasks)
                EntryListView(kind: .note)
                    .tabItem { Label("Notes", systemImage: "note.text") }.tag(AppTab.notes)
                EntryListView(kind: .reminder)
                    .tabItem { Label("Reminders", systemImage: "bell") }.tag(AppTab.reminders)
                LocalAIView()
                    .tabItem { Label("Local AI", systemImage: "cpu") }.tag(AppTab.localAI)
            }
            .environment(model)
            .tint(Theme.mint)
            .foregroundStyle(Theme.text)

            .task {
                while !Task.isCancelled {
                    model.deliverDueReminders()
                    try? await Task.sleep(for: .seconds(5))
                }
            }
            .task(id: phase) {
                guard phase == .active else { model.wifiSync.stop(); return }
                while !Task.isCancelled {
                    await model.wifiSync.sync(model.store)
                    try? await Task.sleep(for: .seconds(10))
                }
            }
            .onOpenURL { model.receiveShortcutResult($0) }
            .onChange(of: phase) { _, new in
                if new == .active { model.deliverDueReminders() }
            }
            .alert("Workspace problem", isPresented: .constant(model.store.loadError != nil && !dismissedLoadError)) {
                Button("OK") { dismissedLoadError = true }
            } message: {
                Text(model.store.loadError ?? "")
            }
            .alert("Not saved", isPresented: Binding(get: { model.store.saveError != nil }, set: { _ in model.store.saveError = nil })) {
                Button("OK") {}
            } message: {
                Text(model.store.saveError ?? "")
            }
        }
    }

    @State private var dismissedLoadError = false
}
