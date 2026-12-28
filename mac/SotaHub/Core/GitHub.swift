import Foundation

/// GitHub no longer accepts the sign-in.
struct SignInEnded: Error {}

/// Asks GitHub's API and turns failures into something a person can read.
struct GitHub: Sendable {
    /// GitHub answered, but not with what was asked for.
    struct Refusal: Error {
        let status: Int
    }

    static let unreachable = HubError("GitHub can't be reached. Check your internet connection.")

    let session: URLSession

    static func makeSession() -> URLSession {
        let configuration = URLSessionConfiguration.ephemeral
        // How long a connection may stay silent, not how long a download may take.
        configuration.timeoutIntervalForRequest = 30
        configuration.httpAdditionalHeaders = ["User-Agent": "SotaHub"]
        return URLSession(configuration: configuration)
    }

    /// - Parameter path: For example "users/sotadevop/repos".
    func get<Answer: Decodable>(_ path: String, token: String?) async throws -> Answer {
        let data = try await data(for: URL(string: "https://api.github.com/\(path)")!, accept: "application/vnd.github+json", token: token)
        do {
            return try JSONDecoder().decode(Answer.self, from: data)
        } catch {
            throw HubError("GitHub sent an answer that SotaHub doesn't understand. Try again later.")
        }
    }

    /// Follows the pages until GitHub has nothing left.
    /// - Parameter items: Takes the list out of one page.
    func getAll<Page: Decodable, Item>(_ path: String, token: String?, items: (Page) -> [Item]) async throws -> [Item] {
        var all: [Item] = []
        for page in 1... {
            let next = items(try await get("\(path)?per_page=100&page=\(page)", token: token))
            all += next
            if next.count < 100 { break }
        }
        return all
    }

    func data(for address: URL, accept: String, token: String?) async throws -> Data {
        var request = URLRequest(url: address)
        request.setValue(accept, forHTTPHeaderField: "Accept")
        if let token { request.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization") }
        let (data, response) = try await send(request)
        switch response.statusCode {
        case 200..<300:
            return data
        case 401 where token != nil:
            throw SignInEnded()
        case 403 where response.value(forHTTPHeaderField: "x-ratelimit-remaining") == "0", 429:
            throw HubError("GitHub allows only a limited number of checks per hour. Try again later.")
        case 500...:
            throw Self.unreachable
        default:
            throw Refusal(status: response.statusCode)
        }
    }

    /// Returns every answer, also refusals.
    func send(_ request: URLRequest) async throws -> (Data, HTTPURLResponse) {
        do {
            let (data, response) = try await session.data(for: request)
            guard let response = response as? HTTPURLResponse else { throw Self.unreachable }
            return (data, response)
        } catch let error as URLError {
            switch error.code {
            case .cancelled: throw CancellationError()
            case .timedOut: throw HubError("GitHub took too long to answer. Try again.")
            default: throw Self.unreachable
            }
        }
    }
}
