import Foundation
import Testing
@testable import SotaHub

@Suite struct VersionTests {
    @Test func ordersVersionsFromOldToNew() {
        let expected = ["v1.0.0", "1.0.2", "v1.0.10", "1.1.0-alpha", "1.1.0-beta.2", "1.1.0-beta.10", "1.1.0", "2"]
        #expect(expected.reversed().compactMap { AppVersion($0) }.sorted().map(\.text) == expected.map { $0.replacing("v", with: "") })
        #expect(AppVersion("1.2") == AppVersion("v1.2.0"))
    }

    @Test(arguments: ["", "latest", "1.x", "1.0.0-", "1.2.3.4.5", "-1.0", "1..2", "+1.0"])
    func refusesTagsThatAreNotVersions(tag: String) {
        #expect(AppVersion(tag) == nil)
    }
}

@Suite struct ChoiceTests {
    private static func release(_ version: String, beta: Bool = false) -> AppRelease {
        AppRelease(version: AppVersion(version)!, isPrerelease: beta, fileName: "App.dmg", download: URL(string: "https://a.b")!, size: 1, sha256: version)
    }

    private static func app(_ releases: AppRelease...) -> HubApp {
        let page = URL(string: "https://a.b")!
        return HubApp(id: "app", name: "App", summary: "", icon: page, page: page, isPrivate: false, releases: releases)
    }

    private let app = app(release("1.3.0-beta.1", beta: true), release("1.2.0"), release("1.1.0"), release("1.0.0"))

    private func installed(_ version: String?) -> InstalledApp {
        InstalledApp(location: URL(filePath: "/App.app"), release: version.flatMap { app.release($0) })
    }

    @Test func offersWhatFitsTheChoice() {
        let old = app.release("1.0.0")!, middle = app.release("1.1.0")!, stable = app.release("1.2.0")!, beta = app.release("1.3.0-beta.1")!

        #expect(NextStep(app: app, installed: nil, choice: .newestStable) == .install(stable))
        #expect(NextStep(app: app, installed: nil, choice: .stay("1.0.0")) == .install(old))
        #expect(NextStep(app: app, installed: installed("1.1.0"), choice: .newestStable) == .update(stable))
        #expect(NextStep(app: app, installed: installed("1.2.0"), choice: .newestStable) == .open)
        #expect(NextStep(app: app, installed: installed("1.2.0"), choice: .newestBeta) == .update(beta))
        #expect(NextStep(app: app, installed: installed("1.3.0-beta.1"), choice: .newestStable) == .goBack(stable))
        #expect(NextStep(app: app, installed: installed("1.2.0"), choice: .stay("1.1.0")) == .goBack(middle))
        #expect(NextStep(app: app, installed: installed("1.0.0"), choice: .stay("1.1.0")) == .update(middle))
        #expect(NextStep(app: app, installed: installed("1.1.0"), choice: .stay("1.1.0")) == .open)
        #expect(NextStep(app: app, installed: installed("1.1.0"), choice: .stay("0.9.0")) == .open)
        #expect(NextStep(app: app, installed: nil, choice: .stay("0.9.0")) == .nothing)
    }

    @Test func updatesByItselfOnlyForward() {
        func automatic(_ version: String?, _ choice: VersionChoice) -> AppRelease? {
            NextStep(app: app, installed: installed(version), choice: choice).automaticUpdate(for: installed(version), choice: choice)
        }

        #expect(automatic("1.1.0", .newestStable) == app.release("1.2.0"))
        #expect(automatic("1.3.0-beta.1", .newestStable) == nil)
        #expect(automatic("1.0.0", .stay("1.1.0")) == nil)
        // A copy that matches no known release could be built by hand.
        #expect(automatic(nil, .newestStable) == nil)
    }

    @Test func knowsWhetherThereIsABeta() {
        #expect(app.newestBeta == app.release("1.3.0-beta.1"))
        #expect(Self.app(Self.release("1.2.0"), Self.release("1.2.0-beta.1", beta: true)).newestBeta == nil)
        #expect(NextStep(app: Self.app(Self.release("1.0.0-beta.1", beta: true)), installed: nil, choice: .newestStable) == .nothing)
    }
}

@Suite struct SettingsTests {
    @Test func remembersChoices() throws {
        let folder = try TestFolder()
        let file = folder.url.appending(path: "new/settings.json")
        let records = [
            "a": AppRecord(choice: .stay("1.0.1"), updatesByItself: true, receipt: Receipt(version: "1.0.1", fingerprint: "ab")),
            "b": AppRecord(choice: .newestBeta),
        ]
        let settings = Settings(file: file)
        for (id, record) in records { try settings.save(record, for: id) }

        let reopened = Settings(file: file)
        #expect(reopened["a"] == records["a"])
        #expect(reopened["b"] == records["b"])
        #expect(reopened["c"] == AppRecord())
    }

    @Test func startsOverWhenTheFileIsDamaged() throws {
        let folder = try TestFolder()
        let file = folder.url.appending(path: "settings.json")
        try Data("{oops".utf8).write(to: file)
        #expect(Settings(file: file)["a"] == AppRecord())
    }
}
