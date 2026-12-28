namespace SotaHub.Core.Tests;

public class VersionRangeTests
{
    // Taken over from the tests and the code of Fabric Loader.
    [Theory]
    [InlineData("*", "anything", true)]
    [InlineData("~26.3", "26.3", true)]
    [InlineData("~26.3", "26.3.1", true)]
    [InlineData("~26.3", "26.4", false)]
    [InlineData("~26.3", "26.2.9", false)]
    [InlineData("~26.3", "26.3-rc-1", false)]
    [InlineData("~26.3-", "26.3-rc-1", true)]
    [InlineData(">=0.19.5", "0.20.1", true)]
    [InlineData(">=0.19.5", "0.19.4", false)]
    [InlineData("<2", "2.0.0", false)]
    [InlineData("<=2", "2.0.0", true)]
    [InlineData(">2", "2.0.0", false)]
    [InlineData("^1.2", "1.9", true)]
    [InlineData("^1.2", "2.0", false)]
    [InlineData("1.x", "1.9.3", true)]
    [InlineData("1.x", "2.0", false)]
    [InlineData("1.2.x", "1.2.7", true)]
    [InlineData("1.2.x", "1.3", false)]
    [InlineData("1.2.3.x", "1.2.3.9", true)]
    [InlineData("1.2.3.x", "1.2.4", false)]
    [InlineData(">=1.0 <2.0", "1.5", true)]
    [InlineData(">=1.0 <2.0", "2.5", false)]
    [InlineData("0.163.0", "0.163.0+26.3", true)]
    [InlineData("26w14a", "26w14a", true)]
    [InlineData("~26.3", "26w14a", null)]
    public void Reads_the_rules_like_Fabric(string range, string version, bool? expected) =>
        Assert.Equal(expected, VersionRange.Allows(range, version));

    [Fact]
    public void One_of_several_entries_is_enough()
    {
        Assert.True(VersionRange.Allows(["1.x", "3.x"], "3.1"));
        Assert.False(VersionRange.Allows(["1.x", "3.x"], "2.1"));
        Assert.Equal("26.3 or 26.4", VersionRange.Describe(["~26.3", "~26.4"]));
        Assert.Equal("0.19.5 or newer", VersionRange.Describe([">=0.19.5"]));
        Assert.Equal("", VersionRange.Describe(["*"]));
    }
}
