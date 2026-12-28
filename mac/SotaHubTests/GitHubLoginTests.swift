import CryptoKit
import Foundation
import Testing
@testable import SotaHub

extension WithGitHub {
    @Suite struct GitHubLoginTests {
        private static let tokenAddress = "https://github.com/login/oauth/access_token"
        private let fake = FakeGitHub()

        private func login(_ store: MemoryStore) -> GitHubLogin {
            GitHubLogin(github: fake.github, store: store, clientID: "the id")
        }

        private func fields(_ page: URL) -> [String: String] {
            Dictionary(uniqueKeysWithValues: URLComponents(url: page, resolvingAgainstBaseURL: false)!.queryItems!.map { ($0.name, $0.value!) })
        }

        @Test(.timeLimit(.minutes(1))) func signsInThroughTheBrowser() async throws {
            nonisolated(unsafe) var sent: [String: String] = [:]
            fake.answer(Self.tokenAddress) { request in
                sent = request.form
                return .init(body: Data(#"{"access_token":"new","refresh_token":"again","expires_in":28800}"#.utf8))
            }
            let store = MemoryStore()
            let login = login(store)
            nonisolated(unsafe) var asked: [String: String] = [:]
            try await login.signIn(newKey: "s+cret") { page in
                let fields = fields(page)
                asked = fields
                let callback = fields["redirect_uri"]!
                #expect(callback.hasPrefix("http://127.0.0.1:"))
                // What a browser and a stranger might ask for first.
                for wrong in ["/favicon.ico", "/callback?code=stolen&state=wrong"] {
                    let address = URL(string: callback.replacing("/callback", with: "") + wrong)!
                    let (_, response) = try await URLSession.shared.data(from: address)
                    #expect((response as? HTTPURLResponse)?.statusCode == 404)
                }
                let (text, _) = try await URLSession.shared.data(from: URL(string: "\(callback)?code=the%2Bcode&state=\(fields["state"]!)")!)
                #expect(String(decoding: text, as: UTF8.self).contains("go back to SotaHub"))
            }

            #expect(try await login.token() == "new")
            #expect(store.secret != nil)
            #expect(sent["code"] == "the+code")
            #expect(sent["client_id"] == "the id")
            #expect(sent["client_secret"] == "s+cret")
            #expect(sent["redirect_uri"] == asked["redirect_uri"])
            let challenge = Data(SHA256.hash(data: Data(sent["code_verifier"]!.utf8))).base64EncodedString()
            #expect(asked["code_challenge"] == challenge.replacing("+", with: "-").replacing("/", with: "_").replacing("=", with: ""))
            #expect(asked["code_challenge_method"] == "S256")
        }

        @Test(.timeLimit(.minutes(1))) func canBeDeclinedOrCancelled() async throws {
            let login = login(MemoryStore())
            await #expect(throws: HubError("The sign-in was cancelled on GitHub.")) {
                try await login.signIn(newKey: "key") { page in
                    let fields = fields(page)
                    _ = try await URLSession.shared.data(from: URL(string: "\(fields["redirect_uri"]!)?error=access_denied&state=\(fields["state"]!)")!)
                }
            }

            let (opened, open) = AsyncStream.makeStream(of: Void.self)
            let work = Task { try await login.signIn(newKey: "key") { _ in open.yield() } }
            for await _ in opened { break }
            work.cancel()
            await #expect(throws: CancellationError.self) { try await work.value }
            #expect(await !login.isSignedIn)
        }

        @Test func renewsOnceAndOnlyWhenNeeded() async throws {
            fake.answer(Self.tokenAddress, json: #"{"access_token":"new","refresh_token":"again","expires_in":28800}"#)
            #expect(try await login(MemoryStore(#"{"access":"fresh","refresh":"r","expires":9000000000}"#)).token() == "fresh")
            #expect(fake.requests(to: "access_token").isEmpty)

            let store = MemoryStore(#"{"access":"old","refresh":"r","expires":0,"key":"k"}"#)
            let login = login(store)
            async let first = login.token()
            async let second = login.token()
            #expect(try await [first, second] == ["new", "new"])
            #expect(fake.requests(to: "access_token").count == 1)
            #expect(String(decoding: store.secret!, as: UTF8.self).contains("again"))
        }

        @Test func forgetsASignInThatIsOverButNotOneThatCouldNotBeRenewed() async throws {
            let store = MemoryStore(#"{"access":"old","refresh":"r","expires":0,"key":"k"}"#)
            let login = login(store)
            fake.answer(Self.tokenAddress, json: "", status: 503)
            await #expect(throws: HubError.self) { try await login.token() }
            #expect(await login.isSignedIn)

            fake.answer(Self.tokenAddress, json: #"{"error":"bad_refresh_token"}"#)
            #expect(try await login.token() == nil)
            #expect(await !login.isSignedIn)
            // The next sign-in doesn't ask for the key again.
            #expect(await login.hasKey)
        }

        @Test func forgetsAKeyThatGitHubDoesNotAccept() async throws {
            let store = MemoryStore(#"{"access":"old","refresh":"r","expires":0,"key":"replaced"}"#)
            let login = login(store)
            fake.answer(Self.tokenAddress, json: #"{"error":"incorrect_client_credentials"}"#)
            #expect(try await login.token() == nil)
            #expect(await !login.hasKey)
            #expect(store.secret == nil)
        }

        @Test func asksForTheKeyWhenTheSignInIsFromAVersionThatHadItBuiltIn() async throws {
            let login = login(MemoryStore(#"{"access":"old","refresh":"r","expires":0}"#))
            #expect(await login.isSignedIn)
            #expect(try await login.token() == nil)
            #expect(await !login.isSignedIn)
            #expect(fake.requests(to: "access_token").isEmpty)
            await #expect(throws: HubError.self) { try await login.signIn { _ in } }
        }
    }
}
