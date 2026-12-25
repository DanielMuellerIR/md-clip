using System.Diagnostics;
using System.Text;

namespace MdClip;

// Beide Einstiegspunkte verwenden dieselbe Vorbereitung, Konvertierung und Freigabe.
public interface IInteraction
{
    void Log(string message);
    void Notify(string message);
    string Ask();
    int Preview(string text, string notes, string token);
    bool Confirm(byte[] bytes);
}

public static class Workflow
{
    public static string Version => typeof(Workflow).Assembly.GetName().Version!.ToString(3);
    public static string AppPath => Path.Combine(AppContext.BaseDirectory, "md-clip-app.exe");

    public static Process LaunchApp(string action, bool pipe = false)
    {
        var start = new ProcessStartInfo(AppPath)
        {
            UseShellExecute = false, RedirectStandardInput = pipe, CreateNoWindow = true
        };
        start.ArgumentList.Add(action);
        return Process.Start(start) ?? throw new ClipException(2, "md-clip-App konnte nicht starten.");
    }

    public static int Run(Options options, IInteraction ui)
    {
        void Success(string status, string notice)
        {
            if (options.Quiet) return;
            ui.Log(status);
            if (options.Notify)
            {
                // Ein blockiertes HUD darf keinen schon erfolgten Schreibvorgang entwerten.
                try { ui.Notify(notice); }
                catch (Exception) { ui.Log("Die Einblendung ist nicht verfügbar."); }
            }
        }
        void Undo(string? previewToken = null)
        {
            if (previewToken == null) ClipboardService.Undo();
            else ClipboardService.UndoPreview(previewToken);
            const string text = "Ursprüngliche Clipboard-Formate wiederhergestellt.";
            Success(text, text);
        }
        if (options.Action == "undo") { Undo(); return 0; }
        string mode = options.Replace ? options.Mode ?? Preferences.Read() : "safe";
        string? pending = null;
        try
        {
            var input = options.Clipboard || options.Replace
                ? ClipboardService.Read(options.Replace, options.Clipboard ? options.From : "none")
                : new ClipboardInput(null, null, null, null, false);
            pending = input.Token;
            if (options.Replace && (string.IsNullOrEmpty(pending) || (!input.Secured && mode == "safe")))
                throw new ClipException(1, "Die Zwischenablage konnte nicht vollständig gesichert werden.");
            byte[]? html = input.Html, rtf = input.Rtf, plain = input.Plain;
            if (!options.Clipboard)
            {
                byte[] data;
                try
                {
                    if (options.Stdin)
                    {
                        using var buffer = new MemoryStream();
                        Console.OpenStandardInput().CopyTo(buffer);
                        data = buffer.ToArray();
                    }
                    else data = File.ReadAllBytes(options.Input!);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    throw new ClipException(1, "Eingabe konnte nicht gelesen werden.");
                }
                html = options.From == "html" ? data : null;
                rtf = options.From == "rtf" ? data : null;
                plain = options.From == "plain" ? data : null;
            }
            var result = Conversion.Run(html, rtf, plain, options.From, options.To, options.Images,
                options.Tables, options.Strict, options.Verbose, message => { if (!options.Quiet) ui.Log(message); },
                input.WordHtml, input.InvalidHtml);
            var bytes = result.Bytes;
            string summary = result.Source == "plain" ? "Klartext übernommen" :
                result.Notes.Length == 0 ? "Markdown erzeugt" : "Markdown erzeugt (siehe Hinweise)";
            if (!options.Replace)
            {
                using var output = Console.OpenStandardOutput();
                output.Write(bytes);
                output.Flush();
                Success(summary + " auf stdout.", summary + " auf stdout.");
                return 0;
            }

            // Nur den vom Writer ergänzten Abschluss entfernen, niemals Klartext kürzen.
            if (result.Source != "plain" && bytes.Length > 0 && bytes[^1] == 10)
                Array.Resize(ref bytes, bytes.Length - 1);
            if (bytes.Length == 0) throw new ClipException(1, "Ergebnis ist leer. Zwischenablage bleibt unverändert.");
            if (bytes.Length > 64 * 1024 * 1024 || bytes.Contains((byte)0))
                throw new ClipException(3, "Das Ergebnis ist zu groß oder enthält Nullzeichen.");
            string text;
            try { text = new UTF8Encoding(false, true).GetString(bytes); }
            catch (DecoderFallbackException) { throw new ClipException(3, "Das Ergebnis ist kein gültiger UTF-8-Text."); }
            ClipboardService.ValidateText(text);
            if (options.Preview && !input.Secured)
                ui.Log("Der aktuelle Inhalt der Zwischenablage kann beim Ersetzen verloren gehen. Rücknahme nicht möglich.");
            if (options.Preview && !ui.Confirm(bytes)) return 4;
            if (options.Window)
            {
                string source = result.Source switch { "html" => "HTML", "rtf" => "RTF", _ => "Klartext" };
                string target = result.Source == "plain" ? "Klartext (unverändert)" : options.To;
                string notes = $"Quelle: {source}\nZielformat: {target}\n\n{result.Notes}";
                if (!input.Secured) notes += "\nDer aktuelle Inhalt der Zwischenablage kann beim Ersetzen verloren gehen. Rücknahme nicht möglich.";
                int decision = ui.Preview(text, notes.Trim(), pending!);
                if (decision == 5)
                {
                    Undo(pending!);
                    pending = null;
                    return 0;
                }
                if (decision == 4) return 4;
                if (decision != 0) throw new ClipException(3, "Vorschau fehlgeschlagen.");
            }
            if (!input.Secured && mode == "ask")
            {
                switch (ui.Ask())
                {
                    case "once": break;
                    case "always": Preferences.Save("always"); break;
                    default: return 4;
                }
            }
            ClipboardService.Replace(pending!, text);
            pending = null;
            var hint = input.Secured ? "Undo: md-clip --undo (zehn Minuten)." : "Rücknahme nicht möglich.";
            Success($"{summary}. Zwischenablage ersetzt. {hint}",
                input.Secured ? $"{summary}; im Clipboard." : $"{summary}. {hint}");
            return 0;
        }
        finally
        {
            if (pending != null)
            {
                try { ClipboardService.Cancel(pending); }
                catch (Exception) { ui.Log("Vorbereitung konnte nicht freigegeben werden. Sie läuft automatisch ab."); }
            }
        }
    }
}

public static class Notification
{
    public static void Show(string message)
    {
        using var child = Workflow.LaunchApp("--internal-hud", true);
        using var pipe = new BinaryWriter(child.StandardInput.BaseStream, Encoding.UTF8);
        pipe.Write(message);
    }
}
