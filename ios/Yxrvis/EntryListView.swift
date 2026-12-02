import SwiftUI

/// Tasks, Notes and Reminders all use this list.
struct EntryListView: View {
    let kind: Kind
    @Environment(AppModel.self) private var model
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var deleting: Entry?

    private var rows: [Entry] {
        model.store.workspace.items.filter { $0.kind == kind }.sorted { a, b in
            if a.done != b.done { return !a.done }
            return kind == .reminder ? (a.due ?? .distantFuture) < (b.due ?? .distantFuture) : a.created > b.created
        }
    }

    private var prefill: String {
        switch kind {
        case .task: "Add a task to "
        case .note: "Note: "
        case .reminder: "Remind me in 20 minutes to "
        }
    }

    var body: some View {
        NavigationStack {
            List(rows) { entry in
                row(entry)
                    .listRowBackground(Color.clear)
                    .listRowSeparator(.hidden)
                    .listRowInsets(EdgeInsets(top: 5, leading: 16, bottom: 5, trailing: 16))
                    .contextMenu {
                        if kind == .task { completionButton(entry) }
                        Button("Copy text", systemImage: "doc.on.doc") { UIPasteboard.general.string = entry.text }
                        Button("Delete", systemImage: "trash", role: .destructive) { deleting = entry }
                    }
                    .swipeActions(edge: .leading) {
                        if kind == .task { completionButton(entry).tint(Theme.mint) }
                    }
                    .swipeActions(edge: .trailing, allowsFullSwipe: false) {
                        Button("Delete", systemImage: "trash") { deleting = entry }.tint(.red)
                    }
            }
            .listStyle(.plain)
            .scrollContentBackground(.hidden)
            .background(Theme.background)
            .overlay {
                if rows.isEmpty {
                    Text("No \(kind.plural.lowercased()) yet.").foregroundStyle(Theme.secondary)
                }
            }
            .modifier(DashboardEdgeGesture())
            .navigationTitle(kind.plural)
            .toolbar { ToolbarItem(placement: .topBarTrailing) { DashboardButton() } }
            .toolbar {
                Button("Add", systemImage: "plus") { model.prefill(prefill) }
            }
            .confirmationDialog("Delete this \(kind.rawValue.lowercased())?", isPresented: Binding(get: { deleting != nil }, set: { if !$0 { deleting = nil } }), titleVisibility: .visible) {
                Button("Delete", role: .destructive) {
                    if let deleting { model.delete(deleting) }
                }
            } message: {
                Text(deleting?.text ?? "")
            }
        }
    }

    private func toggle(_ entry: Entry) {
        withAnimation(reduceMotion ? nil : .easeInOut(duration: 0.2)) { model.toggle(entry) }
    }

    private func completionButton(_ entry: Entry) -> some View {
        Button(entry.done ? "Reopen" : "Complete", systemImage: entry.done ? "arrow.uturn.backward" : "checkmark") {
            toggle(entry)
        }
    }

    private func subtitle(_ entry: Entry) -> String {
        if kind == .reminder, let due = entry.due { return (entry.done ? "Delivered · " : "Due · ") + Fmt.when(due) }
        return entry.done ? "Completed" : Fmt.when(entry.created)
    }

    private func row(_ entry: Entry) -> some View {
        HStack(alignment: .top, spacing: 12) {
            if kind == .task {
                Button { toggle(entry) } label: {
                    Image(systemName: entry.done ? "checkmark.circle.fill" : "circle")
                        .font(.title2)
                        .foregroundStyle(entry.done ? Theme.mint : Theme.secondary)
                        .frame(width: 44, height: 44)
                        .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel(entry.done ? "Mark as not done" : "Mark as done")
            }
            VStack(alignment: .leading, spacing: 4) {
                Text(entry.text)
                    .strikethrough(kind == .task && entry.done)
                    .foregroundStyle(entry.done ? Theme.secondary : Theme.text)
                Text(subtitle(entry)).font(.caption).foregroundStyle(Theme.secondary)
            }
            .frame(maxWidth: .infinity, minHeight: kind == .task ? 44 : 0, alignment: .leading)
        }
        .card()
    }
}
