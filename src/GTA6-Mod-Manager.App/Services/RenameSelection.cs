using Avalonia.Controls;

namespace Gta6ModManager.App.Services;

// Starting a rename selects a file's name but not its extension, like a file manager does.
public static class RenameSelection
{
    public static void SelectName(TextBox box, bool isFolder)
    {
        var text = box.Text ?? string.Empty;
        var dot = isFolder ? -1 : text.LastIndexOf('.');
        box.SelectionStart = 0;
        box.SelectionEnd = dot > 0 ? dot : text.Length;
    }
}
