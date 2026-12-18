using Avalonia.Controls;
using Avalonia.Interactivity;
using Gta6ModManager.Core.Services;

namespace Gta6ModManager.App;

public enum ConfigEditResult
{
    None,
    Saved,
    Reset
}

// A plain text editor for one of a mod's configuration files. Show with ShowDialog<ConfigEditResult>.
public partial class ConfigEditorWindow : Window
{
    private readonly string _fileName;
    private readonly ConfigDocument _document = new("", "", false, false, false);

    public ConfigEditorWindow()
    {
        InitializeComponent();
        _fileName = "";
    }

    public ConfigEditorWindow(string modName, string fileName, ConfigDocument document)
    {
        InitializeComponent();
        _fileName = fileName;
        _document = document;

        Title = $"Edit {fileName}";
        TitleText.Text = $"{modName}: {fileName}";
        PathText.Text = document.Path;
        EditorBox.Text = document.Text;
        ResetButton.IsVisible = document.DiffersFromOriginal;
        SaveButton.IsEnabled = false;
        ShowSyntaxWarning();
    }

    // Set when the user saved or reset; the caller reads these and writes the file.
    public string EditedText => EditorBox.Text ?? "";

    private void OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        SaveButton.IsEnabled = !string.Equals(EditorBox.Text ?? "", _document.Text, StringComparison.Ordinal);
        ShowSyntaxWarning();
    }

    private void ShowSyntaxWarning()
    {
        var problem = ModManager.CheckConfigSyntax(_fileName, EditorBox.Text ?? "");
        WarningText.IsVisible = problem is not null;
        WarningText.Text = problem is null ? "" : $"This doesn't parse as valid {System.IO.Path.GetExtension(_fileName).TrimStart('.').ToUpperInvariant()}: {problem} You can still save it.";
    }

    private void OnSaveClick(object? sender, RoutedEventArgs e) => Close(ConfigEditResult.Saved);

    private async void OnResetClick(object? sender, RoutedEventArgs e)
    {
        var confirm = new ConfirmWindow("Reset to original?", $"This replaces '{_fileName}' with the file the mod shipped with and discards your edits.", "Reset", "Cancel");
        if (await confirm.ShowDialog<bool?>(this) == true)
            Close(ConfigEditResult.Reset);
    }

    private async void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        if (SaveButton.IsEnabled)
        {
            var confirm = new ConfirmWindow("Discard changes?", "You have unsaved changes.", "Discard", "Keep editing");
            if (await confirm.ShowDialog<bool?>(this) != true)
                return;
        }

        Close(ConfigEditResult.None);
    }
}
