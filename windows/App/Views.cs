using System.Windows.Threading;

namespace MdClip;

internal static class Views
{
    internal static int Preview(string text, string notes, Func<(bool Valid, bool Undo, bool StandaloneOnly)> status)
    {
        var window = new PreviewView(text, notes, status);
        window.ShowDialog();
        return window.Action;
    }

    internal static void Hud(string text)
    {
        if (string.IsNullOrEmpty(text))
            return;

        var window = new HudView(text);
        // Die Dispatcher-Schleife hält den STA-Host bis zum Ausblenden am Leben.
        var frame = new DispatcherFrame();
        window.Closed += (_, _) => frame.Continue = false;
        window.Show();
        if (window.IsVisible)
            Dispatcher.PushFrame(frame);
    }

    internal static string? Settings(string mode)
    {
        var window = new SettingsView(mode);
        window.ShowDialog();
        return window.Result;
    }

    internal static string Ask()
    {
        var window = new ReplacementView();
        window.ShowDialog();
        return window.Result;
    }
}
