using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.VisualTree;

namespace Gta6ModManager.App;

// Marks a control as required. In XAML:  local:Required.IsRequired="True"
//
//   TextBox   is an error while it is empty.
//   ComboBox  is an error while nothing is chosen.
//   Button    is an error until it is selected (has the "selected" class, like the platform toggles).
//   Panel     is an error until one of the buttons inside it is selected (a group of toggle buttons).
// Required.Indicator (set in code) names a control to show while it is in error.
//
// An error is shown live: the control gets the "invalid" class (red outline, see AppStyles), a TextBox also gets a red
// alert icon at its right end, and Required.HasError is true so anything can bind to it. Call Validate() before saving: it
// re-checks every required control under a root, shakes the ones in error and says whether all are fine.
// Hidden controls are never an error: hidden themselves or inside something hidden (see IsShown).
// Required.IsQuiet hides the error display (not the error itself) until the user has been in the field and left it, or
// Validate() runs. The runner form uses it only while a brand new runner is being made, so a blank form isn't all red.
public static class Required
{
    public static readonly AttachedProperty<bool> IsRequiredProperty =
        AvaloniaProperty.RegisterAttached<Control, Control, bool>("IsRequired");

    public static readonly AttachedProperty<bool> HasErrorProperty =
        AvaloniaProperty.RegisterAttached<Control, Control, bool>("HasError");

    public static readonly AttachedProperty<bool> IsQuietProperty =
        AvaloniaProperty.RegisterAttached<Control, Control, bool>("IsQuiet");

    public static bool GetIsQuiet(Control c) => c.GetValue(IsQuietProperty);
    public static void SetIsQuiet(Control c, bool value) => c.SetValue(IsQuietProperty, value);

    // Optional: another control (e.g. an alert icon next to a heading) that is shown while this one is in error.
    // Set in code:  Required.SetIndicator(group, icon);
    public static readonly AttachedProperty<Control?> IndicatorProperty =
        AvaloniaProperty.RegisterAttached<Control, Control, Control?>("Indicator");

    public static Control? GetIndicator(Control c) => c.GetValue(IndicatorProperty);
    public static void SetIndicator(Control c, Control? indicator) => c.SetValue(IndicatorProperty, indicator);

    public static bool GetIsRequired(Control c) => c.GetValue(IsRequiredProperty);
    public static void SetIsRequired(Control c, bool value) => c.SetValue(IsRequiredProperty, value);
    public static bool GetHasError(Control c) => c.GetValue(HasErrorProperty);

    static Required()
    {
        IsRequiredProperty.Changed.AddClassHandler<Control>((c, e) =>
        {
            if (e.NewValue is true)
                Hook(c);
            Refresh(c);
        });
        HasErrorProperty.Changed.AddClassHandler<Control>((c, _) => ApplyDisplay(c));
        IsQuietProperty.Changed.AddClassHandler<Control>((c, _) => ApplyDisplay(c));
        // An indicator attached after the error already appeared still shows it.
        IndicatorProperty.Changed.AddClassHandler<Control>((c, e) =>
        {
            if (e.NewValue is Control indicator)
                indicator.IsVisible = ShowsError(c);
        });
    }

    // Keeps a text box's error in step with what is typed. Buttons and groups are refreshed by whoever changes their
    // selection (RefreshAll), because "selected" is just a style class.
    private static void Hook(Control c)
    {
        // Checked again once it is on screen: the first check ran while the form was still being built, before any
        // choice (a selected toggle, a filled-in box) was applied, and must not leave a stale error behind.
        c.Loaded -= OnLoaded;
        c.Loaded += OnLoaded;
        if (c is TextBox box)
        {
            box.TextChanged -= OnTextChanged;
            box.TextChanged += OnTextChanged;
            box.LostFocus -= OnLostFocus;
            box.LostFocus += OnLostFocus;
        }
        else if (c is ComboBox combo)
        {
            combo.SelectionChanged -= OnSelectionChanged;
            combo.SelectionChanged += OnSelectionChanged;
            combo.DropDownClosed -= OnDropDownClosed;
            combo.DropDownClosed += OnDropDownClosed;
        }
    }

    private static void OnLoaded(object? sender, RoutedEventArgs e)
    {
        if (sender is Control c)
            Refresh(c);
    }

    // The user has been in the field and left it: from now on an empty one shows its error.
    private static void OnLostFocus(object? sender, RoutedEventArgs e)
    {
        if (sender is Control c)
            SetIsQuiet(c, false);
    }

    private static void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is Control c)
            Refresh(c);
    }

    private static void OnDropDownClosed(object? sender, EventArgs e)
    {
        if (sender is Control c)
            SetIsQuiet(c, false);
    }

    private static void OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (sender is Control c)
            Refresh(c);
    }

    public static bool IsEmpty(Control c) => c switch
    {
        TextBox box => string.IsNullOrWhiteSpace(box.Text),
        ComboBox combo => combo.SelectedItem is null,
        Button button => !button.Classes.Contains("selected"),
        Panel panel => !panel.GetLogicalDescendants().OfType<Button>().Concat(panel.GetVisualDescendants().OfType<Button>())
            .Any(b => b.Classes.Contains("selected")),
        _ => false
    };

    // Re-checks one control and updates its error state.
    public static void Refresh(Control c) =>
        c.SetValue(HasErrorProperty, GetIsRequired(c) && IsShown(c) && IsEmpty(c));

    // IsEffectivelyVisible only knows about the visual tree, and a section that starts hidden (the runner form's Proton
    // settings) is never laid out, so its fields aren't in it and count as visible. The logical tree has them from the
    // start, so a hidden logical ancestor hides them too.
    private static bool IsShown(Control c) =>
        c.IsEffectivelyVisible && c.GetSelfAndLogicalAncestors().OfType<Visual>().All(v => v.IsVisible);

    // Re-checks every required control under a root (after selections or visibility changed).
    public static void RefreshAll(Visual root)
    {
        foreach (var c in RequiredUnder(root))
            Refresh(c);
    }

    // The visual tree only holds a UserControl's content once it has been laid out; the logical tree has it as soon as
    // the XAML is loaded. Both are walked, so a check during setup reaches every field.
    private static IEnumerable<Control> RequiredUnder(Visual root)
    {
        var all = root.GetVisualDescendants().OfType<Control>();
        if (root is ILogical logical)
            all = all.Concat(logical.GetLogicalDescendants().OfType<Control>());
        return all.Where(GetIsRequired).Distinct();
    }

    // Checks every required control under the root, shakes the ones in error, and returns true when none is.
    public static bool Validate(Visual root)
    {
        var failed = new List<Control>();
        foreach (var c in RequiredUnder(root))
        {
            SetIsQuiet(c, false);   // trying to save shows every error
            Refresh(c);
            if (GetHasError(c))
                failed.Add(c);
        }

        foreach (var c in failed)
            Shake(c);
        return failed.Count == 0;
    }

    // The error is shown unless it is being kept quiet.
    private static bool ShowsError(Control c) => GetHasError(c) && !GetIsQuiet(c);

    private static void ApplyDisplay(Control c)
    {
        var error = ShowsError(c);
        c.Classes.Set("invalid", error);
        if (GetIndicator(c) is { } indicator)
            indicator.IsVisible = error;
        if (c is TextBox box)
            box.InnerRightContent = error ? CreateAlertIcon() : null;
    }

    // The red circle with a cut-out "!".
    private static PathIcon CreateAlertIcon()
    {
        var icon = new PathIcon { Width = 18, Height = 18, Margin = new Thickness(0, 0, 8, 0), IsHitTestVisible = false };
        if (Application.Current?.TryFindResource("IconAlertCircle", out var data) == true && data is Geometry geometry)
            icon.Data = geometry;
        icon.Bind(TemplatedControl.ForegroundProperty, icon.GetResourceObservable("ErrorText"));
        return icon;
    }

    // Marks a control as being in error right now (for a problem found by an action rather than by its own contents,
    // like a command that can't be built yet). It clears the next time the control is re-checked.
    public static void Flag(Control c)
    {
        SetIsQuiet(c, false);
        c.SetValue(HasErrorProperty, true);
        Shake(c);
    }

    // A quick side to side shake. Failing to animate is never an error.
    public static void Shake(Control c)
    {
        if (!Motion.Enabled)
            return;

        try
        {
            if (ElementComposition.GetElementVisual(c) is not { } visual)
                return;

            var start = visual.Offset;
            var shake = visual.Compositor.CreateVector3DKeyFrameAnimation();
            shake.Target = "Offset";
            shake.InsertKeyFrame(0f, start);
            foreach (var (at, dx) in new[] { (0.15f, -9.0), (0.3f, 9.0), (0.45f, -7.0), (0.6f, 7.0), (0.8f, -3.0), (1f, 0.0) })
                shake.InsertKeyFrame(at, new Vector3D(start.X + dx, start.Y, start.Z));
            shake.Duration = TimeSpan.FromMilliseconds(420 / Motion.Rate);
            var pulse = visual.Compositor.CreateScalarKeyFrameAnimation();
            pulse.Target = "Opacity";
            pulse.InsertKeyFrame(0f, 1f);
            pulse.InsertKeyFrame(.4f, .55f);
            pulse.InsertKeyFrame(1f, 1f);
            pulse.Duration = shake.Duration;
            visual.StartAnimation("Opacity", pulse);
            visual.StartAnimation("Offset", shake);
        }
        catch (Exception ex)
        {
            Gta6ModManager.Core.Infrastructure.Log.Warn($"Could not shake a required field: {ex.Message}");
        }
    }
}
