namespace SotaHub.Core.Tests;

public sealed class PrismTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("sotahub").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Write(string path, string text)
    {
        var full = Path.Combine(_folder, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
        return full;
    }

    private void Instance(string folder, string name, string? loader = "net.fabricmc.fabric-loader", string game = "minecraft")
    {
        Write($"{folder}/instance.cfg", $"[General]\nConfigVersion=1.3\nInstanceType=OneSix\nname={name}\n\n[UI]\nname=wrong\n");
        var extra = loader is null ? "" : $$""",{"cachedName":"Loader","uid":"{{loader}}","version":"0.20.1"}""";
        Write($"{folder}/mmc-pack.json", $$"""{"components":[{"uid":"org.lwjgl3","dependencyOnly":true},{"important":true,"uid":"net.minecraft","version":"26.3"}{{extra}}],"formatVersion":1}""");
        Directory.CreateDirectory(Path.Combine(_folder, folder, game));
    }

    [Fact]
    public void Finds_the_Fabric_instances()
    {
        Write("PrismLauncher/prismlauncher.cfg", "[General]\nConfigVersion=1.3\nInstanceDir=instances\n");
        Instance("PrismLauncher/instances/Survival", "\"Survival, with \\xfc\"");
        Instance("PrismLauncher/instances/Old", "Old one", game: ".minecraft");
        Instance("PrismLauncher/instances/Plain", "Plain", loader: null);
        Instance("PrismLauncher/instances/Forge", "Forge", loader: "net.neoforged");
        Write("PrismLauncher/instances/Broken/instance.cfg", "name=Broken");
        Write("PrismLauncher/instances/Broken/mmc-pack.json", "{ broken");
        Write("PrismLauncher/instances/instgroups.json", "{}");

        var prism = Prism.FindFolder(null, _folder);
        Assert.Equal(Path.Combine(_folder, "PrismLauncher"), prism);
        var found = Prism.LoadInstances(prism!);
        Assert.Equal(["Old one", "Survival, with ü"], found.Select(i => i.Name));
        Assert.Equal(("26.3", "0.20.1"), (found[1].Minecraft, found[1].Fabric));
        Assert.Equal(Path.Combine(prism!, "instances", "Survival", "minecraft", "mods"), found[1].ModsFolder);
        Assert.Equal(Path.Combine(prism!, "instances", "Old", ".minecraft", "mods"), found[0].ModsFolder);
    }

    [Fact]
    public void Follows_moved_and_extra_instance_folders()
    {
        Instance("games/One", "One");
        Instance("more/Two", "Two");
        // Backslashes and quotes inside a value are written with a backslash in front.
        static string Ini(string text) => text.Replace("\\", "\\\\").Replace("\"", "\\\"");
        var more = System.Text.Json.JsonSerializer.Serialize(new[] { Path.Combine(_folder, "more") });
        Write("Prism/UserData/prismlauncher.cfg",
            $"[General]\nInstanceDir={Ini(Path.Combine(_folder, "games"))}\nAdditionalInstanceDirs=\"{Ini(more)}\"\n");

        // A portable Prism keeps its data next to the program, in a folder the person has to show.
        Assert.Null(Prism.FindFolder(null, _folder));
        var prism = Prism.FindFolder(Path.Combine(_folder, "Prism"), _folder);
        Assert.Equal(["One", "Two"], Prism.LoadInstances(prism!).Select(i => i.Name));
    }

    [Fact]
    public void Knows_when_Minecraft_is_open()
    {
        var instance = new PrismInstance("x", "X", _folder, "26.3", "0.20.1");
        Assert.False(instance.IsRunning());
        var log = Write("logs/latest.log", "started");
        Assert.False(instance.IsRunning());
        using (new FileStream(log, FileMode.Open, FileAccess.Write, FileShare.None)) Assert.True(instance.IsRunning());
        Assert.False(instance.IsRunning());
    }
}
