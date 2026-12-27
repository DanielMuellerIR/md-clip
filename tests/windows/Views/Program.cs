using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MdClip;

internal static class Program
{
    // Dieselben Inhalte und Zustände wie PreviewSelfTest in
    // tests/md-clip-preview-test-main.swift.
    private const string Markdown = "# Vorschau mit Unicode ☀\n\n- Ein Listenpunkt\n- Noch ein Punkt\n\n"
        + "```sh\nprintf '%s' \\\n  '\\# unverändert'\n```\n\n"
        + "[Beispiellink](https://example.invalid/)\n";
    private static readonly string Notes = UiText.German ? "Quelle: HTML\nZielformat: gfm\n\n"
        + "md-clip: Vereinfachung: 2 Tabellenzellen; Blockgrenzen und Umbrüche zusammengeführt.\n"
        + "md-clip: Vereinfachung: 1 Bild auf Alternativtext reduziert.\n"
        + "Weitere Hinweise bleiben vollständig scrollbar."
        : "Source: HTML\nTarget format: gfm\n\n"
        + "md-clip: Simplified: 2 table cells; merged block boundaries and line breaks.\n"
        + "md-clip: Simplified: 1 image reduced to alt text.\n"
        + "Scroll to read more notes.";
    private const string HudMessage = "HTML → Markdown kopiert";

    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--show", var name])
            return Show(name);
        if (args is not ["--capture", var directory])
        {
            Console.Error.WriteLine("Aufruf: Views --capture VERZEICHNIS | --show preview|preview-dark|settings|ask|hud");
            return 64;
        }

        int result = 1;
        Dispatcher.CurrentDispatcher.BeginInvoke(async () =>
        {
            try
            {
                await Run(directory);
                result = 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine(error);
            }
            finally
            {
                Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
            }
        });
        Dispatcher.Run();
        return result;
    }

    private static int Show(string name)
    {
        switch (name)
        {
            case "preview":
                return Views.Preview(Markdown, Notes, () => (true, true, false));
            case "preview-dark":
                var preview = new PreviewView(Markdown, Notes, () => (true, true, false), dark: true);
                preview.ShowDialog();
                return preview.Action;
            case "settings":
                Console.WriteLine(Views.Settings("ask"));
                return 0;
            case "ask":
                Console.WriteLine(Views.Ask());
                return 0;
            case "hud":
                Views.Hud(HudMessage);
                return 0;
            default:
                return 64;
        }
    }

    private static async Task Run(string directory)
    {
        Directory.CreateDirectory(directory);
        nint foreground = GetForegroundWindow();
        var frames = new Dictionary<string, object>();
        foreach (bool dark in new[] { false, true })
        {
            string suffix = dark ? "dark" : "light";
            int mode = 1;
            var preview = Background(new PreviewView(Markdown, Notes, () => Volatile.Read(ref mode) switch
            {
                2 => (true, false, true),
                1 => (true, true, false),
                0 => (false, false, false),
                _ => throw new InvalidOperationException("Statusfehler im Test"),
            }, dark));
            var accept = Find<Button>(preview, "md-clip-preview-accept");
            var undo = Find<Button>(preview, "md-clip-preview-undo");
            var markdown = Find<TextBox>(preview, "md-clip-preview-content");
            var notes = Find<TextBox>(preview, "md-clip-preview-notes");
            var status = Find<TextBlock>(preview, "md-clip-preview-status");
            await Until(() => accept.IsEnabled && undo.IsEnabled, "Verfügbare Aktionen wurden nicht freigegeben.");
            Check(status.Text == (UiText.German ? "Bereit zum Übernehmen." : "Ready to apply."), "Statusmeldung der gültigen Vorschau fehlt.");
            AssertFont(accept, "Geist");
            AssertFont(notes, "Geist");
            AssertFont(markdown, "Geist Mono");
            AssertDocument(markdown, Markdown, (UiText.German ? "Markdown-Ergebnis" : "Markdown output"));
            AssertDocument(notes, Notes, (UiText.German ? "Quelle und Konvertierungshinweise" : "Source and conversion notes"));
            markdown.Select(2, 8);
            Check(markdown.SelectedText == "Vorschau", "Markdown kann nicht ausgewählt werden.");
            markdown.Select(0, 0);
            PreviewFrame(preview, "ready-" + suffix, 860, 660);

            Volatile.Write(ref mode, 2);
            await Until(() => accept.IsEnabled && !undo.IsEnabled && status.Text.Contains("md-clip --undo"),
                "Beim Vorgängerdienst fehlt der Hinweis zur eigenständigen Rücknahme.");
            Volatile.Write(ref mode, 0);
            await Until(() => !accept.IsEnabled && !undo.IsEnabled, "Ungültige Aktionen wurden nicht gesperrt.");
            var disabled = InvokeProvider(accept);
            try
            {
                disabled.Invoke();
                throw new InvalidOperationException("UI Automation hat eine gesperrte Aktion angenommen.");
            }
            catch (ElementNotEnabledException)
            {
                Check(preview.IsVisible, "Die abgelehnte Aktion muss die Vorschau offen lassen.");
            }
            preview.Width = preview.MinWidth;
            preview.Height = preview.MinHeight;
            PreviewFrame(preview, "invalid-small-" + suffix, 640, 520);

            ViewNative.FitPreview(preview, new Size(860, 660), new Size(640, 520),
                new Size(16, 40), new Size(960, 500));
            var compact = Capture(preview, "compact-" + suffix);
            Check(preview.Height <= 500 && preview.MinHeight <= 500, "Arbeitsfläche überschritten.");
            foreach (var action in new[] { accept, undo, Find<Button>(preview, "md-clip-preview-cancel") })
            {
                var rect = new Rect(action.TranslatePoint(new Point(), preview), action.RenderSize);
                Check(new Rect(compact).Contains(rect) && rect.Height >= 28, "Aktion auf kleiner Arbeitsfläche abgeschnitten.");
            }
            Check(markdown.ActualHeight > 0, "Inhalt auf kleiner Arbeitsfläche fehlt.");
            ViewNative.FitPreview(preview, new Size(860, 660), new Size(640, 520),
                new Size(16, 40), new Size(430, 390));
            var narrow = Capture(preview, "narrow-" + suffix);
            var scroll = Descendants(preview).OfType<ScrollViewer>().First(item => item.Content is Grid);
            scroll.ScrollToEnd();
            preview.UpdateLayout();
            Check(scroll.VerticalOffset > 0 && status.TranslatePoint(new Point(), preview).Y < undo.TranslatePoint(new Point(), preview).Y,
                "Der Status ist auf kleiner Arbeitsfläche nicht erreichbar.");
            foreach (var action in new[] { accept, undo, Find<Button>(preview, "md-clip-preview-cancel") })
                Check(new Rect(narrow).Contains(new Rect(action.TranslatePoint(new Point(), preview), action.RenderSize)),
                    "Aktion auf schmaler Arbeitsfläche abgeschnitten.");
            ViewNative.FitPreview(preview, new Size(860, 660), new Size(640, 520),
                new Size(16, 40), new Size(256, 390));
            var tiny = Capture(preview, "tiny-" + suffix);
            double previousBottom = 0;
            foreach (var action in new[] { undo, Find<Button>(preview, "md-clip-preview-cancel"), accept })
            {
                var rect = new Rect(action.TranslatePoint(new Point(), preview), action.RenderSize);
                Check(rect.Left >= 19 && rect.Right <= tiny.Width - 19 && rect.Top >= previousBottom &&
                    rect.Bottom <= tiny.Height && rect.Height >= 28 && Peer(action).GetName().Length > 0,
                    "Aktionen bei 256 Punkten nicht vollständig bedienbar: " + rect);
                previousBottom = rect.Bottom;
            }
            Volatile.Write(ref mode, -1);
            await Until(() => status.Text.Contains((UiText.German ? "fehlgeschlagen" : "Could not check")), "Statusfehler wurde nicht angezeigt.");
            Check(!accept.IsEnabled && !undo.IsEnabled, "Statusfehler muss Übernehmen und Undo sperren.");
            preview.Close();
            Check(preview.Action == 4, "Schließen muss Abbrechen liefern.");

            var settings = Background(new SettingsView("ask", dark));
            Capture(settings, "settings-" + suffix);
            Check(Find<RadioButton>(settings, "md-clip-mode-ask").IsChecked == true,
                "Der übergebene Einstellungswert ist nicht ausgewählt.");
            Find<RadioButton>(settings, "md-clip-mode-safe").IsChecked = true;
            InvokeProvider(Find<Button>(settings, "md-clip-settings-save")).Invoke();
            await Until(() => !settings.IsVisible, "Speichern hat die Einstellungen nicht geschlossen.");
            Check(settings.Result == "safe", "Speichern hat den gewählten Wert nicht zurückgegeben.");

            var replacement = Background(new ReplacementView(dark));
            Capture(replacement, "ask-" + suffix);
            InvokeProvider(Find<Button>(replacement, "md-clip-replace-once")).Invoke();
            await Until(() => !replacement.IsVisible, "Einmal ja hat das Fenster nicht geschlossen.");
            Check(replacement.Result == "once", "Einmal ja hat den falschen Wert zurückgegeben.");

            var hud = Background(new HudView(HudMessage, dismiss: false, dark: dark));
            Capture(hud, "hud-" + suffix);
            Check(Find<TextBlock>(hud, "md-clip-hud-message").Text == HudMessage, "HUD-Meldung fehlt.");
            hud.Close();
        }

        foreach (var (action, id) in new[] { (0, "accept"), (4, "cancel"), (5, "undo") })
        {
            var preview = Background(new PreviewView(Markdown, "Quelle: HTML", () => (true, true, false)));
            var button = Find<Button>(preview, "md-clip-preview-" + id);
            await Until(() => button.IsEnabled, "Aktion wurde nicht freigegeben: " + id);
            InvokeProvider(button).Invoke();
            await Until(() => !preview.IsVisible, "Aktion hat die Vorschau nicht geschlossen: " + id);
            Check(preview.Action == action, "Falsches Aktionsergebnis: " + id);
        }

        string large = string.Join('\n', Enumerable.Range(0, 18000).Select(index =>
            $"Zeile {index}: langer Inhalt mit Umlauten und Emoji ☀ — Backslash \\# bleibt erhalten.")) + "\nENDMARKER";
        var largePreview = Background(new PreviewView(large, "Quelle: Klartext\nZielformat: unverändert", () => (true, false, false)));
        var largeBox = Find<TextBox>(largePreview, "md-clip-preview-content");
        AssertDocument(largeBox, large, (UiText.German ? "Markdown-Ergebnis" : "Markdown output"));
        double initial = largeBox.VerticalOffset;
        var textProvider = (ITextProvider)Peer(largeBox).GetPattern(PatternInterface.Text)!;
        var end = textProvider.DocumentRange.FindText("ENDMARKER", backward: true, ignoreCase: false);
        Check(end is not null, "Die UI Automation findet das Textende nicht.");
        // WPF formatiert große Dokumente im Hintergrund. Erst die Zielzeile
        // vermessen, dann den sichtbaren Bereich über UI Automation prüfen.
        largeBox.ScrollToLine(largeBox.GetLineIndexFromCharacterIndex(large.Length - 1));
        largeBox.UpdateLayout();
        await Until(() => {
            var rect = largeBox.GetRectFromCharacterIndex(large.Length - 1);
            return largeBox.VerticalOffset > initial && !rect.IsEmpty && rect.Top >= 0 &&
                rect.Bottom <= largeBox.ActualHeight && end!.GetBoundingRectangles().Length > 0 &&
                textProvider.GetVisibleRanges().Any(range => range.GetText(-1).Contains("ENDMARKER"));
        }, "Das Textende ist beim Scrollen nicht sichtbar.");
        Capture(largePreview, "large-end");
        largePreview.Close();

        Check(GetForegroundWindow() == foreground, "Hintergrundtest hat den Vordergrund geändert.");
        File.WriteAllText(Path.Combine(directory, "result.json"), JsonSerializer.Serialize(new
        {
            frames,
            appearance_modes = 2,
            scrolled = true,
            end_marker_visible = true,
            focus_preserved = true,
            verified_actions = new[] { "accept", "cancel", "undo" },
        }, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine("OK: Geometrie, Hell/Dunkel, Status, UI Automation, Dialoge, sichtbares Textende und Vordergrund.");

        void PreviewFrame(PreviewView window, string name, int width, int height)
        {
            var measured = Capture(window, name);
            Check(Math.Abs(measured.Width - width) <= 1 && Math.Abs(measured.Height - height) <= 1,
                $"Falsche Clientfläche {name}: {measured} statt {width}×{height} DIPs.");
            // Zusätzlich zur nativen Monitor-DPI dieselbe echte WPF-Ansicht in
            // drei Ausgabeauflösungen rendern, ohne Systemeinstellungen zu ändern.
            // Das prüft den Renderer, keinen Wechsel des physischen Monitors.
            foreach (int percent in new[] { 100, 150, 200 })
            {
                double scale = percent / 100.0;
                var raster = new RenderTargetBitmap((int)Math.Round(measured.Width * scale),
                    (int)Math.Round(measured.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                raster.Render(window);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(raster));
                using var output = File.Create(Path.Combine(directory, name + "-" + percent + ".png"));
                encoder.Save(output);
            }
            var bounds = new Rect(measured);
            // Logische Koordinaten der AppKit-Referenz mit denselben Testdaten.
            // In der kleinen deutschen Ansicht belegen Erklärung und Status je zwei Zeilen.
            void Match(FrameworkElement element, Rect expected)
            {
                var actual = new Rect(element.TranslatePoint(new Point(), window), element.RenderSize);
                Check(Math.Abs(actual.Left - expected.Left) <= 1 && Math.Abs(actual.Top - expected.Top) <= 1 &&
                    Math.Abs(actual.Right - expected.Right) <= 1 && Math.Abs(actual.Bottom - expected.Bottom) <= 1,
                    $"Abweichende Geometrie in {name}: {actual} statt {expected}.");
            }
            var notesTop = UiText.German && width == 640 ? 109 : 94;
            Match(Find<TextBox>(window, "md-clip-preview-notes"), new Rect(20, notesTop, width - 40, 112));
            foreach (string id in new[] { "undo", "cancel", "accept" })
            {
                var button = Find<Button>(window, "md-clip-preview-" + id);
                var rect = new Rect(button.TranslatePoint(new Point(), window), button.RenderSize);
                Check(bounds.Contains(rect) && rect.Width >= 60 && rect.Height >= 28,
                    $"Button {id} außerhalb der Ansicht oder zu klein: {rect}.");
                Match(button, id switch
                {
                    "undo" => new Rect(20, height - 52, 219.5, 32),
                    "cancel" => new Rect(width - 225, height - 52, 90.5, 32),
                    _ => new Rect(width - 122.5, height - 52, 102.5, 32),
                });
            }

            var text = Find<TextBox>(window, "md-clip-preview-content");
            if (UiText.German || width == 860)
                Match(text, width == 860 ? new Rect(20, 214, 820, 363) : new Rect(20, 229, 600, 193));
            else
                Match(text, new Rect(20, 214, 600, 223));
            Check(text.ActualHeight >= 120 && text.TextWrapping == TextWrapping.Wrap, "Markdown-Bereich zu klein oder ohne Umbruch.");
        }

        Size Capture(Window window, string name)
        {
            window.UpdateLayout();
            nint handle = new WindowInteropHelper(window).Handle;
            Check(GetClientRect(handle, out var rect), "Clientfläche nicht messbar: " + name);
            var dpi = VisualTreeHelper.GetDpi(window);
            var bitmap = new RenderTargetBitmap(rect.Right, rect.Bottom, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            bitmap.Render(window);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(directory, name + ".png"));
            png.Save(file);
            double width = rect.Right / dpi.DpiScaleX;
            double height = rect.Bottom / dpi.DpiScaleY;
            frames.Add(name, new { width, height, dpi = dpi.PixelsPerInchX });
            return new Size(width, height);
        }
    }

    private static T Background<T>(T window) where T : Window
    {
        Check(window.Language.IetfLanguageTag.Equals(UiText.Pick("de-DE", "en-US"), StringComparison.OrdinalIgnoreCase),
            "Falsche Sprache für Bedienungshilfen: " + window.Title);
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.Show();
        window.UpdateLayout();
        return window;
    }

    private static void AssertDocument(TextBox box, string expected, string name)
    {
        var peer = Peer(box);
        var provider = (IValueProvider)peer.GetPattern(PatternInterface.Value)!;
        Check(peer.GetName() == name && provider.IsReadOnly && provider.Value == expected, "Falscher schreibgeschützter UIA-Text: " + name);
    }

    private static FrameworkElementAutomationPeer Peer(FrameworkElement element)
        => (FrameworkElementAutomationPeer)UIElementAutomationPeer.CreatePeerForElement(element)!;

    private static IInvokeProvider InvokeProvider(Button button) => (IInvokeProvider)Peer(button).GetPattern(PatternInterface.Invoke)!;

    private static T Find<T>(DependencyObject root, string id) where T : FrameworkElement
        => Descendants(root).OfType<T>().Single(element => AutomationProperties.GetAutomationId(element) == id);

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            foreach (var child in Descendants(VisualTreeHelper.GetChild(root, index)))
                yield return child;
        }
    }

    private static async Task Until(Func<bool> condition, string message)
    {
        var elapsed = Stopwatch.StartNew();
        while (!condition())
        {
            Check(elapsed.Elapsed < TimeSpan.FromSeconds(6), message);
            await Task.Delay(20);
        }
    }

    private static void AssertFont(Control control, string family)
    {
        var face = new Typeface(control.FontFamily, control.FontStyle, control.FontWeight, control.FontStretch);
        Check(face.TryGetGlyphTypeface(out var font) && font.FamilyNames.Values.Contains(family),
            $"Private Schrift {family} fehlt für {AutomationProperties.GetAutomationId(control)}.");
    }

    private static void Check(bool success, string message)
    {
        if (!success)
            throw new InvalidOperationException(message);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect32
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClientRect(nint handle, out Rect32 rect);
}
