import Foundation

/// Replaces SotaHub with a newer version of itself. macOS lets a running app be moved, so the new version takes its
/// place and is started, and then this one quits.
struct SelfUpdate: Sendable {
    let catalog: Catalog
    /// Knows whether a new version really comes from sota.
    let signature: ReleaseSignature
    let login: GitHubLogin
    let packages: PackageLoader
    let control: any AppControl
    /// The app that is running now. It is updated where it is.
    let running: AppBundle

    /// The newest finished version with its signed checksum, or nil when this one is the newest.
    func find() async throws -> AppRelease? {
        guard let version = running.version,
              var newest = try await catalog.ownReleases().first(where: { !$0.isPrerelease }), newest.version > version else { return nil }
        guard let list = try await catalog.file(ReleaseSignature.listName, nextTo: newest),
              let signed = try await catalog.file(ReleaseSignature.signatureName, nextTo: newest),
              let checksum = signature.checksum(of: newest.fileName, version: newest.version, list: list, signature: signed) else {
            throw HubError("SotaHub \(newest.version) on GitHub isn't signed by sota, so it wasn't installed. Ask sota before you install it by hand.")
        }
        newest.sha256 = checksum
        return newest
    }

    /// Downloads and checks the new version. Nothing is replaced yet.
    func load(_ release: AppRelease, progress: @escaping @Sendable (Int64) -> Void) async throws -> PackageLoader.Package {
        guard !running.isTranslocated else {
            throw HubError("Move SotaHub to your Applications folder first, and open it from there.")
        }
        return try await packages.load(release, for: running.location, token: nil, progress: progress)
    }

    /// Swaps the apps and starts the new version. If that fails, the old version is put back. Afterwards the running
    /// copy has to quit.
    /// - Parameter handover: The file that takes the sign-in to the new version.
    func swapAndStart(_ package: PackageLoader.Package, handover: URL) async throws {
        defer { package.discard() }
        guard package.app.identifier == running.identifier else { throw HubError("The new version isn't SotaHub.") }
        try await login.handOver(to: handover)
        do {
            try await running.replace(with: package.app, previousTo: package.folder) { try await control.open(running) }
        } catch {
            await login.takeOver(from: handover)
            throw error
        }
    }
}
