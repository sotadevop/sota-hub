import Foundation
import Testing
@testable import SotaHub

extension WithGitHub {
    @Suite struct CatalogTests {
        private let fake = FakeGitHub()
        private var catalog: Catalog { Catalog(github: fake.github, owner: "sotadevop", ownRepo: "sota-hub") }

        @Test func showsEveryRepoThatHasSomethingForTheMac() async throws {
            fake.publish([
                .init(name: "ssh-edit", releases: [
                    .init(tag: "v1.0.0", files: [.init(name: "SHA256SUMS.txt"), .init(name: "SSHEdit.dmg")]),
                    .init(tag: "v1.1.0-beta.1", isPrerelease: true, files: [.init(name: "SSHEdit.dmg")]),
                    .init(tag: "v1.0.1", files: [.init(name: "SSHEdit.dmg")]),
                    // None of these can be offered.
                    .init(tag: "v9.0.0", isDraft: true, files: [.init(name: "SSHEdit.dmg")]),
                    .init(tag: "v9.0.1", files: [.init(name: "SSHEdit.dmg", hasDigest: false)]),
                    .init(tag: "v9.0.2", files: [.init(name: "SSHEdit.exe")]),
                    .init(tag: "nightly", files: [.init(name: "SSHEdit.dmg")]),
                    .init(tag: "v9.0.3", files: [.init(name: "../SSHEdit.dmg")]),
                ]),
                .init(name: "group-launcher", releases: [.init(tag: "v1.0.0", files: [.init(name: "GroupLauncher.exe")])]),
                .init(name: "castle-quest"),
                .init(name: "sota-hub", releases: [.init(tag: "v1.0.0", files: [.init(name: "SotaHub.dmg")])]),
                .init(name: "sota-hub-old", isPrivate: true, releases: [.init(tag: "v0.5.0", files: [.init(name: "SotaHub.dmg")])]),
                .init(name: "secret-app", isPrivate: true, releases: [
                    .init(tag: "v0.3.0", files: [.init(name: "SecretApp.exe"), .init(name: "Helper.dmg"), .init(name: "SecretApp.dmg")]),
                ]),
            ])

            let open = try await catalog.load(token: nil)
            #expect(open.map(\.name) == ["SSHEdit"])
            #expect(open[0].releases.map(\.version.text) == ["1.1.0-beta.1", "1.0.1", "1.0.0"])
            #expect(open[0].summary == "About ssh-edit")
            #expect(open[0].releases[0].download.host() == "github.com")

            let all = try await catalog.load(token: "secret")
            #expect(all.map(\.name) == ["SecretApp", "SSHEdit"])
            #expect(all[0].isPrivate)
            #expect(all[0].releases[0].download.host() == "api.github.com")
            #expect(fake.requests(to: "secret-app/releases").allSatisfy { $0.token == "Bearer secret" })
        }

        @Test func readsEveryPage() async throws {
            fake.publish([.init(name: "app")])
            fake.answer("https://api.github.com/repos/sotadevop/app/releases") { request in
                let isFirst = request.url!.query()!.hasSuffix("&page=1")
                let versions = isFirst ? (1...100).map { "1.0.\($0)" } : ["0.9.0"]
                let releases = versions.map { FakeGitHub.Release(tag: $0, files: [.init(name: "App.dmg")]).json }
                return .init(body: Data("[\(releases.joined(separator: ","))]".utf8))
            }
            let releases = try await catalog.load(token: nil)[0].releases
            #expect(releases.count == 101)
            #expect(releases.last?.version.text == "0.9.0")
        }

        @Test func showsPublicAppsWhenTheTokenCannotListPrivateOnes() async throws {
            fake.publish([.init(name: "app", releases: [.init(tag: "v1.0.0", files: [.init(name: "App.dmg")])])])
            fake.answer("https://api.github.com/user/installations", json: "{}", status: 403)
            #expect(try await catalog.load(token: "secret").map(\.name) == ["App"])
        }

        @Test func explainsWhatWentWrong() async throws {
            fake.answer("https://api.github.com/users/sotadevop/repos") { _ in .init(status: 403, headers: ["x-ratelimit-remaining": "0"]) }
            await #expect(throws: HubError("GitHub allows only a limited number of checks per hour. Try again later.")) { try await catalog.load(token: nil) }
            fake.answer("https://api.github.com/users/sotadevop/repos", json: "", status: 502)
            await #expect(throws: GitHub.unreachable) { try await catalog.load(token: nil) }
            fake.answer("https://api.github.com/users/sotadevop/repos", json: "", status: 401)
            await #expect(throws: SignInEnded.self) { try await catalog.load(token: "old") }
            await #expect(throws: HubError.self) { try await catalog.ownReleases() }
        }
    }
}
