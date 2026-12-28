import Foundation

/// A problem that can be shown to the person as it is.
struct HubError: LocalizedError, Equatable {
    let message: String
    /// What the person has to allow in System Settings, if macOS stopped SotaHub.
    let permission: Permission?

    /// The raw values are Apple's names for the pages under Privacy & Security.
    enum Permission: String {
        case appManagement = "Privacy_AppBundles"
        case filesAndFolders = "Privacy_FilesAndFolders"
    }

    init(_ message: String, permission: Permission? = nil) {
        self.message = message
        self.permission = permission
    }

    var errorDescription: String? { message }
}

/// One version of an app that can be downloaded.
struct AppRelease: Sendable, Equatable {
    let version: AppVersion
    let isPrerelease: Bool
    let fileName: String
    let download: URL
    let size: Int64
    /// The checksum GitHub calculated for the file, in lowercase hex. For SotaHub itself, the one that sota signed.
    var sha256: String
}

/// An app from the catalog, with every version made for the Mac, newest first.
struct HubApp: Sendable, Equatable, Identifiable {
    /// The name of the repository.
    let id: String
    let name: String
    let summary: String
    let icon: URL
    let page: URL
    /// The picture and the downloads need the sign-in.
    let isPrivate: Bool
    let releases: [AppRelease]

    var newestStable: AppRelease? { releases.first { !$0.isPrerelease } }

    /// Nil when the newest version of all is a finished one, because then there is no beta to try.
    var newestBeta: AppRelease? { releases.first.flatMap { $0.isPrerelease ? $0 : nil } }

    func release(_ version: String) -> AppRelease? { releases.first { $0.version.text == version } }
}

/// Which version the person wants to have.
enum VersionChoice: Hashable, Sendable {
    case newestStable
    /// The newest version of all, including GitHub pre-releases.
    case newestBeta
    /// This version and no other, so it is never updated by itself.
    case stay(String)

    var isFixed: Bool { if case .stay = self { true } else { false } }

    func release(of app: HubApp) -> AppRelease? {
        switch self {
        case .newestStable: app.newestStable
        case .newestBeta: app.releases.first
        case .stay(let version): app.release(version)
        }
    }
}

/// What is on this Mac. The release is nil when it matches none of the known ones, for example a copy built by hand.
struct InstalledApp: Sendable, Equatable {
    let location: URL
    let release: AppRelease?
}

/// What the big button of an app does right now.
enum NextStep: Equatable {
    /// The chosen version doesn't exist (yet).
    case nothing
    case install(AppRelease)
    case update(AppRelease)
    /// The installed version is newer than the chosen one.
    case goBack(AppRelease)
    case open

    init(app: HubApp, installed: InstalledApp?, choice: VersionChoice) {
        guard let wanted = choice.release(of: app) else {
            self = installed == nil ? .nothing : .open
            return
        }
        guard let installed else {
            self = .install(wanted)
            return
        }
        guard let current = installed.release else {
            self = .update(wanted)
            return
        }
        self = current.version < wanted.version ? .update(wanted) : wanted.version < current.version ? .goBack(wanted) : .open
    }

    var release: AppRelease? {
        switch self {
        case .install(let release), .update(let release), .goBack(let release): release
        case .nothing, .open: nil
        }
    }

    /// The update that may happen without asking. It only moves forward, and never replaces a copy that matches no
    /// known release: that could be a version built by hand.
    func automaticUpdate(for installed: InstalledApp?, choice: VersionChoice) -> AppRelease? {
        guard case .update(let release) = self, installed?.release != nil, !choice.isFixed else { return nil }
        return release
    }
}
