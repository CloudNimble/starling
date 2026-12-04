// SPDX-License-Identifier: Apache-2.0
import AppKit

let pageSize = NSSize(width: 1024, height: 768)

let session: EngineSession
do {
    session = try EngineSession(width: Int(pageSize.width), height: Int(pageSize.height))
} catch {
    FileHandle.standardError.write(Data("starling: \(error)\n".utf8))
    exit(1)
}

final class AppDelegate: NSObject, NSApplicationDelegate {
    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { true }
}

let app = NSApplication.shared
let delegate = AppDelegate()
app.delegate = delegate
app.setActivationPolicy(.regular)

Theme.registerFonts()
let browser = BrowserWindow(session: session, pageSize: pageSize)
browser.window.center()
browser.window.makeKeyAndOrderFront(nil)
if CommandLine.arguments.count > 1 {
    browser.open(CommandLine.arguments[1])
} else {
    browser.editAddress()
}

app.activate()
app.run()
