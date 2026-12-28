using System.Security.Cryptography;
using System.Text;

namespace SotaHub.Core;

/// <summary>
/// Checks that sota signed a release of SotaHub. GitHub's own checksum only shows that a download is complete: someone who got
/// into the GitHub account could replace the file and the checksum. The private key isn't on GitHub, see signing/make-key.sh.
/// </summary>
/// <param name="publicKey">Can only check signatures, not make them, so everybody may know it.</param>
public sealed class ReleaseSignature(string publicKey)
{
    /// <summary>The signed list with the checksum of every file, and the signature. Both are files of the release.</summary>
    public const string ListName = "SHA256SUMS.txt", SignatureName = "SHA256SUMS.txt.sig";

    /// <summary>SotaHub for Mac has the same key in ReleaseSignature.swift.</summary>
    public static ReleaseSignature Sota { get; } = new("");

    /// <summary>The signed checksum of a file, or null when this list isn't signed for this version and file.</summary>
    public string? ChecksumOf(string fileName, AppVersion version, byte[] list, byte[] signature)
    {
        if (!IsSigned(list, signature)) return null;
        var lines = Encoding.UTF8.GetString(list).Split('\n');
        // Without the version, an old release with a known weak spot could be offered again as a new one.
        if (lines[0] != $"# SotaHub {version.Text}") return null;
        return lines.FirstOrDefault(line => line.EndsWith($"  {fileName}", StringComparison.Ordinal))?.Split(' ')[0];
    }

    private bool IsSigned(byte[] list, byte[] signature)
    {
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(publicKey), out _);
        return key.VerifyData(list, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
    }
}
