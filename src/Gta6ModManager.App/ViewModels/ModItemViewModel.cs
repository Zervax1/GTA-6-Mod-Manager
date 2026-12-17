using CommunityToolkit.Mvvm.ComponentModel;
using Gta6ModManager.Core.Models;
using Gta6ModManager.Core.Services;

namespace Gta6ModManager.App.ViewModels;

public partial class ModItemViewModel : ObservableObject
{
    public ModItemViewModel(ModEntry entry)
    {
        Id = entry.Id;
        Name = entry.Name;
        FileName = entry.InstalledFileName ?? Path.GetFileName(entry.SourcePath);
        Type = ModClassifier.DisplayName(entry.Type);
        Enabled = entry.Enabled;
        SourcePath = entry.SourcePath;
    }

    public string Id { get; }
    public string Name { get; }
    public string FileName { get; }
    public string Type { get; }
    public string SourcePath { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    [NotifyPropertyChangedFor(nameof(StatusColor))]
    [NotifyPropertyChangedFor(nameof(ToggleLabel))]
    private bool _enabled;

    public string StatusText => Enabled ? "Enabled" : "Disabled";
    public string StatusColor => Enabled ? "#47D18C" : "#9AA4BA";
    public string ToggleLabel => Enabled ? "Disable" : "Enable";

    public void UpdateFrom(ModEntry entry)
    {
        Enabled = entry.Enabled;
    }
}
