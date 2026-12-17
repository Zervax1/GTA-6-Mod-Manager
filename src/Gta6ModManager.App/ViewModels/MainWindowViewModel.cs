using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Gta6ModManager.Core.Services;

namespace Gta6ModManager.App.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    private readonly ModManager _manager = new();

    public ObservableCollection<ModItemViewModel> Mods { get; } = new();

    [ObservableProperty]
    private string _gameDirectory = "Not configured";

    [ObservableProperty]
    private string _statusMessage = "Ready.";

    [ObservableProperty]
    private string _statusKind = "info"; // info | success | error

    [ObservableProperty]
    private int _totalMods;

    [ObservableProperty]
    private int _enabledMods;

    [ObservableProperty]
    private int _disabledMods;

    [ObservableProperty]
    private bool _isBusy;

    public string ConfigPath => _manager.ConfigPath;

    public async Task InitializeAsync()
    {
        await _manager.LoadAsync();
        Refresh();
        SetStatus("Loaded mod library.", "info");
    }

    public async Task SetGameDirectoryAsync(string path)
    {
        try
        {
            _manager.SetGameDirectory(path);
            await _manager.SaveAsync();
            Refresh();
            SetStatus("Game directory saved.", "success");
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, "error");
        }
    }

    public async Task AddModsAsync(IEnumerable<string> paths)
    {
        var added = 0;
        var errors = new List<string>();
        foreach (var path in paths)
        {
            try
            {
                _manager.AddMod(path);
                added++;
            }
            catch (Exception ex)
            {
                errors.Add($"{Path.GetFileName(path)}: {ex.Message}");
            }
        }

        if (added > 0)
            await _manager.SaveAsync();

        Refresh();

        if (errors.Count == 0)
            SetStatus(added == 1 ? "Mod added to library." : $"{added} mods added to library.", "success");
        else if (added > 0)
            SetStatus($"Added {added} mod(s). Some files were skipped: {errors[0]}", "error");
        else
            SetStatus(errors[0], "error");
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        try
        {
            await _manager.LoadAsync();
            Refresh();
            SetStatus("Refreshed.", "info");
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, "error");
        }
    }

    [RelayCommand]
    private async Task ToggleModAsync(ModItemViewModel? mod)
    {
        if (mod == null) return;
        try
        {
            if (mod.Enabled)
                _manager.DisableMod(mod.Id);
            else
                _manager.EnableMod(mod.Id);

            await _manager.SaveAsync();
            Refresh();
            SetStatus(mod.Enabled ? $"Disabled '{mod.Name}'." : $"Enabled '{mod.Name}'.", "success");
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, "error");
            Refresh();
        }
    }

    [RelayCommand]
    private async Task RemoveModAsync(ModItemViewModel? mod)
    {
        if (mod == null) return;
        try
        {
            var name = mod.Name;
            _manager.RemoveMod(mod.Id, deleteInstalled: true);
            await _manager.SaveAsync();
            Refresh();
            SetStatus($"Removed '{name}'.", "success");
        }
        catch (Exception ex)
        {
            SetStatus(ex.Message, "error");
        }
    }

    [RelayCommand]
    private async Task EnableAllAsync()
    {
        if (!_manager.IsGameConfigured)
        {
            SetStatus("Set the game directory before enabling mods.", "error");
            return;
        }

        var errors = 0;
        foreach (var mod in _manager.ListMods().Where(m => !m.Enabled).ToList())
        {
            try { _manager.EnableMod(mod.Id); }
            catch { errors++; }
        }
        await _manager.SaveAsync();
        Refresh();
        SetStatus(errors == 0 ? "All mods enabled." : $"Enabled mods with {errors} error(s).", errors == 0 ? "success" : "error");
    }

    [RelayCommand]
    private async Task DisableAllAsync()
    {
        foreach (var mod in _manager.ListMods().Where(m => m.Enabled).ToList())
        {
            try { _manager.DisableMod(mod.Id); }
            catch { /* ignore */ }
        }
        await _manager.SaveAsync();
        Refresh();
        SetStatus("All mods disabled.", "success");
    }

    private void Refresh()
    {
        GameDirectory = string.IsNullOrWhiteSpace(_manager.Config.GameDirectory) ? "Not configured" : _manager.Config.GameDirectory;

        var entries = _manager.ListMods();
        Mods.Clear();
        foreach (var entry in entries)
            Mods.Add(new ModItemViewModel(entry));

        var (total, enabled, _) = _manager.GetStatus();
        TotalMods = total;
        EnabledMods = enabled;
        DisabledMods = total - enabled;
    }

    private void SetStatus(string message, string kind)
    {
        StatusMessage = message;
        StatusKind = kind;
    }
}
