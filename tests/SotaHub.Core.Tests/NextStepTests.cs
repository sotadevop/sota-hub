namespace SotaHub.Core.Tests;

public class NextStepTests
{
    private static readonly AppRelease Old = Make.Release("1.0.0", [1]);
    private static readonly AppRelease Stable = Make.Release("1.1.0", [2]);
    private static readonly AppRelease Beta = Make.Release("1.2.0-beta.1", [3], prerelease: true);
    private static readonly HubApp App = Make.App(Beta, Stable, Old);

    [Fact]
    public void Follows_the_chosen_channel()
    {
        Check(null, Channel.Stable, StepKind.Install, Stable, byItself: false);
        Check(null, Channel.Beta, StepKind.Install, Beta, byItself: false);
        Check(new("x", Old), Channel.Stable, StepKind.Update, Stable, byItself: true);
        Check(new("x", Stable), Channel.Stable, StepKind.Open, Stable, byItself: false);
        Check(new("x", Stable), Channel.Beta, StepKind.Update, Beta, byItself: true);
        Check(new("x", Beta), Channel.Stable, StepKind.GoBack, Stable, byItself: false);
        Check(new("x", null), Channel.Stable, StepKind.Update, Stable, byItself: false);
    }

    [Fact]
    public void Asks_before_it_replaces_a_file_it_does_not_know()
    {
        Assert.True(NextStep.For(App, new("x", null), new AppChoice()).ReplacesUnknown(new("x", null)));
        Assert.False(NextStep.For(App, new("x", Old), new AppChoice()).ReplacesUnknown(new("x", Old)));
        Assert.False(NextStep.For(App, null, new AppChoice()).ReplacesUnknown(null));
    }

    [Fact]
    public void Offers_nothing_on_stable_when_only_a_beta_exists()
    {
        var app = Make.App(Beta);
        Assert.Equal(StepKind.Nothing, NextStep.For(app, null, new AppChoice()).Kind);
        Assert.Equal(StepKind.Open, NextStep.For(app, new("x", Beta), new AppChoice()).Kind);
    }

    [Fact]
    public void Stays_on_the_version_the_person_chose()
    {
        var stay = new AppChoice(Channel.Stable, AutoUpdate: true, StayOn: "1.0.0");
        Assert.Equal(new NextStep(StepKind.Install, Old, IsKept: true), NextStep.For(App, null, stay));
        Assert.Equal(new NextStep(StepKind.GoBack, Old, IsKept: true), NextStep.For(App, new("x", Stable), stay));
        Assert.Equal(new NextStep(StepKind.Open, Old, IsKept: true), NextStep.For(App, new("x", Old), stay));

        // Choosing a newer version doesn't install it before the person says so.
        var newer = NextStep.For(App, new("x", Old), stay with { StayOn = "1.2.0-beta.1" });
        Assert.Equal(new NextStep(StepKind.Update, Beta, IsKept: true), newer);
        Assert.False(newer.MayRunByItself(new("x", Old)));
    }

    [Fact]
    public void Follows_the_channel_when_the_chosen_version_is_gone_from_GitHub() =>
        Assert.Equal(new NextStep(StepKind.Update, Stable), NextStep.For(App, new("x", Old), new AppChoice(StayOn: "0.9.0")));

    private static void Check(InstalledApp? installed, Channel channel, StepKind kind, AppRelease release, bool byItself)
    {
        var step = NextStep.For(App, installed, new AppChoice(channel));
        Assert.Equal(new NextStep(kind, release), step);
        Assert.Equal(byItself, step.MayRunByItself(installed));
    }
}
