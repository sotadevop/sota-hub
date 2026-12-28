namespace SotaHub.Core;

public enum Channel
{
    /// <summary>Finished releases only.</summary>
    Stable,

    /// <summary>The newest version, including GitHub pre-releases.</summary>
    Beta,
}

/// <summary>One version of an app that can be downloaded.</summary>
/// <param name="Sha256">The checksum GitHub calculated for the file, in lowercase hex. For SotaHub itself, the one that sota signed.</param>
/// <param name="Minecraft">For a mod: the Minecraft version in the file name, if there is one.</param>
public sealed record AppRelease(
    AppVersion Version, bool IsPrerelease, string FileName, Uri Download, long Size, string Sha256, string? Minecraft = null);

/// <summary>A program or Minecraft mod from the catalog, with every version made for this system, newest first.</summary>
/// <param name="Icons">Where its picture can be, best first.</param>
/// <param name="IsPrivate">The picture and the downloads need a GitHub sign-in.</param>
/// <param name="ModId">The name Fabric knows the mod by, for example storyquest. Null for a program.</param>
public sealed record HubApp(
    string Id, string Name, string Description, IReadOnlyList<Uri> Icons, Uri Page, bool IsPrivate, IReadOnlyList<AppRelease> Releases,
    string? ModId = null)
{
    public bool IsMod => ModId is not null;

    public bool HasBeta => Newest(Channel.Beta) is { IsPrerelease: true };

    public AppRelease? Newest(Channel channel) =>
        Releases.FirstOrDefault(r => channel == Channel.Beta || !r.IsPrerelease);

    /// <summary>The version the person chose to stay on. Null when they want the newest, or when it is no longer on GitHub.</summary>
    public AppRelease? Kept(AppChoice choice) => Releases.FirstOrDefault(r => r.Version.Text == choice.StayOn);
}
