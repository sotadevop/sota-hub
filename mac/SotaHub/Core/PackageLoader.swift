import Foundation

/// Gets the app out of a release: downloads the disk image, checks it, and copies the app next to where it will go.
struct PackageLoader: Sendable {
    /// A checked app that isn't installed yet.
    struct Package: Sendable {
        let app: AppBundle
        /// On the same disk as the place the app goes to, so that moving it there is one step.
        let folder: URL

        func discard() { try? FileManager.default.removeItem(at: folder) }
    }

    let downloader: Downloader

    func load(
        _ release: AppRelease, for target: URL, token: String?, progress: @escaping @Sendable (Int64) -> Void
    ) async throws -> Package {
        let files = FileManager.default
        let folder: URL
        do {
            try files.createDirectory(at: target.deletingLastPathComponent(), withIntermediateDirectories: true)
            folder = try files.url(
                for: .itemReplacementDirectory, in: .userDomainMask, appropriateFor: target.deletingLastPathComponent(), create: true)
        } catch {
            throw HubError("The download couldn't be saved: \(error.localizedDescription)")
        }

        do {
            let image = folder.appending(path: "download.dmg")
            try await downloader.download(release, to: image, token: token, progress: progress)
            let app = try await DiskImage.open(image) { try Self.copyApp(from: $0, to: folder, release: release) }
            try? files.removeItem(at: image)
            try Self.check(app, release: release)
            try Task.checkCancellation()
            return Package(app: app, folder: folder)
        } catch {
            try? files.removeItem(at: folder)
            if error is HubError || error is CancellationError { throw error }
            throw HubError("The download couldn't be saved: \(error.localizedDescription)")
        }
    }

    private static func copyApp(from disk: URL, to folder: URL, release: AppRelease) throws -> AppBundle {
        let items: [URL]
        do {
            items = try FileManager.default.contentsOfDirectory(at: disk, includingPropertiesForKeys: nil, options: .skipsHiddenFiles)
        } catch CocoaError.fileReadNoPermission {
            throw HubError(
                "macOS doesn't let SotaHub open the downloaded disk image. Allow it under Privacy & Security > Files & Folders in System Settings, then try again.",
                permission: .filesAndFolders)
        }
        let apps = items.filter { $0.pathExtension == "app" }
        guard apps.count == 1, let app = apps.first else {
            throw HubError("\(release.fileName) must have exactly one app in it, but it has \(apps.count).")
        }
        let copy = folder.appending(path: "new.app")
        try FileManager.default.copyItem(at: app, to: copy)
        return AppBundle(location: copy)
    }

    private static func check(_ app: AppBundle, release: AppRelease) throws {
        guard app.isIntact else {
            throw HubError("The app in \(release.fileName) isn't signed properly, so macOS wouldn't open it.")
        }
        let system = ProcessInfo.processInfo.operatingSystemVersion
        if let minimum = app.minimumSystem,
           let running = AppVersion("\(system.majorVersion).\(system.minorVersion).\(system.patchVersion)"), running < minimum {
            throw HubError("Version \(release.version) needs macOS \(minimum) or later.")
        }
    }
}
