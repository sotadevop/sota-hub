import CryptoKit
import Foundation

/// Keeps one secret safe. SotaHub uses the keychain, the tests use memory.
protocol SecretStore: Sendable {
    func read() -> Data?
    func save(_ secret: Data) throws
    func delete()
}

/// Signs in to GitHub in the person's own browser, so SotaHub never sees the password. GitHub sends the browser back
/// to this Mac with a code, and SotaHub exchanges that code for a token. The verifier (PKCE) proves that the same
/// SotaHub that started the sign-in also finishes it, so a stolen code is worthless.
///
/// Only sota needs this, for private apps. GitHub also asks for the client secret of the GitHub App, called the key here.
/// It isn't in SotaHub, because everybody could read it there. sota gives it once, and it is kept with the sign-in.
actor GitHubLogin {
    private struct SavedLogin: Codable {
        var access: String?
        var refresh: String?
        var expires: Date?
        /// SotaHub 0.5 and older had the key built in and didn't save it.
        var key: String?
    }

    private struct Answer: Decodable {
        let accessToken: String?
        let refreshToken: String?
        let expiresIn: Double?
        let error: String?

        enum CodingKeys: String, CodingKey {
            case accessToken = "access_token", refreshToken = "refresh_token", expiresIn = "expires_in", error
        }
    }

    private let github: GitHub
    private let store: any SecretStore
    private let clientID: String
    private var renewal: Task<String?, any Error>?
    private lazy var saved = store.read().flatMap { try? JSONDecoder().decode(SavedLogin.self, from: $0) }

    init(github: GitHub, store: any SecretStore, clientID: String) {
        self.github = github
        self.store = store
        self.clientID = clientID
    }

    var isSignedIn: Bool { saved?.access != nil }

    /// Whether signing in works without giving the key again.
    var hasKey: Bool { saved?.key != nil }

    /// Waits until the person has approved in the browser, and then remembers the sign-in.
    /// - Parameters:
    ///   - newKey: Not needed when there is one already.
    ///   - openBrowser: Opens GitHub's page in the browser.
    func signIn(newKey: String? = nil, openBrowser: @Sendable (URL) async throws -> Void) async throws {
        guard let key = newKey ?? saved?.key else { throw HubError("Signing in needs the key of the GitHub App.") }
        let state = Self.randomText()
        let verifier = Self.randomText()
        let challenge = Self.base64URL(Data(SHA256.hash(data: Data(verifier.utf8))))

        var redirect = ""
        for try await event in LoginCallback.events(state: state) {
            switch event {
            case .listening(let address):
                let query = Self.form([
                    "client_id": clientID, "redirect_uri": address, "state": state,
                    "code_challenge": challenge, "code_challenge_method": "S256",
                ])
                redirect = address
                try await openBrowser(URL(string: "https://github.com/login/oauth/authorize?\(query)")!)
            case .declined:
                throw HubError("The sign-in was cancelled on GitHub.")
            case .approved(let code):
                let answer = try await ask(["code": code, "code_verifier": verifier, "redirect_uri": redirect], key: key)
                if answer.error == Self.wrongKey {
                    signOut()
                    throw HubError("GitHub doesn't accept this key. Check that it is the newest client secret of the GitHub App.")
                }
                guard let login = Self.login(from: answer, key: key) else {
                    throw HubError("GitHub refused the sign-in (\(answer.error ?? "no reason given")).")
                }
                try save(login)
                return
            }
        }
        // The events only end by themselves when this task was cancelled.
        throw CancellationError()
    }

    /// A token that works right now, or nil when the person has to sign in (again).
    func token() async throws -> String? {
        guard let saved, let access = saved.access else { return nil }
        // Five minutes to spare, so it doesn't run out in the middle of a request.
        guard let expires = saved.expires, expires < Date.now.addingTimeInterval(300) else { return access }
        // A refresh token works only once, so two renewals at the same time would end the sign-in.
        if let renewal { return try await renewal.value }
        let task = Task { try await renew(saved) }
        renewal = task
        defer { renewal = nil }
        return try await task.value
    }

    /// Forgets everything, also the key.
    func signOut() {
        store.delete()
        saved = nil
    }

    /// GitHub no longer accepts the sign-in. The key stays, so signing in again is one click.
    func endSignIn() throws {
        guard let key = saved?.key else { return signOut() }
        try save(SavedLogin(key: key))
    }

    private func renew(_ old: SavedLogin) async throws -> String? {
        guard let refresh = old.refresh, let key = old.key else {
            try endSignIn()
            return nil
        }
        let answer = try await ask(["grant_type": "refresh_token", "refresh_token": refresh], key: key)
        // Signed out while GitHub was answering.
        guard saved != nil else { return nil }
        if let login = Self.login(from: answer, key: key) {
            try save(login)
            return login.access
        }
        // The key was replaced on GitHub, so it is worthless here.
        if answer.error == Self.wrongKey {
            signOut()
            return nil
        }
        // Only this means that the sign-in itself is over: not used for half a year, or withdrawn on GitHub.
        guard answer.error == "bad_refresh_token" else {
            throw HubError("GitHub didn't renew the sign-in (\(answer.error ?? "no reason given")).")
        }
        try endSignIn()
        return nil
    }

    // MARK: Handing over to a new version

    // The keychain ties an entry to the exact build that made it, unless the app is signed with a paid Apple account.
    // A new version would have to ask for the Mac's password to read it. So the old version takes its entry out and
    // passes the sign-in on in a file, which only this account can read and which exists until the new version starts.

    func handOver(to file: URL) throws {
        guard let saved else { return }
        try FileManager.default.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true)
        try? FileManager.default.removeItem(at: file)
        guard FileManager.default.createFile(atPath: file.path, contents: try JSONEncoder().encode(saved), attributes: [.posixPermissions: 0o600]) else {
            throw HubError("The GitHub sign-in couldn't be passed on to the new version.")
        }
        store.delete()
    }

    func takeOver(from file: URL) {
        guard let data = try? Data(contentsOf: file) else { return }
        try? FileManager.default.removeItem(at: file)
        guard let login = try? JSONDecoder().decode(SavedLogin.self, from: data) else { return }
        try? save(login)
    }

    // MARK: Helpers

    private static let wrongKey = "incorrect_client_credentials"

    private func save(_ login: SavedLogin) throws {
        saved = login
        try store.save(JSONEncoder().encode(login))
    }

    private func ask(_ fields: [String: String], key: String) async throws -> Answer {
        var request = URLRequest(url: URL(string: "https://github.com/login/oauth/access_token")!)
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Accept")
        request.setValue("application/x-www-form-urlencoded", forHTTPHeaderField: "Content-Type")
        request.httpBody = Data(Self.form(fields.merging(["client_id": clientID, "client_secret": key]) { $1 }).utf8)
        // Refusals carry their reason in the text, some of them with an error status.
        let (data, response) = try await github.send(request)
        guard response.statusCode < 500, let answer = try? JSONDecoder().decode(Answer.self, from: data) else { throw GitHub.unreachable }
        return answer
    }

    private static func login(from answer: Answer, key: String) -> SavedLogin? {
        answer.accessToken.map {
            SavedLogin(access: $0, refresh: answer.refreshToken, expires: answer.expiresIn.map { Date.now.addingTimeInterval($0) }, key: key)
        }
    }

    // 32 random bytes give the 43 characters that GitHub asks for.
    private static func randomText() -> String {
        base64URL(SymmetricKey(size: .bits256).withUnsafeBytes { Data($0) })
    }

    private static func base64URL(_ data: Data) -> String {
        data.base64EncodedString().replacing("+", with: "-").replacing("/", with: "_").replacing("=", with: "")
    }

    private static func form(_ fields: [String: String]) -> String {
        let plain = CharacterSet(charactersIn: "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~")
        return fields.map { "\($0)=\($1.addingPercentEncoding(withAllowedCharacters: plain) ?? "")" }.joined(separator: "&")
    }
}
