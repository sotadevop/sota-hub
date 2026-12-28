import Foundation

/// Opens a .dmg out of sight, using the tool that comes with macOS.
enum DiskImage {
    /// The disk appears in /Volumes, where macOS puts every disk. Since macOS 27.3, an app may not read a disk that
    /// appears in its temporary folder: macOS counts that as a private folder, and refuses without asking the person.
    /// - Parameter use: Receives the disk's folder. The disk is closed afterwards.
    static func open<Content>(_ file: URL, use: (URL) throws -> Content) async throws -> Content {
        let answer = try await run("attach", file.path, "-readonly", "-nobrowse", "-noautoopen", "-plist")
        guard let answer,
              let list = try? PropertyListSerialization.propertyList(from: answer, format: nil) as? [String: Any],
              let parts = list["system-entities"] as? [[String: Any]],
              let disk = parts.lazy.compactMap({ $0["mount-point"] as? String }).first
        else { throw HubError("The downloaded disk image can't be opened.") }

        let result = Result { try use(URL(filePath: disk, directoryHint: .isDirectory)) }
        _ = try? await run("detach", disk, "-force")
        return try result.get()
    }

    /// Returns what the tool printed, or nil when it failed.
    private static func run(_ arguments: String...) async throws -> Data? {
        let process = Process()
        process.executableURL = URL(filePath: "/usr/bin/hdiutil")
        process.arguments = arguments
        process.standardInput = FileHandle.nullDevice
        process.standardError = FileHandle.nullDevice
        let output = Pipe()
        process.standardOutput = output
        try await withCheckedThrowingContinuation { (done: CheckedContinuation<Void, any Error>) in
            process.terminationHandler = { _ in done.resume() }
            do { try process.run() } catch { done.resume(throwing: error) }
        }
        // The answer is a few KB, so it fits in the pipe until it is read here.
        let answer = try output.fileHandleForReading.readToEnd()
        return process.terminationStatus == 0 ? answer ?? Data() : nil
    }
}
