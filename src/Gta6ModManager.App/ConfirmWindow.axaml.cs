using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Gta6ModManager.App;

public partial class ConfirmWindow : Window
{
    public ConfirmWindow() : this("Confirm", "Are you sure?", "Confirm")
    {
    }

    // Show with ShowDialog<bool?> to tell "cancel" (false) apart from closing the window (null).
    public ConfirmWindow(string title, string message, string confirmText = "Confirm", string cancelText = "Cancel")
    {
        InitializeComponent();
        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;
        ConfirmButton.Content = confirmText;
        CancelButton.Content = cancelText;
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);

    private void OnConfirmClick(object? sender, RoutedEventArgs e) => Close(true);
}
