import Foundation

/// Removes SotaHub from this Mac, with everything it keeps. Dragging it to the Trash would leave its settings and the
/// GitHub sign-in behind.
struct Removal: Sendable {
    let installer: Installer
    let login: GitHubLogin
    /// The app that is running now.
    let running: AppBundle
    /// What SotaHub and macOS keep for it.
    let traces: [URL]

    /// - Parameters:
    ///   - support: SotaHub's own folder, with the settings.
    ///   - library: The person's Library folder. macOS makes the files for each app in there, and not always all of them.
    static func traces(of identifier: String, support: URL, library: URL = .libraryDirectory) -> [URL] {
        [support] + [
            "Caches/\(identifier)", "HTTPStorages/\(identifier)", "HTTPStorages/\(identifier).binarycookies",
            "Preferences/\(identifier).plist", "Saved Application State/\(identifier).savedState",
        ].map { library.appending(path: $0) }
    }

    /// Stops at the first problem, with SotaHub still in place. Afterwards the running copy has to quit.
    /// - Parameters:
    ///   - apps: The installed apps that go too.
    ///   - process: The files are deleted when this process has ended, because a running app writes some of them again.
    func run(with apps: [AppBundle], after process: Int32 = ProcessInfo.processInfo.processIdentifier) async throws {
        guard !running.isTranslocated else {
            throw HubError("Move SotaHub to your Applications folder first, and open it from there.")
        }
        for app in apps { try await installer.moveToTrash(app) }

        let files = FileManager.default
        let folder: URL
        do {
            folder = try files.url(
                for: .itemReplacementDirectory, in: .userDomainMask, appropriateFor: running.location, create: true)
        } catch {
            throw AppBundle.cannotChange(running.name, error)
        }
        // Moving is one step, so SotaHub is never half deleted. It also shows now whether macOS allows it.
        let moved = AppBundle(location: folder.appending(path: running.location.lastPathComponent, directoryHint: .isDirectory))
        do {
            try files.moveItem(at: running.location, to: moved.location)
            try Self.delete([folder] + traces, of: moved.identifier ?? "", after: process)
        } catch {
            try? files.moveItem(at: moved.location, to: running.location)
            // Only removes an empty folder, so never SotaHub itself.
            rmdir(folder.path)
            throw AppBundle.cannotChange(running.name, error)
        }
        await login.signOut()
    }

    /// Starts a small script that outlives SotaHub. Besides the files, it clears what macOS remembers: the permissions
    /// in System Settings, and the preferences, which macOS would otherwise write back from its memory.
    private static func delete(_ items: [URL], of identifier: String, after process: Int32) throws {
        let script = Process()
        script.executableURL = URL(filePath: "/bin/sh")
        script.arguments = ["-c", """
            while /bin/kill -0 "$1"; do /bin/sleep 0.2; done
            if [ -n "$2" ]; then
                /usr/bin/tccutil reset All "$2"
                /usr/bin/defaults delete "$2"
            fi
            shift 2
            /bin/rm -rf -- "$@"
            """, "sh", String(process), identifier] + items.map(\.path)
        script.currentDirectoryURL = URL(filePath: "/")
        script.standardInput = FileHandle.nullDevice
        script.standardOutput = FileHandle.nullDevice
        script.standardError = FileHandle.nullDevice
        try script.run()
    }
}
