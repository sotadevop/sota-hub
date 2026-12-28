import AppKit

struct MacAppControl: AppControl {
    @MainActor func quit(_ app: AppBundle) async throws -> Bool {
        guard let identifier = app.identifier else { return false }
        let path = app.location.resolvingSymlinksInPath().path
        let running = NSRunningApplication.runningApplications(withBundleIdentifier: identifier)
            .filter { $0.bundleURL?.resolvingSymlinksInPath().path == path }
        guard !running.isEmpty else { return false }

        // The same as choosing Quit, so an app can still ask whether to save something.
        for copy in running { copy.terminate() }
        for _ in 0..<60 {
            if running.allSatisfy(\.isTerminated) { return true }
            try await Task.sleep(for: .milliseconds(250))
        }
        throw HubError("\(app.name) is still open. Quit it and try again.")
    }

    @MainActor func open(_ app: AppBundle) async throws {
        let configuration = NSWorkspace.OpenConfiguration()
        // Otherwise macOS brings the old SotaHub to the front instead of starting the new one.
        configuration.createsNewApplicationInstance = app.identifier == Bundle.main.bundleIdentifier
        do {
            _ = try await NSWorkspace.shared.openApplication(at: app.location, configuration: configuration)
        } catch {
            throw HubError("\(app.name) couldn't be opened: \(error.localizedDescription)")
        }
    }
}
