import Foundation

/// Finds the apps in the owner's repositories. An app shows up when one of its releases has a .dmg, which is named
/// after the app, for example SSHEdit.dmg. The same release can hold an .exe, which is for SotaHub on Windows.
struct Catalog: Sendable {
    let github: GitHub
    let owner: String
    /// SotaHub's own repository. SotaHub isn't in the list, because it updates itself.
    let ownRepo: String

    /// - Parameter token: With it, private repositories that SotaHub was given access to are included.
    func load(token: String?) async throws -> [HubApp] {
        do {
            let everyone: [Repo] = try await github.getAll("users/\(owner)/repos", token: token) { $0 }
            let shared = try await sharedRepos(token: token)
            var repos: [String: Repo] = [:]
            for repo in everyone + shared where repo.name != ownRepo && repo.owner.login.lowercased() == owner.lowercased() {
                repos[repo.name] = repo
            }

            return try await withThrowingTaskGroup(of: HubApp?.self) { group in
                for repo in repos.values {
                    group.addTask { try await app(in: repo, token: token) }
                }
                var apps: [HubApp] = []
                // An older repository can hold SotaHub too.
                let own = Self.plain(ownRepo)
                for try await case let app? in group where app.name.lowercased() != own { apps.append(app) }
                return apps.sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
            }
        } catch let refusal as GitHub.Refusal {
            throw HubError("GitHub didn't show the apps (error \(refusal.status)). Try again later.")
        }
    }

    /// The versions of SotaHub itself, newest first. They are public, so nobody has to sign in for updates.
    func ownReleases() async throws -> [AppRelease] {
        do {
            return try await releases(of: ownRepo, isPrivate: false, token: nil)
        } catch let refusal as GitHub.Refusal {
            throw HubError("GitHub didn't show new versions of SotaHub (error \(refusal.status)). Try again later.")
        }
    }

    /// A small file that belongs to the same release, or nil when it isn't there.
    func file(_ name: String, nextTo release: AppRelease) async throws -> Data? {
        let address = release.download.deletingLastPathComponent().appending(path: name)
        do {
            return try await github.data(for: address, accept: "application/octet-stream", token: nil)
        } catch let refusal as GitHub.Refusal {
            guard refusal.status == 404 else { throw GitHub.unreachable }
            return nil
        }
    }

    /// The repositories the person gave SotaHub access to on GitHub.
    private func sharedRepos(token: String?) async throws -> [Repo] {
        guard let token else { return [] }
        do {
            let installations = try await github.getAll("user/installations", token: token) { (page: Installations) in page.installations }
            var repos: [Repo] = []
            for installation in installations {
                repos += try await github.getAll("user/installations/\(installation.id)/repositories", token: token) { (page: Repos) in page.repositories }
            }
            return repos
        } catch let refusal as GitHub.Refusal where refusal.status == 403 || refusal.status == 404 {
            // This token isn't from SotaHub's own sign-in. The public apps are still there.
            return []
        }
    }

    private func app(in repo: Repo, token: String?) async throws -> HubApp? {
        let releases = try await releases(of: repo.name, isPrivate: repo.isPrivate, token: token)
        guard let newest = releases.first else { return nil }
        let icon = repo.isPrivate
            ? "https://api.github.com/repos/\(owner)/\(repo.name)/contents/.github/cover.svg"
            : "https://raw.githubusercontent.com/\(owner)/\(repo.name)/\(repo.defaultBranch)/.github/cover.svg"
        guard let icon = URL(string: icon), let page = URL(string: "https://github.com/\(owner)/\(repo.name)") else { return nil }
        return HubApp(
            id: repo.name,
            name: String(newest.fileName.dropLast(Self.fileExtension.count)),
            summary: repo.description ?? "",
            icon: icon,
            page: page,
            isPrivate: repo.isPrivate,
            releases: releases)
    }

    private func releases(of repo: String, isPrivate: Bool, token: String?) async throws -> [AppRelease] {
        let found: [Release] = try await github.getAll("repos/\(owner)/\(repo)/releases", token: token) { $0 }
        return found.filter { !$0.draft }.compactMap { Self.appRelease($0, repo: repo, isPrivate: isPrivate) }
            .sorted { $0.version > $1.version }
    }

    private static let fileExtension = ".dmg"

    /// The name of an app as it follows from its repository, in lowercase: sshedit for ssh-edit.
    private static func plain(_ repo: String) -> String { repo.replacing("-", with: "").lowercased() }

    private static func appRelease(_ release: Release, repo: String, isPrivate: Bool) -> AppRelease? {
        // Without a checksum from GitHub the download can't be checked, so such a file is not offered.
        // The name becomes the name of an app on this Mac, so only plain names are accepted.
        let files = release.assets.filter {
            $0.name.wholeMatch(of: /[A-Za-z0-9][A-Za-z0-9_-]*\.dmg/) != nil
                && $0.digest?.wholeMatch(of: /sha256:[0-9a-fA-F]{64}/) != nil
        }
        // With several files, the one named like the repository is the app: ssh-edit and SSHEdit.dmg.
        let wanted = plain(repo) + fileExtension
        guard let file = files.first(where: { $0.name.lowercased() == wanted }) ?? files.first,
              let digest = file.digest, let version = AppVersion(release.tag) else { return nil }
        return AppRelease(
            version: version,
            isPrerelease: release.prerelease,
            fileName: file.name,
            // The normal link only works in a browser when the repository is private.
            download: isPrivate ? file.apiAddress : file.address,
            size: file.size,
            sha256: digest.dropFirst("sha256:".count).lowercased())
    }

    private struct Installations: Decodable {
        struct Installation: Decodable { let id: Int }
        let installations: [Installation]
    }

    private struct Repos: Decodable { let repositories: [Repo] }

    private struct Repo: Decodable, Sendable {
        struct Owner: Decodable { let login: String }
        let name: String
        let owner: Owner
        let description: String?
        let defaultBranch: String
        let isPrivate: Bool

        enum CodingKeys: String, CodingKey {
            case name, owner, description, defaultBranch = "default_branch", isPrivate = "private"
        }
    }

    private struct Release: Decodable {
        struct Asset: Decodable {
            let name: String
            let size: Int64
            let digest: String?
            let address: URL
            let apiAddress: URL

            enum CodingKeys: String, CodingKey { case name, size, digest, address = "browser_download_url", apiAddress = "url" }
        }

        let tag: String
        let prerelease: Bool
        let draft: Bool
        let assets: [Asset]

        enum CodingKeys: String, CodingKey { case tag = "tag_name", prerelease, draft, assets }
    }
}
