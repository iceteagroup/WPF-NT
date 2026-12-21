// Copyright (c) Ice Tea Group LLC. Licensed under the MIT license.
//
// The bridge to Apple's on-device language model (Foundation Models, iOS 26+), which has a Swift-only API: these
// @objc classes make it callable from C# through the Objective-C runtime. Built by the XcodeProject item of the iOS
// target of the AI project (as Android/NTAIBridge.java is over ML Kit) and called from AppleIntelligenceBackend.cs.
//
// Requests and responses are kept simple on purpose: the conversation comes as JSON
// ({"messages":[{"role":"system|user|assistant","text":"..."}],"temperature":0.7,"maxTokens":200}), the text comes
// back through an NTAIResponseHandler (deltas while streaming, then the whole text once).

import Foundation
import FoundationModels

/// Receives the answer of NTAIBridge.respond. Implemented in C# (an NSObject subclass with these selectors).
@objc(NTAIResponseHandler)
public protocol NTAIResponseHandler: NSObjectProtocol {
    /// A piece of text appended to the answer (streaming only).
    @objc(onDelta:)
    func onDelta(_ text: String)

    /// The end of the request: the whole text, or an error message, or a cancellation. Called exactly once.
    @objc(onCompleteWithText:error:cancelled:)
    func onComplete(text: String?, error: String?, cancelled: Bool)
}

/// Cancels a request started by NTAIBridge.respond.
@objc(NTAICancellation)
public final class NTAICancellation: NSObject {
    private let task: Task<Void, Never>

    init(task: Task<Void, Never>) {
        self.task = task
    }

    @objc public func cancel() {
        task.cancel()
    }
}

@objc(NTAIBridge)
public final class NTAIBridge: NSObject {
    /// 0 available, 1 device not eligible, 2 Apple Intelligence not enabled, 3 model not ready (downloading),
    /// 4 system older than iOS 26, 5 unknown.
    @objc public static func availability() -> Int {
        guard #available(iOS 26.0, macOS 26.0, *) else {
            return 4
        }

        switch SystemLanguageModel.default.availability {
        case .available:
            return 0
        case .unavailable(let reason):
            switch reason {
            case .deviceNotEligible: return 1
            case .appleIntelligenceNotEnabled: return 2
            case .modelNotReady: return 3
            @unknown default: return 5
            }
        }
    }

    /// Sends the conversation of requestJson to the model. Returns nil (after calling onComplete with an error) when
    /// the system is older than iOS 26.
    @objc(respond:stream:handler:)
    public static func respond(_ requestJson: String, stream: Bool, handler: NTAIResponseHandler) -> NTAICancellation? {
        guard #available(iOS 26.0, macOS 26.0, *) else {
            handler.onComplete(text: nil, error: "The on-device language model needs iOS 26 or later.", cancelled: false)
            return nil
        }

        let task = Task {
            do {
                let request = try JSONDecoder().decode(NTAIRequest.self, from: Data(requestJson.utf8))
                let text = try await run(request, stream: stream, handler: handler)
                handler.onComplete(text: text, error: nil, cancelled: false)
            } catch is CancellationError {
                handler.onComplete(text: nil, error: nil, cancelled: true)
            } catch {
                handler.onComplete(text: nil, error: error.localizedDescription, cancelled: Task.isCancelled)
            }
        }
        return NTAICancellation(task: task)
    }

    @available(iOS 26.0, macOS 26.0, *)
    private static func run(_ request: NTAIRequest, stream: Bool, handler: NTAIResponseHandler) async throws -> String {
        guard let last = request.messages.last, last.role == "user" else {
            throw NTAIError(message: "The last message of the conversation must be from the user.")
        }

        // The instructions and the earlier turns go to the session's transcript; the last user message is the prompt.
        var entries: [Transcript.Entry] = []
        let instructions = request.messages.filter { $0.role == "system" }.map(\.text).joined(separator: "\n\n")
        if !instructions.isEmpty {
            entries.append(.instructions(Transcript.Instructions(
                segments: [.text(Transcript.TextSegment(content: instructions))], toolDefinitions: [])))
        }

        for message in request.messages.dropLast() where message.role != "system" {
            let segment = Transcript.Segment.text(Transcript.TextSegment(content: message.text))
            if message.role == "assistant" {
                entries.append(.response(Transcript.Response(assetIDs: [], segments: [segment])))
            } else {
                entries.append(.prompt(Transcript.Prompt(segments: [segment])))
            }
        }

        let model = SystemLanguageModel.default
        guard case .available = model.availability else {
            throw NTAIError(message: "The on-device language model is not available: \(model.availability).")
        }

        let transcript = try Transcript(entries: entries)
        let session = LanguageModelSession(model: model, tools: [], transcript: transcript)
        var options = GenerationOptions()
        options.temperature = request.temperature
        options.maximumResponseTokens = request.maxTokens

        guard stream else {
            return try await session.respond(to: last.text, options: options).content
        }

        // The stream reports the whole text so far: send what was added since the last snapshot.
        var emitted = ""
        let responses = session.streamResponse(to: last.text, options: options)
        for try await snapshot in responses {
            try Task.checkCancellation()
            let text = snapshot.content
            if text.hasPrefix(emitted) && text.count > emitted.count {
                handler.onDelta(String(text.dropFirst(emitted.count)))
                emitted = text
            }
        }

        let text = try await responses.collect().content
        if text.hasPrefix(emitted) && text.count > emitted.count {
            handler.onDelta(String(text.dropFirst(emitted.count)))
        }

        return text
    }
}

struct NTAIRequest: Decodable {
    struct Message: Decodable {
        let role: String
        let text: String
    }

    let messages: [Message]
    let temperature: Double?
    let maxTokens: Int?
}

struct NTAIError: LocalizedError {
    let message: String

    var errorDescription: String? { message }
}
