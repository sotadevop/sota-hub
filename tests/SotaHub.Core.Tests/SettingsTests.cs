namespace SotaHub.Core.Tests;

public sealed class SettingsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("sotahub").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Remembers_choices_and_survives_a_broken_file()
    {
        var path = Path.Combine(_folder, "sub", "settings.json");
        Assert.Equal(new AppChoice(Channel.Stable, false), Settings.Load(path)["demo"]);

        Settings.Load(path).Save("demo", new AppChoice(Channel.Beta, true, "1.0.1"));
        Assert.Equal(new AppChoice(Channel.Beta, true, "1.0.1"), Settings.Load(path)["demo"]);

        // Written by SotaHub 0.2.0, which had no StayOn.
        File.WriteAllText(path, """{"demo":{"Channel":"Beta","AutoUpdate":true}}""");
        Assert.Equal(new AppChoice(Channel.Beta, true), Settings.Load(path)["demo"]);

        File.WriteAllText(path, "{ broken");
        Assert.Equal(new AppChoice(), Settings.Load(path)["demo"]);
    }

    [Fact]
    public void Remembers_the_Minecraft_instance()
    {
        var path = Path.Combine(_folder, "minecraft.json");
        Assert.Equal(new MinecraftChoice(), MinecraftChoice.Load(path));
        new MinecraftChoice(null, "survival").Save(path);
        Assert.Equal(new MinecraftChoice(null, "survival"), MinecraftChoice.Load(path));
    }
}
