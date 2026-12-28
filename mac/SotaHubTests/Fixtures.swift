import CryptoKit
import Foundation
import Testing
@testable import SotaHub

extension Data {
    var sha256: String { SHA256.hash(data: self).map { String(format: "%02x", $0) }.joined() }
}

/// A folder for one test, removed afterwards.
final class TestFolder: Sendable {
    let url = FileManager.default.temporaryDirectory.appending(path: "SotaHubTests-\(UUID().uuidString)", directoryHint: .isDirectory)

    init() throws { try FileManager.default.createDirectory(at: url, withIntermediateDirectories: true) }

    deinit { try? FileManager.default.removeItem(at: url) }

    func make(_ name: String) throws -> URL {
        let folder = url.appending(path: name, directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        return folder
    }
}

enum Sample {
    /// Makes a real, signed app that does nothing.
    /// - Parameter content: Makes two apps with the same version different.
    @discardableResult
    static func app(
        _ name: String, version: String, identifier: String? = nil, minimumSystem: String = "14.0", content: String = "", in folder: URL
    ) throws -> AppBundle {
        let app = folder.appending(path: "\(name).app", directoryHint: .isDirectory)
        let programs = app.appending(path: "Contents/MacOS", directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: programs, withIntermediateDirectories: true)
        try FileManager.default.copyItem(at: URL(filePath: "/usr/bin/true"), to: programs.appending(path: name))
        let info = [
            "CFBundleIdentifier": identifier ?? "test.\(name)", "CFBundleExecutable": name, "CFBundlePackageType": "APPL",
            "CFBundleShortVersionString": version, "LSMinimumSystemVersion": minimumSystem, "TestContent": content,
        ]
        try PropertyListSerialization.data(fromPropertyList: info, format: .xml, options: 0)
            .write(to: app.appending(path: "Contents/Info.plist"))
        try run("/usr/bin/codesign", "--force", "--sign", "-", app.path)
        return AppBundle(location: app)
    }

    /// Packs everything in a folder as a disk image.
    static func image(of folder: URL) throws -> Data {
        let file = FileManager.default.temporaryDirectory.appending(path: "\(UUID().uuidString).dmg")
        defer { try? FileManager.default.removeItem(at: file) }
        try run("/usr/bin/hdiutil", "create", "-quiet", "-volname", "Sample", "-srcfolder", folder.path, "-fs", "HFS+", file.path)
        return try Data(contentsOf: file)
    }

    /// A release with a .dmg that has this app in it.
    static func release(
        _ tag: String, app name: String, inside version: String? = nil, identifier: String? = nil, minimumSystem: String = "14.0",
        isPrerelease: Bool = false
    ) throws -> FakeGitHub.Release {
        let folder = try TestFolder()
        let inside = version ?? AppVersion(tag)!.text
        try app(name, version: inside, identifier: identifier, minimumSystem: minimumSystem, content: tag, in: folder.url)
        return FakeGitHub.Release(tag: tag, isPrerelease: isPrerelease, files: [.init(name: "\(name).dmg", content: try image(of: folder.url))])
    }

    private static func run(_ tool: String, _ arguments: String...) throws {
        let process = Process()
        process.executableURL = URL(filePath: tool)
        process.arguments = arguments
        try process.run()
        process.waitUntilExit()
        try #require(process.terminationStatus == 0, "\(tool) \(arguments)")
    }
}

/// Stands in for the part of macOS that opens and quits apps.
final class FakeControl: AppControl, @unchecked Sendable {
    var isOpen = false
    var refusesToQuit = false
    var failsToOpen = false
    private(set) var opened: [AppVersion?] = []

    func quit(_ app: AppBundle) async throws -> Bool {
        if refusesToQuit { throw HubError("\(app.name) is still open.") }
        defer { isOpen = false }
        return isOpen
    }

    func open(_ app: AppBundle) async throws {
        if failsToOpen { throw HubError("\(app.name) couldn't be opened.") }
        opened.append(app.version)
    }
}

final class MemoryStore: SecretStore, @unchecked Sendable {
    var secret: Data?

    init(_ secret: String? = nil) { self.secret = secret.map { Data($0.utf8) } }

    func read() -> Data? { secret }
    func save(_ secret: Data) { self.secret = secret }
    func delete() { secret = nil }
}
