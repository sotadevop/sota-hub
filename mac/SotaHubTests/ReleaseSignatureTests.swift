import CryptoKit
import Foundation
import Testing
@testable import SotaHub

@Suite struct ReleaseSignatureTests {
    // Made with openssl, the way signing/release.sh does it. The private half of this key was thrown away.
    private static let key = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEsFysMlcRcHBRNnbInLb+SxmLlyl2ix1/RIJg0l9tun+XJHKwADdhl+OnIU2tUHzS2054Z4FJnGFvDN+hi6Flvg=="
    private static let signature = "MEYCIQCMF2/qErYLVKdxGDYDxFw7B6zEYQBj+apCPKf1eSbO9wIhAP0VGahBqgRbuO2c42MVq3svVTEy8DA3CN8FOyUMxvt+"
    private static let list = "# SotaHub 1.2.3\n\(String(repeating: "a", count: 64))  SotaHub.exe\n\(String(repeating: "b", count: 64))  SotaHub.dmg\n"

    private func checksum(_ file: String = "SotaHub.dmg", version: String = "1.2.3", list: String = list, key: String = key) -> String? {
        ReleaseSignature(publicKey: key).checksum(
            of: file, version: AppVersion(version)!, list: Data(list.utf8), signature: Data(base64Encoded: Self.signature)!)
    }

    @Test func knowsTheChecksumsThatWereSigned() {
        #expect(checksum() == String(repeating: "b", count: 64))
        #expect(checksum("SotaHub.exe") == String(repeating: "a", count: 64))
    }

    @Test func refusesEverythingElse() {
        #expect(checksum(list: Self.list.replacing("b", with: "c")) == nil)
        // An old release that is offered again as a new one.
        #expect(checksum(version: "9.9.9") == nil)
        #expect(checksum("Other.dmg") == nil)
        #expect(checksum(key: P256.Signing.PrivateKey().publicKey.derRepresentation.base64EncodedString()) == nil)
    }
}
