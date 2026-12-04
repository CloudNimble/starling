// SPDX-License-Identifier: Apache-2.0
import CStarling
import Foundation

struct Frame: Sendable {
    let width: Int
    let height: Int
    /// Top-down, straight-alpha RGBA, `width * 4` bytes per row.
    let pixels: Data
}

struct EngineError: Error, CustomStringConvertible {
    let description: String
}

/// One host event for the page. Points and sizes are in viewport CSS pixels, y down.
enum Input: Sendable {
    case navigate(String)
    case back
    case forward
    case reload
    case resize(width: Int, height: Int)
    case click(CGPoint)
    case pointerMove(CGPoint)
    /// Positive deltas move the content up and left, as DOM wheel deltas do.
    case scroll(at: CGPoint, deltaX: Double, deltaY: Double)
    case text(String)
    /// A DOM key name such as `Enter`.
    case key(String)

    /// Whether the input replaces the page, so a failure belongs in the window, not the log.
    var isLoad: Bool {
        switch self {
        case .navigate, .back, .forward, .reload: true
        default: false
        }
    }
}

struct PageState: Sendable, Equatable {
    /// Empty before the first load.
    let url: String
    let title: String
    let canGoBack: Bool
    let canGoForward: Bool

    static let noPage = PageState(url: "", title: "", canGoBack: false, canGoForward: false)
}

struct StepResult: Sendable {
    let frame: Frame?
    /// Nil when the engine could not report it.
    let state: PageState?
    /// The failure of the last load in the step, if it failed.
    let loadFailure: EngineError?
    let errors: [EngineError]
}

/// One Starling page. Every engine call blocks, so the actor runs on its own queue, not the main thread.
actor EngineSession {
    private let queue = DispatchSerialQueue(label: "starling.session")
    private nonisolated(unsafe) let handle: OpaquePointer
    private var capacity: Int
    /// The engine rejects input, advance and paint until a load succeeds.
    private var hasPage = false

    nonisolated var unownedExecutor: UnownedSerialExecutor { queue.asUnownedSerialExecutor() }

    init(width: Int, height: Int) throws {
        guard let handle = starling_session_create(Int32(width), Int32(height)) else {
            throw EngineSession.lastError()
        }
        self.handle = handle
        capacity = width * height * 4
    }

    deinit {
        starling_session_destroy(handle)
    }

    /// Applies the inputs in order, runs due page work and paints. A failed input does not stop the rest.
    func step(_ inputs: [Input]) -> StepResult {
        var errors: [EngineError] = []
        var loadFailure: EngineError?
        for input in inputs where input.isLoad || hasPage {
            let failure = apply(input) != 0 ? EngineSession.lastError() : nil
            if input.isLoad {
                loadFailure = failure
                hasPage = hasPage || failure == nil
            } else if let failure {
                errors.append(EngineError(description: "\(input): \(failure)"))
            }
        }
        guard hasPage else {
            return StepResult(frame: nil, state: .noPage, loadFailure: loadFailure, errors: errors)
        }
        if starling_advance(handle) != 0 {
            errors.append(EngineError(description: "advance: \(EngineSession.lastError())"))
        }
        var state: PageState?
        var frame: Frame?
        do {
            state = try readState()
            frame = try render()
        } catch {
            errors.append(error)
        }
        return StepResult(frame: frame, state: state, loadFailure: loadFailure, errors: errors)
    }

    /// Cancels the load in flight. The engine allows this call from another thread while a load blocks.
    nonisolated func stop() {
        starling_stop(handle)
    }

    private func readState() throws(EngineError) -> PageState {
        let back = starling_can_go_back(handle)
        let forward = starling_can_go_forward(handle)
        guard back >= 0, forward >= 0 else {
            throw EngineSession.lastError()
        }
        return PageState(
            url: try readText(starling_url), title: try readText(starling_title),
            canGoBack: back == 1, canGoForward: forward == 1)
    }

    private func readText(
        _ read: (OpaquePointer?, UnsafeMutablePointer<CChar>?, Int, UnsafeMutablePointer<Int>?) -> Int32
    ) throws(EngineError) -> String {
        var length = 0
        var buffer = [CChar](repeating: 0, count: 1024)
        if read(handle, &buffer, buffer.count, &length) != 0 {
            // A failed call still reports the length, so one larger buffer is enough.
            guard length >= buffer.count else {
                throw EngineSession.lastError()
            }
            buffer = [CChar](repeating: 0, count: length + 1)
            guard read(handle, &buffer, buffer.count, &length) == 0 else {
                throw EngineSession.lastError()
            }
        }
        return String(decoding: buffer.prefix(length).map { UInt8(bitPattern: $0) }, as: UTF8.self)
    }

    private func apply(_ input: Input) -> Int32 {
        switch input {
        case .navigate(let url):
            starling_navigate(handle, url)
        case .back:
            starling_back(handle)
        case .forward:
            starling_forward(handle)
        case .reload:
            starling_reload(handle)
        case .resize(let width, let height):
            starling_resize(handle, Int32(width), Int32(height))
        case .click(let point):
            starling_click(handle, point.x, point.y)
        case .pointerMove(let point):
            starling_pointer_move(handle, point.x, point.y)
        case .scroll(let point, let deltaX, let deltaY):
            starling_scroll(handle, point.x, point.y, deltaX, deltaY)
        case .text(let text):
            starling_type_text(handle, text)
        case .key(let name):
            starling_press_key(handle, name)
        }
    }

    private func render() throws(EngineError) -> Frame {
        var width: Int32 = 0
        var height: Int32 = 0
        // The engine reports the frame size even when the buffer is too small, so one retry is enough.
        for _ in 0..<2 {
            var pixels = Data(count: capacity)
            let status = pixels.withUnsafeMutableBytes { buffer in
                starling_render(handle, buffer.bindMemory(to: UInt8.self).baseAddress, buffer.count, &width, &height)
            }
            let needed = Int(width) * Int(height) * 4
            if status == 0 {
                pixels.count = needed
                return Frame(width: Int(width), height: Int(height), pixels: pixels)
            }
            guard needed > capacity else {
                throw EngineSession.lastError()
            }
            capacity = needed
        }
        throw EngineSession.lastError()
    }

    // The engine keeps the last error per thread. Call this before any suspension point,
    // while still on the thread that made the failing call.
    private static func lastError() -> EngineError {
        EngineError(description: starling_last_error().map { String(cString: $0) } ?? "unknown engine failure")
    }
}
