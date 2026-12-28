import AppKit
import Observation

/// Everything the window shows: the apps, and SotaHub itself.
@MainActor @Observable final class HubModel {
    private static let owner = "sotadevop"
    private static let repo = "sota-hub"
    // Names the GitHub App "SotaHub by sota" in the sign-in. It is public, not a secret.
    private static let gitHubClientID = "Iv23liDkQHncsbwcU7yE"

    private(set) var apps: [AppModel] = []
    private(set) var problem: HubError?
    private(set) var isRefreshing = false
    private(set) var hasLoaded = false
    let own: OwnModel
    var search = ""

    private let catalog: Catalog
    private let tools: AppModel.Tools

    init() {
        let github = GitHub(session: GitHub.makeSession())
        let folder = URL.applicationSupportDirectory.appending(path: "SotaHub", directoryHint: .isDirectory)
        let login = GitHubLogin(github: github, store: KeychainStore(service: "SotaHub GitHub sign-in"), clientID: Self.gitHubClientID)
        let packages = PackageLoader(downloader: Downloader(session: github.session))
        let control = MacAppControl()
        let installer = Installer(packages: packages, control: control, folders: Installer.standardFolders)
        let settings = Settings(file: folder.appending(path: "settings.json"))
        let running = AppBundle(location: Bundle.main.bundleURL)

        catalog = Catalog(github: github, owner: Self.owner, ownRepo: Self.repo)
        tools = AppModel.Tools(
            installer: installer, control: control, github: github, login: login, settings: settings)
        own = OwnModel(
            update: SelfUpdate(catalog: catalog, signature: .sota, login: login, packages: packages, control: control, running: running),
            removal: Removal(
                installer: installer, login: login, running: running,
                traces: Removal.traces(of: Bundle.main.bundleIdentifier ?? "", support: folder)),
            login: login, settings: settings, handover: folder.appending(path: "sign-in-handover.json"))
    }

    var shown: [AppModel] {
        search.isEmpty ? apps : apps.filter {
            $0.app.name.localizedStandardContains(search) || $0.app.summary.localizedStandardContains(search)
        }
    }

    /// Checks when SotaHub opens and then every hour, for as long as the window is there.
    func run() async {
        own.reloadApps = { [weak self] in
            // A check that is already running still uses the old sign-in.
            while self?.isRefreshing == true { try? await Task.sleep(for: .milliseconds(100)) }
            await self?.refresh()
        }
        own.beforeQuit = { [weak self] in
            // Quitting now would break off what another app is doing.
            for app in self?.apps ?? [] { await app.finish() }
        }
        await own.start()
        while !Task.isCancelled {
            await refresh()
            try? await Task.sleep(for: .seconds(3600))
        }
    }

    func refresh() async {
        guard !isRefreshing else { return }
        isRefreshing = true
        defer { isRefreshing = false }
        do {
            let found = try await load()
            apps = found.map { app in
                let model = apps.first { $0.id == app.id } ?? AppModel(app: app, tools: tools)
                model.refresh(app)
                return model
            }
            problem = nil
            hasLoaded = true
            for app in apps { app.updateByItself() }
        } catch {
            problem = error as? HubError ?? HubError(error.localizedDescription)
        }
        // Also when the list didn't load: a new SotaHub may be what fixes that.
        await own.check(quiet: problem != nil)
    }

    private func load() async throws -> [HubApp] {
        do {
            return try await catalog.load(token: tools.login.token())
        } catch is SignInEnded {
            try await tools.login.endSignIn()
            return try await catalog.load(token: nil)
        }
    }
}
