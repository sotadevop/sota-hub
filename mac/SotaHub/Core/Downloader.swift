import CryptoKit
import Foundation

/// Downloads a release and checks it. The file only counts when its checksum matches what GitHub says.
struct Downloader: Sendable {
    let session: URLSession

    /// - Parameters:
    ///   - token: Only needed for a private repository.
    ///   - progress: Receives the number of bytes downloaded so far.
    func download(_ release: AppRelease, to file: URL, token: String?, progress: @escaping @Sendable (Int64) -> Void) async throws {
        var request = URLRequest(url: release.download)
        // Without this, GitHub's API answers with a description of the file instead of the file.
        request.setValue("application/octet-stream", forHTTPHeaderField: "Accept")
        if let token { request.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization") }

        do {
            try await Transfer(file: file, progress: progress).run(request, in: session)
        } catch let error as URLError {
            if error.code == .cancelled { throw CancellationError() }
            throw HubError("The download stopped. Check your internet connection and try again.")
        }

        guard try Self.sha256(of: file) == release.sha256 else {
            throw HubError("The downloaded file is damaged or was changed, so it wasn't installed. Try again.")
        }
    }

    static func sha256(of file: URL) throws -> String {
        let handle = try FileHandle(forReadingFrom: file)
        defer { try? handle.close() }
        var hash = SHA256()
        while let part = try handle.read(upToCount: 1 << 20), !part.isEmpty {
            try Task.checkCancellation()
            hash.update(data: part)
        }
        return hash.finalize().map { String(format: "%02x", $0) }.joined()
    }
}

/// One download. URLSession reports progress only to a delegate, so this turns its calls into something to wait for.
private final class Transfer: NSObject, URLSessionDownloadDelegate, @unchecked Sendable {
    private let file: URL
    private let progress: @Sendable (Int64) -> Void
    // Set before the download starts, and after that only used by the session's own queue, one call at a time.
    private var done: CheckedContinuation<Void, any Error>?
    private var moved: Result<Void, any Error> = .failure(URLError(.badServerResponse))

    init(file: URL, progress: @escaping @Sendable (Int64) -> Void) {
        self.file = file
        self.progress = progress
    }

    func run(_ request: URLRequest, in session: URLSession) async throws {
        let task = session.downloadTask(with: request)
        task.delegate = self
        try await withTaskCancellationHandler {
            try await withCheckedThrowingContinuation { continuation in
                done = continuation
                task.resume()
            }
        } onCancel: {
            task.cancel()
        }
    }

    func urlSession(
        _ session: URLSession, downloadTask: URLSessionDownloadTask,
        didWriteData bytesWritten: Int64, totalBytesWritten: Int64, totalBytesExpectedToWrite: Int64
    ) {
        progress(totalBytesWritten)
    }

    func urlSession(_ session: URLSession, downloadTask: URLSessionDownloadTask, didFinishDownloadingTo location: URL) {
        guard let response = downloadTask.response as? HTTPURLResponse, response.statusCode == 200 else { return }
        // The file at this location is gone as soon as this function returns.
        moved = Result { try FileManager.default.moveItem(at: location, to: file) }
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, didCompleteWithError error: (any Error)?) {
        done?.resume(with: error.map { .failure($0) } ?? moved)
        done = nil
    }

    /// GitHub forwards to its file storage. The sign-in is only for GitHub, so it stays behind.
    func urlSession(
        _ session: URLSession, task: URLSessionTask,
        willPerformHTTPRedirection response: HTTPURLResponse, newRequest request: URLRequest
    ) async -> URLRequest? {
        var request = request
        if request.url?.host() != task.originalRequest?.url?.host() { request.setValue(nil, forHTTPHeaderField: "Authorization") }
        return request
    }
}
