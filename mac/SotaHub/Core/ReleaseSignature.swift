import CryptoKit
import Foundation

/// Checks that sota signed a release of SotaHub. GitHub's own checksum only shows that a download is complete: someone
/// who got into the GitHub account could replace the file and the checksum. The private key isn't on GitHub, see
/// signing/make-key.sh.
struct ReleaseSignature: Sendable {
    /// The signed list with the checksum of every file, and the signature. Both are files of the release.
    static let listName = "SHA256SUMS.txt"
    static let signatureName = "SHA256SUMS.txt.sig"

    /// SotaHub for Windows has the same key in ReleaseSignature.cs.
    static let sota = ReleaseSignature(publicKey: "")

    /// Can only check signatures, not make them, so everybody may know it.
    let publicKey: String

    /// The signed checksum of a file, or nil when this list isn't signed for this version and file.
    func checksum(of fileName: String, version: AppVersion, list: Data, signature: Data) -> String? {
        guard let key = Data(base64Encoded: publicKey).flatMap({ try? P256.Signing.PublicKey(derRepresentation: $0) }),
              let signature = try? P256.Signing.ECDSASignature(derRepresentation: signature),
              key.isValidSignature(signature, for: list) else { return nil }
        let lines = String(decoding: list, as: UTF8.self).split(separator: "\n")
        // Without the version, an old release with a known weak spot could be offered again as a new one.
        guard let title = lines.first, title == "# SotaHub \(version.text)" else { return nil }
        return lines.first { $0.hasSuffix("  \(fileName)") }?.split(separator: " ").first.map(String.init)
    }
}
