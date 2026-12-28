using System.ComponentModel;
using SotaHub.Core;

namespace SotaHub.WinUI;

/// <summary>Which Prism instance the Minecraft mods go into. One is remembered as the main instance and can be changed any time.</summary>
public sealed partial class MinecraftViewModel : INotifyPropertyChanged
{
    private readonly ModInstaller _installer;
    private readonly string _settingsPath;
    private MinecraftChoice _choice;
    private IReadOnlyList<PrismInstance> _instances = [];
    private bool _hasPrism;
    private string _error = "";

    public MinecraftViewModel(ModInstaller installer, string settingsPath)
    {
        _installer = installer;
        _settingsPath = settingsPath;
        _choice = MinecraftChoice.Load(settingsPath);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The person chose another instance, so other mods are installed now.</summary>
    public event EventHandler? InstanceChanged;

    /// <summary>Stays the same list until the instances change, because a new list makes the box forget its choice.</summary>
    public List<string> Names { get; private set; } = [];
    public bool HasInstances => _instances.Count > 0;

    public int Index
    {
        get => _instances.ToList().FindIndex(i => i.Id == _installer.Instance?.Id);
        set
        {
            // The list reports -1 for a moment while its texts are replaced.
            if (value < 0 || value == Index) return;
            _installer.Instance = _instances[value];
            Save(_choice with { Instance = _instances[value].Id });
            Changed();
            InstanceChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public bool HasMessage => Message.Length > 0;
    public bool CanShowFolder => !_hasPrism;
    public string Message => _error.Length > 0 ? _error
        : !_hasPrism ? "Prism Launcher wasn't found. If yours is a portable one, choose the folder it is in."
        : !HasInstances ? "Prism has no instance with Fabric yet. Add one in Prism and choose Fabric as the mod loader."
        : "";

    /// <summary>Looks for the instances again, because they may have been changed in Prism.</summary>
    public async Task LoadAsync()
    {
        try
        {
            var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            (_hasPrism, _instances) = await Task.Run(() => Prism.FindFolder(_choice.PrismFolder, roaming) is { } folder
                ? (true, Prism.LoadInstances(folder))
                : (false, []));
            _error = "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _error = $"The instances in Prism couldn't be read: {e.Message}";
        }

        // With only one there is nothing to choose.
        _installer.Instance = _instances.FirstOrDefault(i => i.Id == _choice.Instance) ?? (_instances.Count == 1 ? _instances[0] : null);
        var names = _instances.Select(i => $"{i.Name}, Minecraft {i.Minecraft}").ToList();
        if (!names.SequenceEqual(Names)) Names = names;
        Changed();
    }

    /// <summary>For a portable Prism, whose folder can be anywhere.</summary>
    public async Task ShowFolderAsync(string folder)
    {
        if (Prism.Check(folder) is not { } found)
        {
            _error = "Prism keeps no data in that folder. Choose the one that has prismlauncher.cfg in it.";
            Changed();
            return;
        }

        Save(_choice with { PrismFolder = found });
        await LoadAsync();
        InstanceChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Save(MinecraftChoice choice)
    {
        _choice = choice;
        _error = "";
        try
        {
            choice.Save(_settingsPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _error = $"Your choice couldn't be saved: {e.Message}";
        }
    }

    // An empty name tells the interface to read every property again.
    private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
}
