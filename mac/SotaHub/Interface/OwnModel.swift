import AppKit
import Observation

/// SotaHub itself: the GitHub sign-in, its own updates and its removal.
@MainActor @Observable final class OwnModel {
    enum Step: Equatable {
        case idle, signingIn, removing
        case loading(AppRelease)
        /// The new version is there. SotaHub restarts as soon as the other apps are done.
        case restarting(AppRelease)
    }

    private(set) var isSignedIn = false
    private(set) var hasKey = false
    private(set) var ready: AppRelease?
    private(set) var step = Step.idle
    private(set) var bytes: Int64 = 0
    private(set) var error: HubError?

    @ObservationIgnored var reloadApps: @MainActor () async -> Void = {}
    @ObservationIgnored var beforeQuit: @MainActor () async -> Void = {}
    @ObservationIgnored private let update: SelfUpdate
    @ObservationIgnored private let removal: Removal
    @ObservationIgnored private let login: GitHubLogin
    @ObservationIgnored private let settings: Settings
    @ObservationIgnored private let handover: URL
    @ObservationIgnored private var work: Task<Void, Never>?

    init(update: SelfUpdate, removal: Removal, login: GitHubLogin, settings: Settings, handover: URL) {
        self.update = update
        self.removal = removal
        self.login = login
        self.settings = settings
        self.handover = handover
    }

    var version: String { update.running.version?.text ?? "" }

    func start() async {
        await login.takeOver(from: handover)
        await readLogin()
    }

    /// - Parameter quiet: Leaves out problems, for when the window already says that GitHub can't be reached.
    func check(quiet: Bool) async {
        guard step == .idle else { return }
        do {
            ready = try await update.find()
            error = nil
        } catch {
            self.error = quiet ? nil : error as? HubError ?? HubError(error.localizedDescription)
        }
        await readLogin()
    }

    private func readLogin() async {
        isSignedIn = await login.isSignedIn
        hasKey = await login.hasKey
    }

    /// - Parameter key: Nil when it was given before.
    func signIn(key: String? = nil) {
        run(.signingIn) {
            try await self.login.signIn(newKey: key) { page in
                guard await MainActor.run(body: { NSWorkspace.shared.open(page) }) else { throw HubError("macOS couldn't open your browser.") }
            }
            await self.readLogin()
            // The browser is in front now, so bring the person back.
            NSApp.activate()
            Task { await self.reloadApps() }
        }
    }

    func signOut() async {
        cancel()
        await login.signOut()
        await readLogin()
        error = nil
    }

    func updateItself() {
        guard let release = ready else { return }
        bytes = 0
        run(.loading(release)) {
            let package = try await self.update.load(release) { bytes in Task { @MainActor in self.bytes = bytes } }
            self.step = .restarting(release)
            await self.beforeQuit()
            try await self.update.swapAndStart(package, handover: self.handover)
            NSApp.terminate(nil)
        }
    }

    /// The apps that would go with SotaHub, if the person wants that.
    func installedApps() async -> [AppBundle] { await removal.installer.findInstalled(by: settings.receipts) }

    /// Removes SotaHub and these apps from this Mac, and quits.
    func remove(with apps: [AppBundle]) {
        run(.removing) {
            await self.beforeQuit()
            do {
                try await self.removal.run(with: apps)
            } catch {
                // Some of the apps may be gone already.
                await self.reloadApps()
                throw error
            }
            NSApp.terminate(nil)
        }
    }

    func cancel() { work?.cancel() }

    private func run(_ step: Step, _ action: @escaping @MainActor () async throws -> Void) {
        guard self.step == .idle else { return }
        self.step = step
        error = nil
        work = Task {
            do {
                try await action()
            } catch is CancellationError {
                // Cancelled by the person: back to how it was.
            } catch {
                self.error = error as? HubError ?? HubError(error.localizedDescription)
                // GitHub may have refused the key.
                await self.readLogin()
            }
            self.step = .idle
        }
    }
}
