import AppKit
import SwiftUI

@main @MainActor enum Start {
    static func main() {
        // Xcode sets this for the unit tests, which run inside SotaHub.
        guard ProcessInfo.processInfo.environment["XCTestConfigurationFilePath"] != nil else { return SotaHubApp.main() }
        // No window and no Dock icon then: quitting that copy would cut off the tests, and it shouldn't touch the
        // settings and the sign-in of the real SotaHub.
        NSApplication.shared.setActivationPolicy(.prohibited)
        NSApplication.shared.run()
    }
}

struct SotaHubApp: App {
    @State private var hub = HubModel()

    var body: some Scene {
        // A single window that ends the app when it closes, like other small Mac utilities.
        Window("SotaHub", id: "main") {
            ContentView(hub: hub)
                .frame(minWidth: 480, minHeight: 320)
                .task { await hub.run() }
        }
        .defaultSize(width: 640, height: 600)
        .commands {
            CommandGroup(after: .appInfo) {
                Button("Check for Updates") { Task { await hub.refresh() } }
                    .keyboardShortcut("r")
                    .disabled(hub.isRefreshing)
            }
        }

        SwiftUI.Settings {
            SettingsView(own: hub.own)
        }
    }
}
