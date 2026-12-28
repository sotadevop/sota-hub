namespace SotaHub.Core.Tests;

public class AppVersionTests
{
    [Fact]
    public void Orders_versions_from_old_to_new()
    {
        string[] expected = ["v1.0.0", "1.0.2", "v1.0.10", "1.1.0-alpha", "1.1.0-beta.2", "1.1.0-beta.10", "1.1.0", "2", "3.4.3.3+port.1", "3.4.3.3+port.2", "3.4.3.3+port.10", "4.0.1.5+port.4"];
        var sorted = expected.Reverse().Select(t => AppVersion.TryParse(t)!).Order().Select(v => v.Text);
        Assert.Equal(expected.Select(t => t.TrimStart('v')), sorted);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("latest")]
    [InlineData("1.x")]
    [InlineData("1.0.0-")]
    [InlineData("1.2.3.4.5")]
    [InlineData("-1.0")]
    public void Refuses_tags_that_are_not_versions(string? tag) => Assert.Null(AppVersion.TryParse(tag));
}
