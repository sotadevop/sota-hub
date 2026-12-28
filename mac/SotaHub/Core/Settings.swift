import Foundation

/// What SotaHub remembers about one app.
struct AppRecord: Codable, Equatable, Sendable {
    var choice = VersionChoice.newestStable
    var updatesByItself = false
    var receipt: Receipt?
}

/// Written when SotaHub installs an app, so that it knows later exactly which release that was. The version inside an
/// app doesn't say this, for example 1.3.0 for both 1.3.0-beta.1 and 1.3.0-beta.2.
struct Receipt: Codable, Equatable, Sendable {
    let version: String
    /// The code signature's own fingerprint, which changes with every build. It shows whether the app is still the same.
    let fingerprint: String
}

extension VersionChoice: Codable {
    init(from decoder: any Decoder) throws {
        switch try decoder.singleValueContainer().decode(String.self) {
        case "stable": self = .newestStable
        case "beta": self = .newestBeta
        case let version: self = .stay(version)
        }
    }

    func encode(to encoder: any Encoder) throws {
        var container = encoder.singleValueContainer()
        switch self {
        case .newestStable: try container.encode("stable")
        case .newestBeta: try container.encode("beta")
        case .stay(let version): try container.encode(version)
        }
    }
}

/// The person's choices per app, kept in one small JSON file.
final class Settings {
    private let file: URL
    private var apps: [String: AppRecord]

    /// Missing or unreadable means the defaults: newest stable version and no automatic updates.
    init(file: URL) {
        self.file = file
        apps = (try? JSONDecoder().decode([String: AppRecord].self, from: Data(contentsOf: file))) ?? [:]
    }

    subscript(id: String) -> AppRecord { apps[id] ?? AppRecord() }

    /// Of all apps that SotaHub installed and didn't uninstall again.
    var receipts: [Receipt] { apps.values.compactMap(\.receipt) }

    func save(_ record: AppRecord, for id: String) throws {
        apps[id] = record
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.prettyPrinted, .sortedKeys]
        try FileManager.default.createDirectory(at: file.deletingLastPathComponent(), withIntermediateDirectories: true)
        try encoder.encode(apps).write(to: file, options: .atomic)
    }
}
