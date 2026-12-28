using System.Text;

namespace SotaHub.Core.Tests;

public sealed class ReleaseSignatureTests
{
    // Made with openssl, the way signing/release.sh does it. The private half of this key was thrown away.
    private const string Key = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEsFysMlcRcHBRNnbInLb+SxmLlyl2ix1/RIJg0l9tun+XJHKwADdhl+OnIU2tUHzS2054Z4FJnGFvDN+hi6Flvg==";
    private const string Signature = "MEYCIQCMF2/qErYLVKdxGDYDxFw7B6zEYQBj+apCPKf1eSbO9wIhAP0VGahBqgRbuO2c42MVq3svVTEy8DA3CN8FOyUMxvt+";
    private static readonly string List = $"# SotaHub 1.2.3\n{new string('a', 64)}  SotaHub.exe\n{new string('b', 64)}  SotaHub.dmg\n";

    private static string? Checksum(string file = "SotaHub.exe", string version = "1.2.3", string? list = null, string key = Key) =>
        new ReleaseSignature(key).ChecksumOf(
            file, AppVersion.TryParse(version)!, Encoding.UTF8.GetBytes(list ?? List), Convert.FromBase64String(Signature));

    [Fact]
    public void Knows_the_checksums_that_were_signed()
    {
        Assert.Equal(new string('a', 64), Checksum());
        Assert.Equal(new string('b', 64), Checksum("SotaHub.dmg"));
    }

    [Fact]
    public void Refuses_everything_else()
    {
        Assert.Null(Checksum(list: List.Replace('a', 'c')));
        // An old release that is offered again as a new one.
        Assert.Null(Checksum(version: "9.9.9"));
        Assert.Null(Checksum("Other.exe"));
        using var stranger = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        Assert.Null(Checksum(key: Convert.ToBase64String(stranger.ExportSubjectPublicKeyInfo())));
    }
}
