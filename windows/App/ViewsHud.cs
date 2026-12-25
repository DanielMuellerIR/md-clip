using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace MdClip;

internal sealed class HudView : Window
{
    private const double ScreenMargin = 16;
    private const double HorizontalPadding = 20;
    private const double VerticalPadding = 12;
    private readonly TextBlock label;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1.8) };
    private ViewNative.NativeRect area;
    private bool positioned;

    internal HudView(string text, bool dismiss = true, bool? dark = null)
    {
        Title = "md-clip";
        ShowActivated = false;
        ShowInTaskbar = false;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Topmost = true;
        Focusable = false;
        IsHitTestVisible = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        Opacity = dismiss && SystemParameters.ClientAreaAnimation ? 0 : 1;
        ViewTheme.Apply(this, "md-clip-hud", dark);
        Background = Brushes.Transparent;

        label = ViewControls.Label(text, 15, ViewColor.HudText);
        label.FontWeight = FontWeights.Medium;
        label.MaxWidth = 560;
        AutomationProperties.SetAutomationId(label, "md-clip-hud-message");
        var panel = new Border
        {
            Padding = new Thickness(HorizontalPadding, VerticalPadding, HorizontalPadding, VerticalPadding),
            CornerRadius = new CornerRadius(12),
            ClipToBounds = true,
            Child = label,
        };
        panel.SetResourceReference(Border.BackgroundProperty, ViewColor.Hud);
        Content = panel;
        SourceInitialized += (_, _) =>
        {
            ViewNative.MakePassive(this, clickThrough: true);
            positioned = ViewNative.TryActiveWorkArea(out area);
            if (positioned)
                ViewNative.MovePassive(this, area.Left, area.Top);
        };
        Loaded += (_, _) =>
        {
            if (positioned)
            {
                var dpi = VisualTreeHelper.GetDpi(this);
                label.MaxWidth = Math.Clamp(area.Width / dpi.DpiScaleX - 2 * (ScreenMargin + HorizontalPadding), 1, 560);
                label.MaxHeight = Math.Max(1, area.Height / dpi.DpiScaleY - 2 * (ScreenMargin + VerticalPadding));
                UpdateLayout();
                Position();
            }

            if (dismiss)
            {
                if (SystemParameters.ClientAreaAnimation)
                    BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromSeconds(0.18)));
                timer.Start();
            }
        };
        SizeChanged += (_, _) => Position();
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!SystemParameters.ClientAreaAnimation)
            {
                Close();
                return;
            }

            var fade = new DoubleAnimation(0, TimeSpan.FromSeconds(0.4));
            fade.Completed += (_, _) => Close();
            BeginAnimation(OpacityProperty, fade);
        };
        Closed += (_, _) => timer.Stop();
    }

    private void Position()
    {
        if (!positioned || !IsLoaded)
            return;

        var dpi = VisualTreeHelper.GetDpi(this);
        int width = (int)Math.Round(ActualWidth * dpi.DpiScaleX);
        int height = (int)Math.Round(ActualHeight * dpi.DpiScaleY);
        int x = area.Left + (area.Width - width) / 2;
        int y = Math.Max(area.Top + (int)Math.Round(ScreenMargin * dpi.DpiScaleY),
            area.Bottom - height - (int)Math.Round(area.Height * 0.12));
        ViewNative.MovePassive(this, x, y);
    }
}
