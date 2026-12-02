import Foundation
#if canImport(llama)
import llama
#endif

struct ChatTurn {
    let role: String
    let content: String
}

struct EngineError: LocalizedError {
    let message: String
    var errorDescription: String? { message }
}

/// llama.cpp in-process. The actor serialises load, generate and unload, so the model is never freed mid-reply.
actor LlamaEngine {
    #if canImport(llama)
    static let available = true
    #else
    /// The llama.cpp b11887 xcframework ships an iPhone slice only, so simulator builds have no engine.
    static let available = false
    #endif

    static let contextSize: Int32 = 3072
    static let maxNewTokens = 360
    static let timeout: TimeInterval = 240
    static let idleUnload: Duration = .seconds(60)

    private let onLoadedChange: @Sendable (Bool) -> Void
    private var idle: Task<Void, Never>?

    init(onLoadedChange: @escaping @Sendable (Bool) -> Void = { _ in }) {
        self.onLoadedChange = onLoadedChange
    }

    /// Streams reply text. Cancelling the consuming task stops generation.
    nonisolated func generate(_ turns: [ChatTurn], modelPath: String) -> AsyncThrowingStream<String, Error> {
        AsyncThrowingStream { continuation in
            let task = Task {
                do {
                    try await self.run(turns, modelPath: modelPath) { continuation.yield($0) }
                    continuation.finish()
                } catch {
                    continuation.finish(throwing: error)
                }
            }
            continuation.onTermination = { _ in task.cancel() }
        }
    }

    #if canImport(llama)
    private var model: OpaquePointer?
    private var context: OpaquePointer?
    private static let backend: Void = llama_backend_init()

    func unload() {
        guard model != nil else { return }
        llama_free(context)
        llama_model_free(model)
        context = nil
        model = nil
        onLoadedChange(false)
    }

    private func load(_ path: String) throws {
        guard model == nil else { return }
        _ = Self.backend
        var mp = llama_model_default_params()
        #if targetEnvironment(simulator)
        mp.n_gpu_layers = 0
        #endif
        guard let m = llama_model_load_from_file(path, mp) else {
            throw EngineError(message: "The language model could not be loaded.")
        }
        var cp = llama_context_default_params()
        cp.n_ctx = UInt32(Self.contextSize)
        cp.n_batch = 512
        let threads = Int32(max(2, min(6, ProcessInfo.processInfo.activeProcessorCount - 2)))
        cp.n_threads = threads
        cp.n_threads_batch = threads
        guard let c = llama_init_from_model(m, cp) else {
            llama_model_free(m)
            throw EngineError(message: "There was not enough memory to start the language model.")
        }
        model = m
        context = c
        onLoadedChange(true)
    }

    private func run(_ turns: [ChatTurn], modelPath: String, emit: (String) -> Void) throws {
        idle?.cancel()
        defer {
            idle = Task {
                try? await Task.sleep(for: Self.idleUnload)
                if !Task.isCancelled { self.unload() }
            }
        }
        let deadline = Date().addingTimeInterval(Self.timeout)
        func check() throws {
            try Task.checkCancellation()
            if Date() > deadline { throw EngineError(message: "The local model took longer than four minutes.") }
        }

        try load(modelPath)
        let vocab = llama_model_get_vocab(model)

        // The model's built-in chat template (ChatML for Qwen2.5).
        let strings = turns.flatMap { [strdup($0.role), strdup($0.content)] }
        defer { strings.forEach { free($0) } }
        let messages = turns.indices.map {
            llama_chat_message(role: UnsafePointer(strings[2 * $0]), content: UnsafePointer(strings[2 * $0 + 1]))
        }
        let template = llama_model_chat_template(model, nil)
        var buffer = [CChar](repeating: 0, count: turns.reduce(1024) { $0 + $1.content.utf8.count * 2 })
        var length = llama_chat_apply_template(template, messages, messages.count, true, &buffer, Int32(buffer.count))
        if length > buffer.count {
            buffer = [CChar](repeating: 0, count: Int(length) + 1)
            length = llama_chat_apply_template(template, messages, messages.count, true, &buffer, Int32(buffer.count))
        }
        guard length > 0 else { throw EngineError(message: "The model’s chat template could not be applied.") }
        let prompt = String(decoding: buffer.prefix(Int(length)).map { UInt8(bitPattern: $0) }, as: UTF8.self)

        var tokens = [llama_token](repeating: 0, count: prompt.utf8.count + 16)
        let count = llama_tokenize(vocab, prompt, Int32(prompt.utf8.count), &tokens, Int32(tokens.count), true, true)
        guard count > 0, Int(count) + Self.maxNewTokens <= Int(Self.contextSize) else {
            throw EngineError(message: "That request is too long for the local model.")
        }
        tokens.removeLast(tokens.count - Int(count))

        llama_memory_clear(llama_get_memory(context), true)
        for start in stride(from: 0, to: tokens.count, by: 512) {
            try check()
            var chunk = Array(tokens[start..<min(start + 512, tokens.count)])
            guard llama_decode(context, llama_batch_get_one(&chunk, Int32(chunk.count))) == 0 else {
                throw EngineError(message: "The local model could not read the request.")
            }
        }

        // llama-server's default sampler order, with the app's temperature.
        let sampler = llama_sampler_chain_init(llama_sampler_chain_default_params())
        defer { llama_sampler_free(sampler) }
        llama_sampler_chain_add(sampler, llama_sampler_init_top_k(40))
        llama_sampler_chain_add(sampler, llama_sampler_init_top_p(0.95, 1))
        llama_sampler_chain_add(sampler, llama_sampler_init_min_p(0.05, 1))
        llama_sampler_chain_add(sampler, llama_sampler_init_temp(0.45))
        llama_sampler_chain_add(sampler, llama_sampler_init_dist(UInt32.random(in: 0...UInt32.max)))

        var pending = [UInt8]()  // a token can end in the middle of a UTF-8 character
        for _ in 0..<Self.maxNewTokens {
            try check()
            var token = llama_sampler_sample(sampler, context, -1)
            if llama_vocab_is_eog(vocab, token) { return }
            var piece = [CChar](repeating: 0, count: 128)
            let n = llama_token_to_piece(vocab, token, &piece, Int32(piece.count), 0, false)
            if n > 0 {
                pending += piece.prefix(Int(n)).map { UInt8(bitPattern: $0) }
                if let text = String(validatingUTF8: pending.map { CChar(bitPattern: $0) } + [0]) {
                    emit(text)
                    pending.removeAll()
                }
            }
            guard llama_decode(context, llama_batch_get_one(&token, 1)) == 0 else {
                throw EngineError(message: "The local model stopped unexpectedly.")
            }
        }
        emit("\n\n[Reply length limit reached.]")
    }
    #else
    func unload() {}

    private func run(_ turns: [ChatTurn], modelPath: String, emit: (String) -> Void) throws {
        throw EngineError(message: "The local model runs on a real iPhone only; llama.cpp b11887 has no iOS Simulator build.")
    }
    #endif
}
