namespace SotaHub.Core;

public enum StepKind
{
    /// <summary>The chosen channel has no version yet.</summary>
    Nothing,
    Install,
    Update,

    /// <summary>The installed version is newer than the chosen one, for example after leaving beta.</summary>
    GoBack,
    Open,
}

/// <summary>What the big button of an app does right now.</summary>
/// <param name="IsKept">The release is one the person chose to stay on, not simply the newest.</param>
public sealed record NextStep(StepKind Kind, AppRelease? Release, bool IsKept = false)
{
    public static NextStep For(HubApp app, InstalledApp? installed, AppChoice choice)
    {
        var kept = app.Kept(choice);
        if ((kept ?? app.Newest(choice.Channel)) is not { } wanted)
        {
            return new NextStep(installed is null ? StepKind.Nothing : StepKind.Open, null);
        }

        var kind = installed switch
        {
            null => StepKind.Install,
            { Release: null } => StepKind.Update,
            { Release: { } release } => release.Version.CompareTo(wanted.Version) switch
            {
                < 0 => StepKind.Update,
                > 0 => StepKind.GoBack,
                _ => StepKind.Open,
            },
        };
        return new NextStep(kind, wanted, kept is not null);
    }

    /// <summary>
    /// Whether a file would be replaced that SotaHub doesn't know. That can be another program with the same name, so the person is asked first.
    /// </summary>
    public bool ReplacesUnknown(InstalledApp? installed) => Kind == StepKind.Update && installed is { Release: null };

    /// <summary>
    /// Automatic updates only move forward, leave a version alone that the person chose, and never replace a copy that matches no known release:
    /// that could be a version built by hand.
    /// </summary>
    public bool MayRunByItself(InstalledApp? installed) => Kind == StepKind.Update && !IsKept && installed?.Release is not null;
}
