using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shapes;

namespace MdClip;

internal abstract class ChoiceView : Window
{
    protected readonly StackPanel Layout = new() { Margin = new Thickness(20) };

    protected ChoiceView(string title, string id, double width, bool? dark)
    {
        Title = title;
        Width = width;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ViewTheme.Apply(this, id, dark);
        KeyboardNavigation.SetTabNavigation(Layout, KeyboardNavigationMode.Cycle);
        Content = Layout;
        SourceInitialized += (_, _) =>
        {
            if (!ShowActivated)
                ViewNative.MakePassive(this, clickThrough: false);
        };
    }

    protected void Heading(string text)
    {
        var heading = ViewControls.Label(text, 17);
        heading.FontWeight = FontWeights.SemiBold;
        heading.Margin = new Thickness(0, 0, 0, 8);
        Layout.Children.Add(heading);
    }

    protected void Footer(params Button[] buttons)
    {
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 16, 0, 0),
        };
        foreach (var button in buttons)
        {
            if (actions.Children.Count != 0)
                button.Margin = new Thickness(12, 0, 0, 0);
            actions.Children.Add(button);
        }
        Layout.Children.Add(actions);
    }

    protected Button Choice(string text, string id, bool primary, System.Action action)
    {
        var button = ViewControls.CreateButton(text, id, primary);
        button.Click += (_, _) =>
        {
            action();
            Close();
        };
        return button;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if ((e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
            || (e.Key == Key.Q && Keyboard.Modifiers == ModifierKeys.Control))
        {
            e.Handled = true;
            Close();
        }
    }
}

internal sealed class SettingsView : ChoiceView
{
    private readonly RadioButton always;
    private readonly RadioButton ask;
    private readonly RadioButton safe;
    internal string? Result { get; private set; }

    internal SettingsView(string mode, bool? dark = null) : base(UiText.Pick("Einstellungen — md-clip", "Settings — md-clip"), "md-clip-settings", 562, dark)
    {
        Heading(UiText.Pick("Zwischenablage ersetzen", "Replace clipboard contents"));
        var explanation = ViewControls.Label(UiText.Pick("Wenn md-clip den bisherigen Inhalt der Zwischenablage nicht sichern kann:", "If md-clip cannot back up the current clipboard contents:"), color: ViewColor.Secondary);
        explanation.Margin = new Thickness(0, 0, 0, 12);
        Layout.Children.Add(explanation);

        always = AddOption(UiText.Pick("Trotzdem ersetzen", "Replace anyway"), "md-clip-mode-always", mode is not ("safe" or "ask"));
        ask = AddOption(UiText.Pick("Vor dem Ersetzen fragen", "Ask before replacing"), "md-clip-mode-ask", mode == "ask");
        safe = AddOption(UiText.Pick("Ersetzen abbrechen", "Cancel replacement"), "md-clip-mode-safe", mode == "safe");

        var cancel = Choice(UiText.Pick("Abbrechen", "Cancel"), "md-clip-settings-cancel", false, () => { });
        var save = Choice(UiText.Pick("Speichern", "Save"), "md-clip-settings-save", true, Save);
        save.IsDefault = true;
        Footer(cancel, save);
        Loaded += (_, _) =>
        {
            if (IsActive)
                Keyboard.Focus(always.IsChecked == true ? always : ask.IsChecked == true ? ask : safe);
        };
    }

    private RadioButton AddOption(string text, string id, bool selected)
    {
        var button = new RadioButton
        {
            Content = text,
            GroupName = "ReplacementMode",
            IsChecked = selected,
            MinHeight = 32,
            Padding = new Thickness(0, 3, 0, 3),
            Template = RadioTemplate(),
        };
        AutomationProperties.SetAutomationId(button, id);
        Layout.Children.Add(button);
        return button;
    }

    private static ControlTemplate RadioTemplate()
    {
        var row = new FrameworkElementFactory(typeof(StackPanel));
        row.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        row.SetValue(Panel.BackgroundProperty, System.Windows.Media.Brushes.Transparent);
        var indicator = new FrameworkElementFactory(typeof(Grid));
        indicator.SetValue(WidthProperty, 16.0);
        indicator.SetValue(HeightProperty, 16.0);
        indicator.SetValue(MarginProperty, new Thickness(0, 0, 8, 0));
        indicator.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        var ring = new FrameworkElementFactory(typeof(Ellipse), "Ring");
        ring.SetValue(Shape.StrokeThicknessProperty, 1.0);
        ring.SetResourceReference(Shape.StrokeProperty, ViewColor.Secondary);
        indicator.AppendChild(ring);
        var dot = new FrameworkElementFactory(typeof(Ellipse), "Dot");
        dot.SetValue(MarginProperty, new Thickness(4));
        dot.SetValue(VisibilityProperty, Visibility.Hidden);
        dot.SetResourceReference(Shape.FillProperty, ViewColor.Accent);
        indicator.AppendChild(dot);
        row.AppendChild(indicator);
        var caption = new FrameworkElementFactory(typeof(ContentPresenter));
        caption.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        row.AppendChild(caption);
        var template = new ControlTemplate(typeof(RadioButton)) { VisualTree = row };
        var selected = new Trigger { Property = RadioButton.IsCheckedProperty, Value = true };
        selected.Setters.Add(new Setter(VisibilityProperty, Visibility.Visible, "Dot"));
        selected.Setters.Add(new Setter(Shape.StrokeProperty, new DynamicResourceExtension(ViewColor.Accent), "Ring"));
        template.Triggers.Add(selected);
        var focused = new Trigger { Property = IsKeyboardFocusedProperty, Value = true };
        focused.Setters.Add(new Setter(Shape.StrokeProperty, new DynamicResourceExtension(ViewColor.Accent), "Ring"));
        focused.Setters.Add(new Setter(Shape.StrokeThicknessProperty, 2.0, "Ring"));
        template.Triggers.Add(focused);
        return template;
    }

    private void Save() => Result = always.IsChecked == true ? "always" : ask.IsChecked == true ? "ask" : "safe";
}

internal sealed class ReplacementView : ChoiceView
{
    internal string Result { get; private set; } = "cancel";

    internal ReplacementView(bool? dark = null) : base(UiText.Pick("Zwischenablage ersetzen — md-clip", "Replace Clipboard Contents — md-clip"), "md-clip-replace-confirmation", 508, dark)
    {
        Heading(UiText.Pick("Der aktuelle Inhalt der Zwischenablage kann beim Ersetzen verloren gehen. Trotzdem ersetzen?", "You may lose the current clipboard contents. Replace them anyway?"));
        var cancel = Choice(UiText.Pick("Abbrechen", "Cancel"), "md-clip-replace-cancel", true, () => Result = "cancel");
        cancel.IsDefault = true;
        var once = Choice(UiText.Pick("Einmal ja", "Just Once"), "md-clip-replace-once", false, () => Result = "once");
        var always = Choice(UiText.Pick("Immer ja", "Always"), "md-clip-replace-always", false, () => Result = "always");
        Footer(cancel, once, always);
        Loaded += (_, _) =>
        {
            if (IsActive)
                Keyboard.Focus(cancel);
        };
    }
}
