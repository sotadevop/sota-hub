import XCTest

/// Clicks through the real app with the real apps from GitHub. It changes the Applications folder, so it only runs on
/// GitHub's own Mac, where build.sh has put SotaHub in place.
@MainActor final class SotaHubUITests: XCTestCase {
    private let sshEdit = URL(filePath: "/Applications/SSHEdit.app")
    private let app = XCUIApplication()

    override func setUp() async throws {
        try XCTSkipUnless(ProcessInfo.processInfo.environment["CI"] != nil, "Only for GitHub's own Mac")
        continueAfterFailure = false
    }

    func testInstallsAndUninstallsSSHEdit() throws {
        app.launch()
        let install = app.buttons["Install SSHEdit"]
        XCTAssertTrue(install.waitForExistence(timeout: 30))
        takePicture("1-start")

        // Every app in the list has such a menu. SSHEdit's is the first one below its button.
        let versions = try XCTUnwrap(app.popUpButtons.allElementsBoundByIndex.first { $0.frame.minY > install.frame.maxY })
        versions.click()
        let first = app.menuItems["Stay on 1.0.0"]
        XCTAssertTrue(first.waitForExistence(timeout: 5), "The menu doesn't offer 1.0.0")
        takePicture("2-versions")
        first.click()

        install.click()
        let open = app.buttons["Open SSHEdit"]
        XCTAssertTrue(open.waitForExistence(timeout: 60))
        XCTAssertTrue(FileManager.default.fileExists(atPath: sshEdit.path))
        takePicture("3-installed")

        open.click()
        let editor = XCUIApplication(bundleIdentifier: "io.github.sotadevop.SSHEdit")
        XCTAssertTrue(editor.wait(for: .runningForeground, timeout: 20), "macOS didn't open the installed app")
        editor.terminate()

        app.activate()
        app.descendants(matching: .any)["More options for SSHEdit"].firstMatch.click()
        app.menuItems["Uninstall…"].click()
        app.sheets.buttons["Uninstall"].firstMatch.click()
        XCTAssertTrue(install.waitForExistence(timeout: 30))
        XCTAssertFalse(FileManager.default.fileExists(atPath: sshEdit.path))
    }

    /// Runs last (tests go by name), because afterwards there is no SotaHub left to test.
    func testRemovesItselfWithItsApps() throws {
        let home = URL(filePath: String(cString: getpwuid(getuid()).pointee.pw_dir))
        let sotaHub = Bundle.main.bundleURL.deletingLastPathComponent().appending(path: "SotaHub.app")
        let settings = home.appending(path: "Library/Application Support/SotaHub")
        let preferences = home.appending(path: "Library/Preferences/io.github.sotadevop.SotaHub.plist")
        XCTAssertTrue(FileManager.default.fileExists(atPath: sotaHub.path))

        app.launch()
        let install = app.buttons["Install SSHEdit"]
        XCTAssertTrue(install.waitForExistence(timeout: 30))
        install.click()
        XCTAssertTrue(app.buttons["Open SSHEdit"].waitForExistence(timeout: 60))
        XCTAssertTrue(FileManager.default.fileExists(atPath: settings.path))

        app.typeKey(",", modifierFlags: .command)
        let remove = app.buttons["Remove SotaHub…"]
        XCTAssertTrue(remove.waitForExistence(timeout: 10))
        remove.click()
        let withApps = app.sheets.radioButtons["SotaHub and its apps"]
        XCTAssertTrue(withApps.waitForExistence(timeout: 10))
        XCTAssertEqual(app.sheets.radioButtons["Only SotaHub"].value as? Int, 1)
        takePicture("4-remove")
        withApps.click()
        takePicture("5-remove-with-apps")
        app.sheets.buttons["Remove"].firstMatch.click()

        XCTAssertTrue(app.wait(for: .notRunning, timeout: 30), "SotaHub didn't quit")
        let leftovers = [sotaHub, sshEdit, settings, preferences]
        for _ in 0..<50 where leftovers.contains(where: { FileManager.default.fileExists(atPath: $0.path) }) {
            Thread.sleep(forTimeInterval: 0.2)
        }
        XCTAssertEqual(leftovers.filter { FileManager.default.fileExists(atPath: $0.path) }, [])
    }

    private func takePicture(_ name: String) {
        // The Settings window is in front of the main one.
        let picture = XCTAttachment(screenshot: XCUIScreen.main.screenshot())
        picture.name = name
        picture.lifetime = .keepAlways
        add(picture)
    }
}
