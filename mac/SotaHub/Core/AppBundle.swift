import Foundation
import Security

/// An app on the disk. Everything is read from its files each time, because Bundle remembers what was at a location
/// before and would describe the old version after an update.
struct AppBundle: Sendable {
    let location: URL

    var name: String { location.deletingPathExtension().lastPathComponent }
    var identifier: String? { info("CFBundleIdentifier") }
    var version: AppVersion? { info("CFBundleShortVersionString").flatMap(AppVersion.init) }
    /// The oldest macOS it runs on, for example "27.0".
    var minimumSystem: AppVersion? { info("LSMinimumSystemVersion").flatMap(AppVersion.init) }

    /// macOS runs an app that was never moved out of the downloads from a hidden, read-only copy.
    var isTranslocated: Bool { location.path.contains("/AppTranslocation/") }

    private func info(_ key: String) -> String? {
        guard let data = try? Data(contentsOf: location.appending(path: "Contents/Info.plist")),
              let info = try? PropertyListSerialization.propertyList(from: data, format: nil) as? [String: Any] else { return nil }
        return info[key] as? String
    }

    /// Whether every file is exactly as it was when the app was signed. macOS refuses to open an app that isn't.
    var isIntact: Bool {
        guard let code else { return false }
        let flags = SecCSFlags(rawValue: kSecCSCheckAllArchitectures | kSecCSCheckNestedCode | kSecCSStrictValidate)
        return SecStaticCodeCheckValidity(code, flags, nil) == errSecSuccess
    }

    /// Different for every build, and read without going through all files.
    var fingerprint: String? {
        guard let code else { return nil }
        var details: CFDictionary?
        guard SecCodeCopySigningInformation(code, [], &details) == errSecSuccess,
              let hash = (details as? [String: Any])?[kSecCodeInfoUnique as String] as? Data else { return nil }
        return hash.map { String(format: "%02x", $0) }.joined()
    }

    private var code: SecStaticCode? {
        var code: SecStaticCode?
        return SecStaticCodeCreateWithPath(location as CFURL, [], &code) == errSecSuccess ? code : nil
    }

    /// Puts an app at this location in one step, so there is never a half-copied one. If something goes wrong,
    /// the app that was there before is put back.
    /// - Parameters:
    ///   - folder: A folder on the same disk, where the previous app goes.
    ///   - use: Called with the new app in its place. When it fails, the change is undone too.
    func replace(with new: AppBundle, previousTo folder: URL, use: () async throws -> Void = {}) async throws {
        let files = FileManager.default
        let previous = folder.appending(path: "previous.app")
        let isUpdate = files.fileExists(atPath: location.path)
        do {
            if isUpdate { try files.moveItem(at: location, to: previous) }
        } catch {
            throw Self.cannotChange(name, error)
        }

        var isPlaced = false
        do {
            try files.moveItem(at: new.location, to: location)
            isPlaced = true
            try await use()
        } catch {
            if isPlaced { try? files.removeItem(at: location) }
            if isUpdate { try? files.moveItem(at: previous, to: location) }
            throw isPlaced ? error : Self.cannotChange(name, error)
        }
    }

    static func cannotChange(_ name: String, _ error: any Error) -> any Error {
        switch (error as? CocoaError)?.code {
        case .fileWriteNoPermission, .fileReadNoPermission:
            HubError(
                "macOS doesn't let SotaHub change \(name). Allow SotaHub under Privacy & Security > App Management in System Settings, then try again.",
                permission: .appManagement)
        case .fileWriteOutOfSpace:
            HubError("There isn't enough space on this Mac for \(name).")
        default:
            HubError("\(name) couldn't be changed: \(error.localizedDescription)")
        }
    }
}
