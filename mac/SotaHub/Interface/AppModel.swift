import AppKit
import Observation

/// One app in the list: what it shows and what its buttons do.
@MainActor @Observable final class AppModel: Identifiable {
    struct Tools {
        let installer: Installer
        let control: any AppControl
        let github: GitHub
        let login: GitHubLogin
        let settings: Settings
    }

    let id: String
    private(set) var app: HubApp
    private(set) var installed: InstalledApp?
    private(set) var icon: NSImage?
    private(set) var error: HubError?
    private(set) var download: Download?
    private(set) var isBusy = false
    private var record: AppRecord
    @ObservationIgnored private let tools: Tools
    @ObservationIgnored private var work: Task<Void, Never>?

    struct Download {
        let release: AppRelease
        var bytes: Int64 = 0

        var fraction: Double { min(1, Double(bytes) / Double(max(1, release.size))) }
    }

    init(app: HubApp, tools: Tools) {
        id = app.id
        self.app = app
        self.tools = tools
        record = tools.settings[app.id]
    }

    var next: NextStep { NextStep(app: app, installed: installed, choice: record.choice) }

    var status: String {
        if let download { return "\(installed == nil ? "Installing" : "Changing to") \(download.release.version)" }
        guard let installed else {
            return next != .nothing ? "Not installed" : app.newestStable == nil ? "Only a beta exists so far" : "This version no longer exists"
        }
        let version = installed.release.map { "Version \($0.version)" } ?? "Unknown version"
        if case .update(let release) = next { return "\(version), \(release.version) is ready" }
        return version
    }

    var choice: VersionChoice {
        get { record.choice }
        set {
            record.choice = newValue
            save()
            updateByItself()
        }
    }

    var updatesByItself: Bool {
        get { record.updatesByItself && !record.choice.isFixed }
        set {
            record.updatesByItself = newValue
            save()
            updateByItself()
        }
    }

    func refresh(_ app: HubApp) {
        self.app = app
        if !isBusy { findInstalled() }
        if icon == nil { Task { await loadIcon() } }
    }

    func updateByItself() {
        if updatesByItself, let release = next.automaticUpdate(for: installed, choice: record.choice) { install(release) }
    }

    func act() {
        if next == .open { open() } else if let release = next.release { install(release) }
    }

    func open() {
        guard let installed else { return }
        run { try await self.tools.control.open(AppBundle(location: installed.location)) }
    }

    func cancel() { work?.cancel() }

    /// Waits until this app is done with what it is doing.
    func finish() async { await work?.value }

    func uninstall() {
        run {
            try await self.tools.installer.uninstall(self.app)
            self.record.receipt = nil
            self.save()
        }
    }

    private func install(_ release: AppRelease) {
        run {
            self.download = Download(release: release)
            let progress: @Sendable (Int64) -> Void = { bytes in Task { @MainActor in self.download?.bytes = bytes } }
            let token = self.app.isPrivate ? try await self.tools.login.token() : nil
            self.record.receipt = try await self.tools.installer.install(self.app, release, token: token, progress: progress)
            self.save()
        }
    }

    /// Runs one thing at a time per app, and shows what went wrong.
    private func run(_ action: @escaping @MainActor () async throws -> Void) {
        guard !isBusy else { return }
        isBusy = true
        error = nil
        work = Task {
            do {
                try await action()
            } catch is CancellationError {
                // Cancelled by the person: back to how it was.
            } catch {
                self.error = error as? HubError ?? HubError(error.localizedDescription)
            }
            download = nil
            isBusy = false
            findInstalled()
        }
    }

    private func findInstalled() {
        installed = tools.installer.findInstalled(app, receipt: record.receipt)
    }

    private func save() {
        do {
            try tools.settings.save(record, for: app.id)
        } catch {
            self.error = HubError("Your choice couldn't be saved: \(error.localizedDescription)")
        }
    }

    private func loadIcon() async {
        let token = app.isPrivate ? try? await tools.login.token() : nil
        guard let data = try? await tools.github.data(for: app.icon, accept: "application/vnd.github.raw+json", token: token) else { return }
        icon = NSImage(data: data)
    }
}
