import Foundation
import Testing
@testable import SotaHub

/// The tests that need GitHub. They run one after the other, because URLSession knows only one stand-in at a time.
@Suite(.serialized) enum WithGitHub {}

/// Answers like GitHub, without the internet. The one that was made last is in use.
final class FakeGitHub: @unchecked Sendable {
    struct Answer {
        var status = 200
        var headers: [String: String] = [:]
        var body = Data()
        /// Sends the request on to this address, like GitHub does with downloads.
        var forward: URL?
    }

    private static let lock = NSLock()
    nonisolated(unsafe) private static var current: FakeGitHub?

    private var answers: [String: (URLRequest) -> Answer] = [:]
    private var seen: [URLRequest] = []

    init() { Self.lock.withLock { Self.current = self } }

    var github: GitHub {
        let configuration = URLSessionConfiguration.ephemeral
        configuration.protocolClasses = [Connection.self]
        return GitHub(session: URLSession(configuration: configuration))
    }

    /// All requests so far whose address contains this text.
    func requests(to text: String) -> [URLRequest] {
        Self.lock.withLock { seen.filter { $0.url!.absoluteString.contains(text) } }
    }

    func answer(_ address: String, _ answer: @escaping (URLRequest) -> Answer) {
        Self.lock.withLock { answers[address] = answer }
    }

    func answer(_ address: String, json: String, status: Int = 200) {
        answer(address) { _ in Answer(status: status, body: Data(json.utf8)) }
    }

    /// Fills the list of repositories and their releases.
    func publish(_ repos: [Repo], owner: String = "sotadevop") {
        let list = repos.map(\.json)
        answer("https://api.github.com/users/\(owner)/repos", json: "[\(zip(repos, list).filter { !$0.0.isPrivate }.map(\.1).joined(separator: ","))]")
        answer("https://api.github.com/user/installations", json: #"{"installations":[{"id":7}]}"#)
        answer("https://api.github.com/user/installations/7/repositories", json: "{\"repositories\":[\(list.joined(separator: ","))]}")
        for repo in repos {
            answer("https://api.github.com/repos/\(owner)/\(repo.name)/releases", json: "[\(repo.releases.map(\.json).joined(separator: ","))]")
            for file in repo.releases.flatMap(\.files) {
                answer(file.address) { _ in Answer(body: file.content) }
                answer(file.apiAddress) { _ in Answer(body: file.content) }
            }
        }
    }

    struct Repo {
        let name: String
        var isPrivate = false
        var releases: [Release] = []

        var json: String {
            #"{"name":"\#(name)","owner":{"login":"sotadevop"},"description":"About \#(name)","default_branch":"main","private":\#(isPrivate)}"#
        }
    }

    struct Release {
        let tag: String
        var isPrerelease = false
        var isDraft = false
        var files: [File]

        var json: String {
            #"{"tag_name":"\#(tag)","prerelease":\#(isPrerelease),"draft":\#(isDraft),"assets":[\#(files.map(\.json).joined(separator: ","))]}"#
        }
    }

    struct File {
        let name: String
        var content = Data("content".utf8)
        var hasDigest = true
        let id = UUID().uuidString

        var address: String { "https://github.com/download/\(id)/\(name)" }
        var apiAddress: String { "https://api.github.com/assets/\(id)" }
        var sha256: String { content.sha256 }
        var json: String {
            let digest = hasDigest ? #""sha256:\#(sha256)""# : "null"
            return #"{"name":"\#(name)","size":\#(content.count),"digest":\#(digest),"browser_download_url":"\#(address)","url":"\#(apiAddress)"}"#
        }
    }

    private func respond(to request: URLRequest) -> Answer {
        let address = request.url!.absoluteString.components(separatedBy: "?")[0]
        let known = Self.lock.withLock {
            seen.append(request)
            return answers[address]
        }
        return known?(request) ?? Answer(status: 404)
    }

    private final class Connection: URLProtocol {
        override class func canInit(with request: URLRequest) -> Bool { true }
        override class func canonicalRequest(for request: URLRequest) -> URLRequest { request }
        override func stopLoading() {}

        override func startLoading() {
            let answer = FakeGitHub.lock.withLock { FakeGitHub.current }!.respond(to: request)
            let response = HTTPURLResponse(url: request.url!, statusCode: answer.status, httpVersion: "HTTP/1.1", headerFields: answer.headers)!
            if let forward = answer.forward {
                var next = request
                next.url = forward
                client?.urlProtocol(self, wasRedirectedTo: next, redirectResponse: response)
            }
            client?.urlProtocol(self, didReceive: response, cacheStoragePolicy: .notAllowed)
            client?.urlProtocol(self, didLoad: answer.body)
            client?.urlProtocolDidFinishLoading(self)
        }
    }
}

extension URLRequest {
    var token: String? { value(forHTTPHeaderField: "Authorization") }

    /// URLSession hands the body to a URLProtocol only as a stream.
    var form: [String: String] {
        guard let stream = httpBodyStream else { return [:] }
        stream.open()
        defer { stream.close() }
        var buffer = [UInt8](repeating: 0, count: 65536)
        let count = max(0, stream.read(&buffer, maxLength: buffer.count))
        let query = URLComponents(string: "?" + String(decoding: buffer[..<count], as: UTF8.self))?.queryItems ?? []
        return Dictionary(uniqueKeysWithValues: query.map { ($0.name, $0.value ?? "") })
    }
}
