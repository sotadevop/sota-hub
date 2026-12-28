import Foundation
import Testing
@testable import SotaHub

extension WithGitHub {
    /// Installs real apps from real disk images, into a folder of its own instead of Applications.
    @Suite struct InstallerTests {
        private let fake = FakeGitHub()
        private let control = FakeControl()
        private let folder: TestFolder
        private let applications: URL
        private let installer: Installer

        init() throws {
            folder = try TestFolder()
            applications = try folder.make("Applications")
            installer = Installer(
                packages: PackageLoader(downloader: Downloader(session: fake.github.session)), control: control, folders: [applications])
        }

        private func publish(_ releases: FakeGitHub.Release..., isPrivate: Bool = false) async throws -> HubApp {
            fake.publish([.init(name: "sample", isPrivate: isPrivate, releases: releases)])
            return try #require(try await Catalog(github: fake.github, owner: "sotadevop", ownRepo: "sota-hub").load(token: "secret").first)
        }

        private func install(_ app: HubApp, _ version: String) async throws -> Receipt? {
            try await installer.install(app, #require(app.release(version)), token: "secret") { _ in }
        }

        /// Nothing but the app itself may stay behind.
        private var files: [String] { (try? FileManager.default.contentsOfDirectory(atPath: applications.path)) ?? [] }

        @Test func installsUpdatesAndGoesBack() async throws {
            let app = try await publish(Sample.release("v1.0.0", app: "Sample"), Sample.release("v1.1.0", app: "Sample"))
            #expect(installer.findInstalled(app, receipt: nil) == nil)

            for version in ["1.0.0", "1.1.0", "1.0.0"] {
                let receipt = try await install(app, version)
                #expect(receipt?.version == version)
                #expect(installer.findInstalled(app, receipt: receipt)?.release == app.release(version))
                // Also without the receipt, like an app that was installed by hand.
                #expect(installer.findInstalled(app, receipt: nil)?.release == app.release(version))
                let bundle = AppBundle(location: applications.appending(path: "Sample.app"))
                #expect(bundle.isIntact)
                #expect(bundle.version?.text == version)
                #expect(files == ["Sample.app"])
            }
            #expect(control.opened.isEmpty)
            #expect(fake.requests(to: "/download/").allSatisfy { $0.token == nil })
        }

        @Test func tellsBetasApartThatHaveTheSameVersionInside() async throws {
            let app = try await publish(
                Sample.release("v1.1.0-beta.1", app: "Sample", inside: "1.1.0", isPrerelease: true),
                Sample.release("v1.1.0-beta.2", app: "Sample", inside: "1.1.0", isPrerelease: true))
            let receipt = try await install(app, "1.1.0-beta.1")
            #expect(installer.findInstalled(app, receipt: receipt)?.release?.version.text == "1.1.0-beta.1")

            // Replaced by hand, so the receipt is about another build.
            try FileManager.default.removeItem(at: applications.appending(path: "Sample.app"))
            try Sample.app("Sample", version: "5.0", in: applications)
            let found = installer.findInstalled(app, receipt: receipt)
            #expect(found != nil)
            #expect(found?.release == nil)
        }

        @Test func reopensAnAppThatWasOpen() async throws {
            let app = try await publish(Sample.release("v1.0.0", app: "Sample"), Sample.release("v1.1.0", app: "Sample"))
            _ = try await install(app, "1.0.0")
            control.isOpen = true
            _ = try await install(app, "1.1.0")
            #expect(control.opened == [AppVersion("1.1.0")])

            control.refusesToQuit = true
            await #expect(throws: HubError("Sample is still open.")) { try await install(app, "1.0.0") }
            #expect(installer.findInstalled(app, receipt: nil)?.release?.version.text == "1.1.0")
            #expect(files == ["Sample.app"])
        }

        @Test func keepsTheOldVersionWhenTheNewOneIsNoGood() async throws {
            let damaged = try Sample.release("v1.1.0", app: "Sample")
            let twoApps = try folder.make("two")
            try Sample.app("Sample", version: "1.2.0", in: twoApps)
            try Sample.app("Other", version: "1.2.0", in: twoApps)
            let changed = try folder.make("changed")
            let app = try Sample.app("Sample", version: "1.3.0", in: changed)
            try Data("changed".utf8).write(to: app.location.appending(path: "Contents/Info.plist"))

            let hubApp = try await publish(
                Sample.release("v1.0.0", app: "Sample"), damaged,
                .init(tag: "v1.2.0", files: [.init(name: "Sample.dmg", content: Sample.image(of: twoApps))]),
                .init(tag: "v1.3.0", files: [.init(name: "Sample.dmg", content: Sample.image(of: changed))]),
                Sample.release("v1.4.0", app: "Sample", minimumSystem: "99.0"),
                Sample.release("v1.5.0", app: "Sample", identifier: "someone.else"),
                .init(tag: "v1.6.0", files: [.init(name: "Sample.dmg")]))
            fake.answer(damaged.files[0].address) { _ in .init(body: damaged.files[0].content + Data([0])) }
            _ = try await install(hubApp, "1.0.0")

            let problems = [
                "1.1.0": "damaged or was changed", "1.2.0": "exactly one app", "1.3.0": "isn't signed properly",
                "1.4.0": "needs macOS 99.0", "1.5.0": "Another app named Sample", "1.6.0": "can't be opened",
            ]
            for (version, problem) in problems {
                let error = await #expect(throws: HubError.self) { try await install(hubApp, version) }
                #expect(error?.message.contains(problem) == true, "\(version): \(error?.message ?? "")")
                #expect(installer.findInstalled(hubApp, receipt: nil)?.release?.version.text == "1.0.0")
                #expect(files == ["Sample.app"])
            }
        }

        @Test func downloadsPrivateAppsWithTheSignInButKeepsItFromOthers() async throws {
            let release = try Sample.release("v1.0.0", app: "Sample")
            let app = try await publish(release, isPrivate: true)
            let storage = "https://storage.example/file"
            fake.answer(release.files[0].apiAddress) { _ in .init(status: 302, forward: URL(string: storage)) }
            fake.answer(storage) { _ in .init(body: release.files[0].content) }

            _ = try await install(app, "1.0.0")
            #expect(fake.requests(to: "/assets/").map(\.token) == ["Bearer secret"])
            #expect(fake.requests(to: storage).map(\.token) == [nil])
        }

        @Test func canBeCancelled() async throws {
            let app = try await publish(Sample.release("v1.0.0", app: "Sample"))
            let work = Task { try await install(app, "1.0.0") }
            work.cancel()
            await #expect(throws: CancellationError.self) { try await work.value }
            #expect(files.isEmpty)
        }

        @Test func uninstallsToTheTrash() async throws {
            let app = try await publish(Sample.release("v1.0.0", app: "Sample"))
            _ = try await install(app, "1.0.0")
            try await installer.uninstall(app)
            #expect(files.isEmpty)
            #expect(installer.findInstalled(app, receipt: nil) == nil)
        }
    }
}
