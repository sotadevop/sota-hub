import Foundation

/// What only the interface part of macOS can do. SotaHub supplies the real version, the tests a fake one.
protocol AppControl: Sendable {
    /// Asks the running copies of this app to quit. Returns whether one was open, and throws if one still is.
    func quit(_ app: AppBundle) async throws -> Bool

    func open(_ app: AppBundle) async throws
}

/// Installs apps in the Applications folder, where every Mac app goes and no password is needed.
struct Installer: Sendable {
    let packages: PackageLoader
    let control: any AppControl
    /// Where apps can be, the preferred folder first.
    let folders: [URL]

    static let standardFolders = [
        URL.applicationDirectory,
        // For accounts that may not change the shared folder.
        URL.homeDirectory.appending(path: "Applications", directoryHint: .isDirectory),
    ]

    /// Finds the app also when it was installed by hand.
    func findInstalled(_ app: HubApp, receipt: Receipt?) -> InstalledApp? {
        guard let bundle = bundle(of: app) else { return nil }
        if let receipt, let release = app.release(receipt.version), receipt.fingerprint == bundle.fingerprint {
            return InstalledApp(location: bundle.location, release: release)
        }
        let version = bundle.version
        return InstalledApp(location: bundle.location, release: app.releases.first { $0.version == version })
    }

    /// Installs, updates or goes back to a version. The old version stays untouched until the new one is complete and checked.
    /// - Parameter progress: Receives the number of bytes downloaded so far.
    func install(
        _ app: HubApp, _ release: AppRelease, token: String?, progress: @escaping @Sendable (Int64) -> Void
    ) async throws -> Receipt? {
        let present = bundle(of: app)
        let target = present ?? AppBundle(location: folderForNewApps.appending(path: "\(app.name).app", directoryHint: .isDirectory))
        let package = try await packages.load(release, for: target.location, token: app.isPrivate ? token : nil, progress: progress)
        defer { package.discard() }

        if let present, present.identifier != package.app.identifier {
            throw HubError("Another app named \(app.name) is already in \(present.location.deletingLastPathComponent().path). Rename or remove it first.")
        }

        let wasOpen = if let present { try await control.quit(present) } else { false }
        do {
            try await target.replace(with: package.app, previousTo: package.folder)
        } catch {
            if wasOpen { try? await control.open(target) }
            throw error
        }
        if wasOpen { try? await control.open(target) }
        return target.fingerprint.map { Receipt(version: release.version.text, fingerprint: $0) }
    }

    /// Moves the app to the Trash, like people do by hand. Files made with it, and its settings, stay.
    func uninstall(_ app: HubApp) async throws {
        if let bundle = bundle(of: app) { try await moveToTrash(bundle) }
    }

    func moveToTrash(_ bundle: AppBundle) async throws {
        _ = try await control.quit(bundle)
        do {
            try FileManager.default.trashItem(at: bundle.location, resultingItemURL: nil)
        } catch {
            throw AppBundle.cannotChange(bundle.name, error)
        }
    }

    /// The apps that are still exactly as SotaHub installed them, so not the ones that were added or replaced by hand.
    /// Works without GitHub, because the receipts are enough to recognise them.
    func findInstalled(by receipts: [Receipt]) async -> [AppBundle] {
        let fingerprints = Set(receipts.map(\.fingerprint))
        guard !fingerprints.isEmpty else { return [] }
        return folders
            .flatMap { (try? FileManager.default.contentsOfDirectory(at: $0, includingPropertiesForKeys: nil)) ?? [] }
            .filter { $0.pathExtension == "app" }
            .map { AppBundle(location: $0) }
            .filter { $0.fingerprint.map(fingerprints.contains) ?? false }
            .sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
    }

    private func bundle(of app: HubApp) -> AppBundle? {
        folders.lazy.map { AppBundle(location: $0.appending(path: "\(app.name).app", directoryHint: .isDirectory)) }
            .first { FileManager.default.fileExists(atPath: $0.location.path) }
    }

    private var folderForNewApps: URL {
        folders.first { FileManager.default.isWritableFile(atPath: $0.path) } ?? folders.last!
    }
}
