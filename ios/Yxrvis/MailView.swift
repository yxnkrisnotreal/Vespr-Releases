import SwiftUI

struct MailView: View {
    @Environment(\.dismiss) private var dismiss
    @State private var pairing: MailPairing?
    @State private var items: [MailItem] = []
    @State private var showingPairing = false
    @State private var loading = false
    @State private var error: String?

    var body: some View {
        NavigationStack {
            List {
                if pairing == nil {
                    Section {
                        Button("Pair with Mac", systemImage: "desktopcomputer") { showingPairing = true }
                    } footer: {
                        Text("Connect to the Yxrvis mail relay on your Mac to read and analyze Proton Mail over your local network.")
                    }
                } else {
                    Section("Inbox · Latest 40") {
                        if items.isEmpty {
                            if loading { ProgressView("Loading inbox…") }
                            else if error == nil { Text("Your inbox is empty.").foregroundStyle(.secondary) }
                        }
                        ForEach(items) { item in
                            NavigationLink {
                                if let pairing {
                                    MailDetail(item: item, connection: MailConnection(pairing: pairing))
                                }
                            } label: {
                                VStack(alignment: .leading, spacing: 4) {
                                    Text(item.title).font(.headline)
                                    Text(item.from).font(.subheadline).foregroundStyle(.secondary).lineLimit(1)
                                    if !item.date.isEmpty {
                                        Text(item.date).font(.caption).foregroundStyle(.secondary)
                                    }
                                }
                            }
                        }
                    }
                    Section {
                        Button("Forget Mac", role: .destructive) { forget() }
                            .disabled(loading)
                    } footer: {
                        Text("Mail is fetched on demand. Email text and AI answers stay out of your saved workspace.")
                    }
                }
                if let error {
                    Section { Text(error).foregroundStyle(.secondary) }
                }
            }
            .navigationTitle("Proton Mail")
            .toolbar {
                ToolbarItem(placement: .cancellationAction) {
                    DashboardButton()
                }
                ToolbarItem(placement: .primaryAction) {
                    if let pairing {
                        Button("Refresh", systemImage: "arrow.clockwise") {
                            Task { await refresh(pairing) }
                        }
                        .disabled(loading)
                    }
                }
            }
            .task {
                do {
                    pairing = try MailPairing.load()
                    if let pairing { await refresh(pairing) }
                } catch {
                    self.error = error.localizedDescription
                }
            }
            .refreshable {
                if let pairing { await refresh(pairing) }
            }
            .sheet(isPresented: $showingPairing) {
                PairMailView { saved, inbox in
                    pairing = saved
                    items = inbox
                    error = nil
                    showingPairing = false
                }
                .presentationDragIndicator(.visible)
            }
        }
    }

    private func refresh(_ pairing: MailPairing) async {
        guard !loading else { return }
        loading = true
        error = nil
        defer { loading = false }
        do {
            let inbox = try await MailConnection(pairing: pairing).inbox()
            try Task.checkCancellation()
            items = inbox
        } catch where !Task.isCancelled {
            self.error = error.localizedDescription
        } catch {}
    }

    private func forget() {
        do {
            try MailPairing.remove()
            pairing = nil
            items = []
            error = nil
        } catch {
            self.error = error.localizedDescription
        }
    }
}

private struct PairMailView: View {
    @Environment(\.dismiss) private var dismiss
    let onPair: (MailPairing, [MailItem]) -> Void
    @State private var host = ""
    @State private var fingerprint = ""
    @State private var token = ""
    @State private var attempt = false
    @State private var error: String?

    var body: some View {
        NavigationStack {
            Form {
                Section {
                    TextField("Mac IP address", text: $host)
                        .keyboardType(.numbersAndPunctuation)
                    TextField("Certificate fingerprint", text: $fingerprint)
                    SecureField("Pairing token", text: $token)
                } footer: {
                    Text("Copy these values from the Yxrvis relay setup on your Mac.")
                }
                .textInputAutocapitalization(.never)
                .autocorrectionDisabled()
                .disabled(attempt)
                if attempt { ProgressView("Connecting to Mac…") }
                if let error { Text(error).foregroundStyle(.secondary) }
            }
            .navigationTitle("Pair with Mac")
            .toolbar { ToolbarItem(placement: .topBarTrailing) { DashboardButton() } }
            .navigationBarTitleDisplayMode(.inline)
            .toolbar {
                ToolbarItem(placement: .cancellationAction) { Button("Cancel") { dismiss() } }
                ToolbarItem(placement: .confirmationAction) {
                    Button("Connect") { attempt = true }
                        .disabled(attempt || host.isEmpty || fingerprint.isEmpty || token.isEmpty)
                }
            }
            .task(id: attempt) {
                guard attempt else { return }
                error = nil
                defer { attempt = false }
                do {
                    let saved = try MailPairing(host: host, fingerprint: fingerprint, token: token)
                    let inbox = try await MailConnection(pairing: saved).inbox()
                    try Task.checkCancellation()
                    try saved.save()
                    onPair(saved, inbox)
                } catch where !Task.isCancelled {
                    self.error = error.localizedDescription
                } catch {}
            }
        }
    }
}

private struct MailDetail: View {
    @Environment(AppModel.self) private var model
    let item: MailItem
    let connection: MailConnection
    @State private var mail: MailItem?
    @State private var error: String?
    @State private var question = ""
    @State private var answer = ""
    @State private var reply: Task<Void, Never>?

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 16) {
                VStack(alignment: .leading, spacing: 4) {
                    Text(item.title).font(.title2.bold())
                    Text(item.from).foregroundStyle(.secondary)
                    Text(item.date).font(.caption).foregroundStyle(.secondary)
                }
                if let mail {
                    if let body = mail.body, !body.isEmpty {
                        Text(verbatim: body).textSelection(.enabled)
                    } else {
                        Text("This message has no readable text.").foregroundStyle(.secondary)
                    }
                    if mail.truncated == true {
                        Text("This message was shortened.").font(.footnote).foregroundStyle(.secondary)
                    }
                    Divider()
                    analysis(mail)
                } else if let error {
                    Text(error).foregroundStyle(.secondary)
                } else {
                    ProgressView("Loading message…")
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(16)
        }
        .scrollDismissesKeyboard(.interactively)
        .navigationTitle("Email")
            .toolbar { ToolbarItem(placement: .topBarTrailing) { DashboardButton() } }
        .navigationBarTitleDisplayMode(.inline)
        .task {
            do {
                mail = try await connection.message(item.id)
            } catch where !Task.isCancelled {
                self.error = error.localizedDescription
            } catch {}
        }
        .onDisappear { reply?.cancel() }
    }

    @ViewBuilder private func analysis(_ mail: MailItem) -> some View {
        Text("Analyze with Local AI").font(.headline)
        if model.downloader.installed {
            Text("The model uses the start of this email to answer.").font(.footnote).foregroundStyle(.secondary)
            if reply == nil {
                Button("Summarize", systemImage: "sparkles") {
                    submit("Summarize the email and list any requested actions or deadlines.", mail: mail)
                }.buttonStyle(.borderedProminent)
                TextField("Ask about this email", text: $question, axis: .vertical)
                    .lineLimit(1...3)
                    .textFieldStyle(.roundedBorder)
                Button("Ask") { submit(question, mail: mail) }
                    .disabled(question.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
            } else {
                Button("Stop reply") { reply?.cancel() }
            }
            if !answer.isEmpty { Text(verbatim: answer).textSelection(.enabled).card() }
        } else {
            Text("Download the model in the Local AI tab to summarize or ask about this email.")
                .foregroundStyle(.secondary)
        }
    }

    private func submit(_ question: String, mail: MailItem) {
        guard reply == nil else { return }
        guard question.utf8.count <= 320 else {
            answer = "Please shorten your question and try again."
            return
        }
        answer = "Waking the local model…"
        reply = Task {
            defer { reply = nil }
            do {
                let result = try await model.analyzeMail(mail, question: question)
                answer = result.isEmpty ? "The model didn’t return an answer. Try rephrasing." : result
            } catch is CancellationError {
                answer = "Reply stopped."
            } catch {
                answer = error.localizedDescription
            }
        }
    }
}
