import Foundation
import Testing
@testable import SotaHub

extension WithGitHub {
    @Suite struct SelfUpdateTests {
        private let fake = FakeGitHub()
        private let control = FakeControl()
        private let store = MemoryStore(#"{"access":"secret"}"#)
        private let folder: TestFolder
        private let handover: URL
        private let login: GitHubLogin
        private let update: SelfUpdate

        init() throws {
            folder = try TestFolder()
            handover = folder.url.appending(path: "support/handover.json")
            login = GitHubLogin(github: fake.github, store: store, clientID: "id")
            update = SelfUpdate(
                catalog: Catalog(github: fake.github, owner: "sotadevop", ownRepo: "sota-hub"), login: login,
                packages: PackageLoader(downloader: Downloader(session: fake.github.session)), control: control,
                running: try Sample.app("SotaHub", version: "1.0.0", in: folder.make("Applications")))
            fake.publish([.init(name: "sota-hub", releases: [
                .init(tag: "v3.0.0-beta.1", isPrerelease: true, files: [.init(name: "SotaHub.dmg")]),
                // Released before the Mac app existed.
                .init(tag: "v2.1.0", files: [.init(name: "SotaHub.exe")]),
                try Sample.release("v2.0.0", app: "SotaHub"),
            ])])
        }

        @Test func replacesItselfAndTakesTheSignInAlong() async throws {
            let release = try #require(try await update.find())
            #expect(release.version.text == "2.0.0")

            let package = try await update.load(release) { _ in }
            #expect(update.running.version?.text == "1.0.0")
            try await update.swapAndStart(package, handover: handover)
            #expect(update.running.version?.text == "2.0.0")
            #expect(control.opened == [AppVersion("2.0.0")])
            #expect(try FileManager.default.contentsOfDirectory(atPath: folder.url.appending(path: "Applications").path) == ["SotaHub.app"])

            // Only this account can read the file, and it is gone once the new version has it.
            #expect(store.secret == nil)
            #expect(try FileManager.default.attributesOfItem(atPath: handover.path)[.posixPermissions] as? Int == 0o600)
            let newStore = MemoryStore()
            let newLogin = GitHubLogin(github: fake.github, store: newStore, clientID: "id")
            await newLogin.takeOver(from: handover)
            #expect(try await newLogin.token() == "secret")
            #expect(newStore.secret != nil)
            #expect(!FileManager.default.fileExists(atPath: handover.path))
        }

        @Test func staysWhenTheNewVersionDoesNotStart() async throws {
            let package = try await update.load(#require(try await update.find())) { _ in }
            control.failsToOpen = true
            await #expect(throws: HubError.self) { try await update.swapAndStart(package, handover: handover) }
            #expect(update.running.version?.text == "1.0.0")
            #expect(update.running.isIntact)
            #expect(try await login.token() == "secret")
            #expect(store.secret != nil)
            #expect(!FileManager.default.fileExists(atPath: handover.path))
        }

        @Test func needsNoSignIn() async throws {
            await login.signOut()
            _ = try await update.load(#require(try await update.find())) { _ in }.discard()
            #expect(fake.requests(to: "sota-hub").allSatisfy { $0.token == nil })
        }
    }
}
