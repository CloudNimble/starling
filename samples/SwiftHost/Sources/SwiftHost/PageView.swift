// SPDX-License-Identifier: Apache-2.0
import AppKit

enum LoadStatus {
    case idle
    case loading
    case failed(String)
}

@MainActor
final class PageView: NSView {
    private static let frameInterval = Duration.milliseconds(33)
    private static let wheelLinePixels = 40.0

    private let session: EngineSession
    private var frameSize = CGSize.zero
    private var pending: [Input] = []
    private var pump: Task<Void, Never>?
    private var lastReport = ""
    private var loadsInFlight = 0
    private var stopRequested = false
    // Starts equal to what the window shows, so a failed first load leaves the typed address in place.
    private var lastState = PageState.noPage

    var onLoadStatus: (LoadStatus) -> Void = { _ in }
    var onState: (PageState) -> Void = { _ in }

    init(frame: NSRect, session: EngineSession) {
        self.session = session
        super.init(frame: frame)
        wantsLayer = true
        layer?.contentsGravity = .resize
        layer?.backgroundColor = Theme.bg.cgColor
        addTrackingArea(NSTrackingArea(
            rect: .zero, options: [.mouseMoved, .activeInKeyWindow, .inVisibleRect], owner: self))
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) is not supported")
    }

    // A flipped view has its origin at the top left, like the engine's CSS pixels.
    override var isFlipped: Bool { true }

    override var acceptsFirstResponder: Bool { true }

    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    func load(_ url: String) {
        startLoad(.navigate(url))
    }

    func goBack() {
        startLoad(.back)
    }

    func goForward() {
        startLoad(.forward)
    }

    func reload() {
        startLoad(.reload)
    }

    func stop() {
        guard loadsInFlight > 0 else {
            return
        }
        stopRequested = true
        session.stop()
    }

    private func startLoad(_ input: Input) {
        pending.append(input)
        // The session may have been created at another size, and the engine rejects a resize with no page.
        pending.append(.resize(width: max(1, Int(bounds.width)), height: max(1, Int(bounds.height))))
        loadsInFlight += 1
        onLoadStatus(.loading)
        startPump()
    }

    /// One engine call runs at a time. Inputs that arrive during a slow step wait in `pending`
    /// and frames are skipped, so nothing queues behind a blocking call.
    private func startPump() {
        guard pump == nil else {
            return
        }
        pump = Task { [weak self, session] in
            let clock = ContinuousClock()
            while !Task.isCancelled {
                let started = clock.now
                guard let inputs = self?.takePending() else {
                    return
                }
                let result = await session.step(inputs)
                guard let self else {
                    return
                }
                self.report(result.errors)
                self.finishLoads(inputs.count(where: \.isLoad), failure: result.loadFailure)
                if let state = result.state, state != self.lastState {
                    self.lastState = state
                    self.onState(state)
                }
                if let frame = result.frame {
                    self.show(frame)
                }
                try? await clock.sleep(until: started + PageView.frameInterval)
            }
        }
    }

    /// A step that keeps failing the same way, such as one with no page loaded, prints once.
    private func report(_ errors: [EngineError]) {
        let text = errors.map { "starling: \($0)\n" }.joined()
        if text != lastReport, !text.isEmpty {
            FileHandle.standardError.write(Data(text.utf8))
        }
        lastReport = text
    }

    private func finishLoads(_ count: Int, failure: EngineError?) {
        loadsInFlight -= count
        if count > 0, loadsInFlight == 0 {
            // A stopped load fails by design, so it is not an error to show.
            onLoadStatus(stopRequested ? .idle : failure.map { .failed($0.description) } ?? .idle)
            stopRequested = false
        }
    }

    private func takePending() -> [Input] {
        defer { pending.removeAll() }
        return pending
    }

    /// Merges an input into the newest pending one of the same kind, so a burst costs one engine call.
    private func enqueue(_ input: Input) {
        // The engine rejects input before the first navigation.
        guard pump != nil else {
            return
        }
        switch (pending.last, input) {
        case (.pointerMove, .pointerMove), (.resize, .resize):
            pending[pending.count - 1] = input
        case (.scroll(_, let oldX, let oldY), .scroll(let point, let deltaX, let deltaY)):
            pending[pending.count - 1] = .scroll(at: point, deltaX: oldX + deltaX, deltaY: oldY + deltaY)
        default:
            pending.append(input)
        }
    }

    override func setFrameSize(_ newSize: NSSize) {
        super.setFrameSize(newSize)
        let width = Int(newSize.width)
        let height = Int(newSize.height)
        if width > 0, height > 0 {
            enqueue(.resize(width: width, height: height))
        }
    }

    override func mouseDown(with event: NSEvent) {
        window?.makeFirstResponder(self)
        enqueue(.click(enginePoint(event)))
    }

    override func mouseMoved(with event: NSEvent) {
        enqueue(.pointerMove(enginePoint(event)))
    }

    override func mouseDragged(with event: NSEvent) {
        enqueue(.pointerMove(enginePoint(event)))
    }

    override func scrollWheel(with event: NSEvent) {
        // AppKit deltas say how far the content moves. DOM deltas say how far the scroll offset moves.
        let scale = event.hasPreciseScrollingDeltas ? 1 : PageView.wheelLinePixels
        enqueue(.scroll(
            at: enginePoint(event),
            deltaX: -event.scrollingDeltaX * scale,
            deltaY: -event.scrollingDeltaY * scale))
    }

    override func keyDown(with event: NSEvent) {
        guard event.modifierFlags.isDisjoint(with: [.command, .control]) else {
            super.keyDown(with: event)
            return
        }
        if let name = PageView.domKeyNames[event.keyCode] {
            enqueue(.key(name))
            return
        }
        let text = String(String.UnicodeScalarView((event.characters ?? "").unicodeScalars.filter(PageView.isText)))
        if !text.isEmpty {
            enqueue(.text(text))
        }
    }

    private static let domKeyNames: [UInt16: String] = [
        36: "Enter", 76: "Enter", 48: "Tab", 51: "Backspace", 117: "Delete",
        123: "ArrowLeft", 124: "ArrowRight", 125: "ArrowDown", 126: "ArrowUp",
    ]

    // AppKit reports function keys as private-use scalars.
    private static func isText(_ scalar: Unicode.Scalar) -> Bool {
        scalar.value >= 0x20 && scalar.value != 0x7F && !(0xF700...0xF8FF).contains(scalar.value)
    }

    /// Maps a view point to engine CSS pixels. The two differ while a frame of the old size is stretched over a resized view.
    private func enginePoint(_ event: NSEvent) -> CGPoint {
        let point = convert(event.locationInWindow, from: nil)
        guard frameSize.width > 0, frameSize.height > 0, bounds.width > 0, bounds.height > 0 else {
            return point
        }
        return CGPoint(
            x: point.x * frameSize.width / bounds.width,
            y: point.y * frameSize.height / bounds.height)
    }

    private func show(_ frame: Frame) {
        guard
            let provider = CGDataProvider(data: frame.pixels as CFData),
            let image = CGImage(
                width: frame.width,
                height: frame.height,
                bitsPerComponent: 8,
                bitsPerPixel: 32,
                bytesPerRow: frame.width * 4,
                space: CGColorSpace(name: CGColorSpace.sRGB)!,
                bitmapInfo: CGBitmapInfo(rawValue: CGImageAlphaInfo.last.rawValue),
                provider: provider,
                decode: nil,
                shouldInterpolate: true,
                intent: .defaultIntent)
        else {
            return
        }
        frameSize = CGSize(width: frame.width, height: frame.height)
        layer?.contents = image
    }
}
