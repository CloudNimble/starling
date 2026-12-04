// SPDX-License-Identifier: Apache-2.0
import AppKit

/// The browser window: a toolbar, an error row that shows only after a failed load, and the page.
@MainActor
final class BrowserWindow {
    static let toolbarHeight: CGFloat = 58

    let window: NSWindow
    private let back = IconButton(icon: .back, label: "Back")
    private let forward = IconButton(icon: .forward, label: "Forward")
    private let reload = IconButton(icon: .reload, label: "Reload")
    private let address = AddressBar()
    private let error = NSTextField(labelWithString: "")
    private let errorRow = NSView()
    private let page: PageView
    private var state = PageState.noPage
    private var loading = false
    private var pageBelowToolbar = NSLayoutConstraint()
    private var pageBelowError = NSLayoutConstraint()

    init(session: EngineSession, pageSize: NSSize) {
        page = PageView(frame: NSRect(origin: .zero, size: pageSize), session: session)
        window = NSWindow(
            contentRect: NSRect(x: 0, y: 0, width: pageSize.width, height: pageSize.height + BrowserWindow.toolbarHeight),
            styleMask: [.titled, .closable, .miniaturizable, .resizable],
            backing: .buffered,
            defer: false)
        window.title = "Starling"
        window.appearance = NSAppearance(named: .darkAqua)
        window.titlebarAppearsTransparent = true
        window.backgroundColor = Theme.bg
        window.contentMinSize = NSSize(width: 360, height: 240)

        for button in [back, forward, reload] {
            button.isEnabled = false
        }

        let content = NSView()
        let toolbar = makeToolbar()
        makeErrorRow()
        for view in [toolbar, errorRow, page] {
            view.translatesAutoresizingMaskIntoConstraints = false
            content.addSubview(view)
            NSLayoutConstraint.activate([
                view.leadingAnchor.constraint(equalTo: content.leadingAnchor),
                view.trailingAnchor.constraint(equalTo: content.trailingAnchor),
            ])
        }
        pageBelowToolbar = page.topAnchor.constraint(equalTo: toolbar.bottomAnchor)
        pageBelowError = page.topAnchor.constraint(equalTo: errorRow.bottomAnchor)
        NSLayoutConstraint.activate([
            toolbar.topAnchor.constraint(equalTo: content.topAnchor),
            errorRow.topAnchor.constraint(equalTo: toolbar.bottomAnchor),
            page.bottomAnchor.constraint(equalTo: content.bottomAnchor),
        ])
        showError(nil)
        window.contentView = content

        address.onSubmit = { [unowned self] text in
            open(BrowserWindow.toURL(text))
        }
        address.onCancel = { [unowned self] in
            window.makeFirstResponder(page)
        }
        page.onLoadStatus = { [unowned self] status in
            show(status)
        }
        page.onState = { [unowned self] newState in
            state = newState
            showState()
        }
        back.onClick = { [unowned self] in page.goBack() }
        forward.onClick = { [unowned self] in page.goForward() }
        reload.onClick = { [unowned self] in
            if loading {
                page.stop()
            } else {
                page.reload()
            }
        }
    }

    func open(_ url: String) {
        window.makeFirstResponder(page)
        address.setURL(url)
        page.load(url)
    }

    func editAddress() {
        address.beginEdit()
    }

    private func show(_ status: LoadStatus) {
        switch status {
        case .idle:
            loading = false
            showError(nil)
            // A stopped first load has no page to go back to, so the typed address stays.
            if !state.url.isEmpty {
                address.setURL(state.url)
            }
        case .loading:
            loading = true
            showError(nil)
        case .failed(let message):
            loading = false
            showError(message)
        }
        reload.icon = loading ? .stop : .reload
        reload.setAccessibilityLabel(loading ? "Stop" : "Reload")
        reload.isEnabled = loading || !state.url.isEmpty
    }

    private func showState() {
        back.isEnabled = state.canGoBack
        forward.isEnabled = state.canGoForward
        reload.isEnabled = loading || !state.url.isEmpty
        // During a load the bar keeps the address the user asked for.
        if !loading {
            address.setURL(state.url)
        }
        let title = state.title.trimmingCharacters(in: .whitespacesAndNewlines)
        window.title = title.isEmpty ? state.url : title
    }

    private func showError(_ message: String?) {
        error.stringValue = message ?? ""
        errorRow.isHidden = message == nil
        pageBelowError.isActive = false
        pageBelowToolbar.isActive = false
        (message == nil ? pageBelowToolbar : pageBelowError).isActive = true
    }

    private func makeToolbar() -> NSView {
        let toolbar = NSView()
        var leading = toolbar.leadingAnchor
        var gap: CGFloat = 16
        for view in [back, forward, reload, address] {
            toolbar.addSubview(view)
            NSLayoutConstraint.activate([
                view.leadingAnchor.constraint(equalTo: leading, constant: view === address ? 14 : gap),
                view.centerYAnchor.constraint(equalTo: toolbar.centerYAnchor),
            ])
            leading = view.trailingAnchor
            gap = 2
        }
        NSLayoutConstraint.activate([
            address.trailingAnchor.constraint(equalTo: toolbar.trailingAnchor, constant: -16),
            toolbar.heightAnchor.constraint(equalToConstant: BrowserWindow.toolbarHeight),
        ])
        return toolbar
    }

    private func makeErrorRow() {
        error.font = Theme.mono(12)
        error.textColor = Theme.err
        error.lineBreakMode = .byTruncatingTail
        error.translatesAutoresizingMaskIntoConstraints = false
        error.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        errorRow.addSubview(error)
        NSLayoutConstraint.activate([
            error.leadingAnchor.constraint(equalTo: errorRow.leadingAnchor, constant: 16),
            error.trailingAnchor.constraint(equalTo: errorRow.trailingAnchor, constant: -16),
            error.topAnchor.constraint(equalTo: errorRow.topAnchor, constant: 8),
            error.bottomAnchor.constraint(equalTo: errorRow.bottomAnchor, constant: -8),
        ])
    }

    // Text without a scheme is taken as an https address. Absolute file paths become file URLs.
    private static func toURL(_ text: String) -> String {
        let lower = text.lowercased()
        if lower.hasPrefix("http://") || lower.hasPrefix("https://") || lower.hasPrefix("file://") {
            return text
        }
        if text.hasPrefix("/") {
            return URL(fileURLWithPath: text).absoluteString
        }
        return "https://" + text
    }
}
