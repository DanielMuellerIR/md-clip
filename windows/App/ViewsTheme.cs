using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace MdClip;

internal enum ViewColor
{
    Window, Text, Secondary, TextBox, Outline, Button, ButtonText, Disabled, Hover, Pressed,
    Accent, AccentText, AccentHover, AccentPressed, Warning, Error, Hud, HudText,
}

internal sealed class ViewTheme
{
    private static readonly FontFamily InterfaceFont = new(new Uri("pack://application:,,,/"), "./Fonts/#Geist, Segoe UI");
    internal static readonly FontFamily MonoFont = new(new Uri("pack://application:,,,/"), "./Fonts/#Geist Mono, Cascadia Mono, Consolas");

    internal static void Apply(Window window, string automationId, bool? darkOverride = null)
    {
        var theme = new ViewTheme(window, darkOverride);
        window.FontFamily = InterfaceFont;
        window.FontSize = 13;
        window.UseLayoutRounding = true;
        window.SnapsToDevicePixels = true;
        window.Language = System.Windows.Markup.XmlLanguage.GetLanguage(UiText.Pick("de-DE", "en-US"));
        window.SetResourceReference(Control.ForegroundProperty, ViewColor.Text);
        window.SetResourceReference(Control.BackgroundProperty, ViewColor.Window);
        AutomationProperties.SetAutomationId(window, automationId);
        theme.Refresh();
        window.SourceInitialized += (_, _) => theme.RefreshTitlebar();
        SystemEvents.UserPreferenceChanged += theme.OnPreferenceChanged;
        window.Closed += (_, _) => SystemEvents.UserPreferenceChanged -= theme.OnPreferenceChanged;
    }

    private readonly Window window;
    private readonly bool? darkOverride;
    private bool dark;

    private ViewTheme(Window window, bool? darkOverride)
    {
        this.window = window;
        this.darkOverride = darkOverride;
    }

    private void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs args)
    {
        if (args.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color
            or UserPreferenceCategory.Accessibility or UserPreferenceCategory.VisualStyle)
            _ = window.Dispatcher.InvokeAsync(Refresh);
    }

    private void Refresh()
    {
        dark = darkOverride ?? Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
            "AppsUseLightTheme", 1) is 0;

        if (SystemParameters.HighContrast)
        {
            SetHighContrast();
        }
        else
        {
            Set(ViewColor.Window, 0xFFFFFF, 0x1E1E1E);
            Set(ViewColor.Text, 0x272727, 0xDDDDDD);
            Set(ViewColor.Secondary, 0x393939, 0xCCCCCC);
            Set(ViewColor.TextBox, 0xFFFFFF, 0x1E1E1E);
            Set(ViewColor.Outline, 0xE5E5E5, 0x363636);
            Set(ViewColor.Button, 0xEBEBEB, 0x303030);
            Set(ViewColor.ButtonText, 0x262626, 0xE2E2E2);
            Set(ViewColor.Disabled, 0x777777, 0x909090);
            Set(ViewColor.Hover, 0xEAEAEA, 0x424242);
            Set(ViewColor.Pressed, 0xDADADA, 0x4C4C4C);
            Set(ViewColor.Accent, 0x006AD9, 0x006AD9);
            Set(ViewColor.AccentText, 0xFFFFFF, 0xFFFFFF);
            Set(ViewColor.AccentHover, 0x005FC3, 0x147BEA);
            Set(ViewColor.AccentPressed, 0x004FA4, 0x0059B6);
            Set(ViewColor.Warning, 0x995000, 0xFF9230);
            Set(ViewColor.Error, 0xBC2029, 0xFF6265);
            Set(ViewColor.Hud, 0xEA282828, 0xEE272727);
            Set(ViewColor.HudText, 0xF5F5F5, 0xF5F5F5);
        }

        RefreshTitlebar();
    }

    private void SetHighContrast()
    {
        var colors = window.Resources;
        colors[ViewColor.Window] = SystemColors.WindowBrush;
        colors[ViewColor.Text] = SystemColors.WindowTextBrush;
        colors[ViewColor.Secondary] = SystemColors.WindowTextBrush;
        colors[ViewColor.TextBox] = SystemColors.WindowBrush;
        colors[ViewColor.Outline] = SystemColors.WindowTextBrush;
        colors[ViewColor.Button] = SystemColors.ControlBrush;
        colors[ViewColor.ButtonText] = SystemColors.ControlTextBrush;
        colors[ViewColor.Disabled] = SystemColors.GrayTextBrush;
        colors[ViewColor.Hover] = SystemColors.ControlBrush;
        colors[ViewColor.Pressed] = SystemColors.ControlBrush;
        colors[ViewColor.Accent] = SystemColors.HighlightBrush;
        colors[ViewColor.AccentText] = SystemColors.HighlightTextBrush;
        colors[ViewColor.AccentHover] = SystemColors.HighlightBrush;
        colors[ViewColor.AccentPressed] = SystemColors.HighlightBrush;
        colors[ViewColor.Warning] = SystemColors.WindowTextBrush;
        colors[ViewColor.Error] = SystemColors.WindowTextBrush;
        colors[ViewColor.Hud] = SystemColors.WindowBrush;
        colors[ViewColor.HudText] = SystemColors.WindowTextBrush;
    }

    private void Set(ViewColor role, uint light, uint darkValue)
    {
        uint value = dark ? darkValue : light;
        byte alpha = value > 0xFFFFFF ? (byte)(value >> 24) : (byte)255;
        var brush = new SolidColorBrush(Color.FromArgb(alpha, (byte)(value >> 16), (byte)(value >> 8), (byte)value));
        brush.Freeze();
        window.Resources[role] = brush;
    }

    private void RefreshTitlebar()
    {
        if (window.WindowStyle != WindowStyle.None)
            ViewNative.SetDarkTitlebar(window, dark && !SystemParameters.HighContrast);
    }
}

internal static class ViewControls
{
    internal static TextBlock Label(string text, double size = 12, ViewColor color = ViewColor.Text)
    {
        var label = new TextBlock
        {
            Text = text,
            FontSize = size,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = Math.Ceiling(size * 1.17),
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
        };
        label.SetResourceReference(TextBlock.ForegroundProperty, color);
        return label;
    }

    internal static Button CreateButton(string label, string id, bool primary = false)
    {
        var button = new Button
        {
            Content = label,
            MinHeight = 32,
            Padding = new Thickness(12, 2, 12, 2),
            VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Template = ButtonTemplate(primary, id.StartsWith("md-clip-preview-", StringComparison.Ordinal)),
        };
        AutomationProperties.SetAutomationId(button, id);
        return button;
    }

    private static ControlTemplate ButtonTemplate(bool primary, bool preview)
    {
        var border = new FrameworkElementFactory(typeof(Border), "Frame");
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(preview ? 6 : 8));
        if (preview)
        {
            // Die Schaltflächen bleiben 32 Punkte hoch bedienbar, der sichtbare
            // Hintergrund misst wie in der AppKit-Vorschau 24 Punkte.
            border.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 4, 0, 4));
        }
        border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        border.SetResourceReference(Border.BackgroundProperty, primary ? ViewColor.Accent : ViewColor.Button);
        border.SetResourceReference(Border.BorderBrushProperty, primary ? ViewColor.Accent : ViewColor.Outline);
        border.SetResourceReference(TextElementForeground, primary ? ViewColor.AccentText : ViewColor.ButtonText);
        // Im Template erbt die Beschriftung auch beim Umbruch die Textfarbe
        // des Rahmens (Dunkelmodus, primäre und deaktivierte Schaltflächen).
        var presenter = new FrameworkElementFactory(preview ? typeof(TextBlock) : typeof(ContentPresenter));
        if (preview)
        {
            presenter.SetValue(TextBlock.TextProperty, new TemplateBindingExtension(ContentControl.ContentProperty));
            presenter.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
            presenter.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Center);
        }
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        presenter.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(Control.PaddingProperty));
        border.AppendChild(presenter);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        template.Triggers.Add(ButtonBackground(UIElement.IsMouseOverProperty, primary ? ViewColor.AccentHover : ViewColor.Hover));
        template.Triggers.Add(ButtonBackground(Button.IsPressedProperty, primary ? ViewColor.AccentPressed : ViewColor.Pressed));

        var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
        focus.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension(ViewColor.Accent), "Frame"));
        template.Triggers.Add(focus);

        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension(ViewColor.Button), "Frame"));
        disabled.Setters.Add(new Setter(Border.BorderBrushProperty, new DynamicResourceExtension(ViewColor.Outline), "Frame"));
        disabled.Setters.Add(new Setter(TextElementForeground, new DynamicResourceExtension(ViewColor.Disabled), "Frame"));
        template.Triggers.Add(disabled);
        return template;
    }

    private static readonly DependencyProperty TextElementForeground = System.Windows.Documents.TextElement.ForegroundProperty;

    private static Trigger ButtonBackground(DependencyProperty property, ViewColor color)
    {
        var trigger = new Trigger { Property = property, Value = true };
        trigger.Setters.Add(new Setter(Border.BackgroundProperty, new DynamicResourceExtension(color), "Frame"));
        return trigger;
    }

    internal static void Place(Grid grid, UIElement element, int row, int column = 0)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
    }
}
