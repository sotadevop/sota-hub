import Foundation
import Network

/// Receives the browser when GitHub sends it back after a sign-in. It listens only on 127.0.0.1, so nobody outside
/// this Mac can reach it, and only while a sign-in is going on.
enum LoginCallback {
    enum Event: Equatable, Sendable {
        /// The address GitHub has to send the browser to.
        case listening(String)
        case approved(code: String)
        case declined
    }

    private static let path = "/callback"

    /// - Parameter state: Only an answer that repeats this belongs to our sign-in.
    static func events(state: String) -> AsyncThrowingStream<Event, any Error> {
        AsyncThrowingStream { events in
            let queue = DispatchQueue(label: "SotaHub sign-in")
            let parameters = NWParameters.tcp
            // macOS picks a free port. GitHub accepts any port for an address on this computer.
            parameters.requiredLocalEndpoint = .hostPort(host: .ipv4(.loopback), port: .any)
            let listener: NWListener
            do {
                listener = try NWListener(using: parameters)
            } catch {
                events.finish(throwing: HubError("The sign-in couldn't start: \(error.localizedDescription)"))
                return
            }

            listener.stateUpdateHandler = { [weak listener] state in
                switch state {
                case .ready:
                    if let port = listener?.port { events.yield(.listening("http://127.0.0.1:\(port.rawValue)\(path)")) }
                case .failed(let error):
                    events.finish(throwing: HubError("The sign-in couldn't start: \(error.localizedDescription)"))
                default:
                    break
                }
            }
            listener.newConnectionHandler = { connection in
                connection.start(queue: queue)
                receive(from: connection, before: Data()) { line in
                    let event = event(from: line, state: state)
                    let text = switch event {
                    case .approved: "You can close this page and go back to SotaHub."
                    case .declined: "The sign-in was cancelled."
                    default: "This page doesn't exist."
                    }
                    let page = page(status: event == nil ? "404 Not Found" : "200 OK", text: text)
                    connection.send(content: page, contentContext: .finalMessage, completion: .contentProcessed { _ in
                        connection.cancel()
                        if let event { events.yield(event) }
                    })
                }
            }
            events.onTermination = { _ in listener.cancel() }
            queue.asyncAfter(deadline: .now() + 600) {
                events.finish(throwing: HubError("The sign-in took too long. Try again."))
            }
            listener.start(queue: queue)
        }
    }

    /// Reads the whole request, because a browser shows an error when it is cut off, and passes on its first line.
    private static func receive(from connection: NWConnection, before: Data, then: @escaping @Sendable (String) -> Void) {
        connection.receive(minimumIncompleteLength: 1, maximumLength: 16384) { data, _, isComplete, error in
            let request = before + (data ?? Data())
            if request.range(of: Data("\r\n\r\n".utf8)) != nil || request.count >= 16384 {
                then(String(decoding: request, as: UTF8.self).components(separatedBy: "\r\n")[0])
            } else if isComplete || error != nil {
                // Browsers open spare connections that stay silent.
                connection.cancel()
            } else {
                receive(from: connection, before: request, then: then)
            }
        }
    }

    /// Reads a line like "GET /callback?code=1&state=2 HTTP/1.1". Returns nil for anything that isn't our sign-in.
    static func event(from line: String, state: String) -> Event? {
        let parts = line.split(separator: " ")
        guard parts.count == 3, parts[0] == "GET", let address = URLComponents(string: String(parts[1])), address.path == path else { return nil }
        let fields = Dictionary((address.queryItems ?? []).map { ($0.name, $0.value ?? "") }) { first, _ in first }
        guard fields["state"] == state else { return nil }
        if let code = fields["code"] { return .approved(code: code) }
        return fields["error"] == nil ? nil : .declined
    }

    // Only fixed texts, so nothing from the address can end up in the page.
    private static func page(status: String, text: String) -> Data {
        let html = """
            <!doctype html><html lang="en"><meta charset="utf-8"><title>SotaHub</title>\
            <style>:root{color-scheme:light dark}body{font:18px system-ui;display:grid;place-items:center;height:90vh}</style>\
            <p>\(text)</p></html>
            """
        let head = [
            "HTTP/1.1 \(status)", "Content-Type: text/html; charset=utf-8", "Content-Length: \(html.utf8.count)",
            "Cache-Control: no-store", "Connection: close", "", "",
        ]
        return Data((head.joined(separator: "\r\n") + html).utf8)
    }
}
