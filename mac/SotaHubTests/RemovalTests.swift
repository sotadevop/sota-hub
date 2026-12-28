import Foundation
import Testing
@testable import SotaHub

@Suite struct RemovalTests {
    private let control = FakeControl()
    private let store = MemoryStore(#"{"access":"secret"}"#)
    private let folder: TestFolder
    private let applications: URL
    private let library: URL
    private let support: URL
    private let installer: Installer
    private let removal: Removal

    init() throws {
        folder = try TestFolder()
        applications = try folder.make("Applications")
        library = try folder.make("Library")
        support = library.appending(path: "Application Support/SotaHub", directoryHint: .isDirectory)
        let github = GitHub(session: GitHub.makeSession())
        installer = Installer(
            packages: PackageLoader(downloader: Downloader(session: github.session)), control: control, folders: [applications])
        removal = Removal(
            installer: installer, login: GitHubLogin(github: github, store: store, clientID: "id"),
            running: try Sample.app("SotaHub", version: "1.0.0", in: applications),
            traces: Removal.traces(of: "test.SotaHub", support: support, library: library))

        // The files of another app have to stay.
        for trace in removal.traces + [library.appending(path: "Caches/test.Other")] {
            try FileManager.default.createDirectory(at: trace, withIntermediateDirectories: true)
            try Data("content".utf8).write(to: trace.appending(path: "file"))
        }
    }

    private func files(in folder: URL) -> [String] { ((try? FileManager.default.contentsOfDirectory(atPath: folder.path)) ?? []).sorted() }

    @Test func leavesNothingBehindOnceSotaHubHasQuit() async throws {
        try Sample.app("Sample", version: "1.0.0", in: applications)
        // Stands in for SotaHub, which is still open while it removes itself.
        let process = Process()
        process.executableURL = URL(filePath: "/bin/cat")
        let input = Pipe()
        process.standardInput = input
        try process.run()

        try await removal.run(with: [], after: process.processIdentifier)
        #expect(files(in: applications) == ["Sample.app"])
        #expect(store.secret == nil)
        try await Task.sleep(for: .seconds(1))
        #expect(removal.traces.allSatisfy { FileManager.default.fileExists(atPath: $0.path) })

        try input.fileHandleForWriting.close()
        for _ in 0..<100 where removal.traces.contains(where: { FileManager.default.fileExists(atPath: $0.path) }) {
            try await Task.sleep(for: .milliseconds(100))
        }
        #expect(removal.traces.allSatisfy { !FileManager.default.fileExists(atPath: $0.path) })
        #expect(files(in: library.appending(path: "Caches")) == ["test.Other"])
    }

    @Test func takesOnlyTheAppsAlongThatSotaHubInstalled() async throws {
        let installed = try Sample.app("Installed", version: "1.0.0", in: applications)
        let replaced = try Sample.app("Replaced", version: "1.0.0", in: applications)
        let settings = Settings(file: support.appending(path: "settings.json"))
        for app in [installed, replaced] {
            let receipt = Receipt(version: "1.0.0", fingerprint: try #require(app.fingerprint))
            try settings.save(AppRecord(receipt: receipt), for: app.name)
        }
        try settings.save(AppRecord(), for: "NeverInstalled")
        try FileManager.default.removeItem(at: replaced.location)
        try Sample.app("Replaced", version: "1.0.0", content: "built by hand", in: applications)
        try Sample.app("ByHand", version: "1.0.0", in: applications)

        let apps = await installer.findInstalled(by: settings.receipts)
        #expect(apps.map(\.name) == ["Installed"])

        // While an app is still open, nothing of SotaHub is touched.
        control.refusesToQuit = true
        await #expect(throws: HubError("Installed is still open.")) { try await removal.run(with: apps) }
        #expect(files(in: applications) == ["ByHand.app", "Installed.app", "Replaced.app", "SotaHub.app"])
        #expect(store.secret != nil)

        control.refusesToQuit = false
        let ended = Process()
        ended.executableURL = URL(filePath: "/usr/bin/true")
        try ended.run()
        ended.waitUntilExit()
        try await removal.run(with: apps, after: ended.processIdentifier)
        #expect(files(in: applications) == ["ByHand.app", "Replaced.app"])
    }
}
