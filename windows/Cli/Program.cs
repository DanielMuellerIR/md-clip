using System.Text;

namespace MdClip;

internal sealed class Terminal(bool window) : IInteraction
{
    public void Log(string message) => Console.Error.WriteLine(message.StartsWith("md-clip:") || message.StartsWith("[md-clip]") ? message : "md-clip: " + message);
    public void Notify(string message) => Notification.Show(message);

    public string Ask()
    {
        if (window)
        {
            using var dialog = Workflow.LaunchApp("--internal-ask");
            dialog.WaitForExit();
            return dialog.ExitCode switch { 10 => "once", 11 => "always", _ => "cancel" };
        }
        if (Console.IsInputRedirected || Console.IsErrorRedirected)
        {
            Log("Rücknahme nicht möglich. Für eine Ersetzung ohne Nachfrage --undo-mode always angeben.");
            return "cancel";
        }
        Console.Error.Write("Der aktuelle Inhalt der Zwischenablage kann beim Ersetzen verloren gehen. Trotzdem ersetzen? [einmal/immer/Abbrechen] ");
        return Console.ReadLine() switch { "einmal" => "once", "immer" => "always", _ => "cancel" };
    }

    public bool Confirm(byte[] bytes)
    {
        if (Console.IsErrorRedirected)
            throw new ClipException(2, "Vorschau benötigt ein interaktives Terminal.");
        try
        {
            // Der Nutztext darf über stdin kommen. Die Entscheidung bleibt davon unabhängig.
            using var input = new StreamReader(new FileStream("CONIN$", FileMode.Open, FileAccess.Read, FileShare.ReadWrite), Console.InputEncoding);
            Console.Error.Write($"--- Vorschau ---\n{Encoding.UTF8.GetString(bytes)}\nZwischenablage ersetzen? [ja/Nein] ");
            return input.ReadLine() == "ja";
        }
        catch (IOException) { throw new ClipException(2, "Vorschau benötigt ein interaktives Terminal."); }
    }

    public int Preview(string text, string notes, string token)
    {
        using var child = Workflow.LaunchApp("--internal-preview", true);
        using var pipe = new BinaryWriter(child.StandardInput.BaseStream, Encoding.UTF8, true);
        pipe.Write(token);
        pipe.Write(notes);
        pipe.Write(text);
        pipe.Flush();
        // Das offene Schreibende bindet die Vorschau an die Lebenszeit dieser CLI.
        child.WaitForExit();
        return child.ExitCode;
    }
}

internal static class Program
{
    private const string Help = """
        md-clip — formatierten Text als Markdown ausgeben

        md-clip [Optionen]                  Zwischenablage nach stdout
        --stdin | --input DATEI             stdin oder Datei lesen
        -f, --from auto|html|rtf|plain      Quelle wählen (stdin braucht ein Format)
        -p, --plain                         Klartext unverändert ausgeben
        -t, --to gfm|markdown|commonmark    Markdown-Dialekt wählen
        --strict                            Bekannte Verluste ablehnen
        --images keep|alt|omit              Bildverweise behandeln
        --tables reject|text                Komplexe Tabellen behandeln
        -r, --replace                       Ergebnis in die Zwischenablage schreiben
        --preview | --preview-window        Ersetzung im Terminal oder Fenster bestätigen
        --undo                              Letzte gesicherte Ersetzung zurücknehmen
        --undo-mode always|ask|safe         Modus nur für diese Ersetzung wählen
        --get-undo-mode | --set-undo-mode MODUS  Modus anzeigen oder speichern
        --settings                          Einstellungen öffnen
        --doctor [--json]                   Fähigkeiten ohne Clipboard-Zugriff prüfen
        --check-updates                     Nach Updates suchen
        -n, --notify                        Erfolg einblenden
        -q, --quiet | -V, --verbose         Status ausblenden oder Details ausgeben
        -h, --help | -v, --version          Hilfe oder Version anzeigen

        always ersetzt auch ohne Sicherung (Standard), ask fragt, safe verlangt eine
        vollständige Sicherung. Undo gilt einmalig bis zum nächsten Kopieren, max. 10 Minuten.
        """;

    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            if (args is ["--internal-stop-for-setup"]) { ClipboardService.StopForSetup(); return 0; }
            if (args is ["--internal-clipboard-server"]) return ClipboardService.RunServer();
            if (args is ["--internal-clipboard-server", "--read-worker"]) return ClipboardService.RunReadWorker();
            Console.OutputEncoding = new UTF8Encoding(false);
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; Environment.Exit(130); };
            var o = Options.Parse(args);
            switch (o.Action)
            {
                case "version":
                    Console.WriteLine($"md-clip {Workflow.Version}\nSystem  Windows\n{Doctor.Query(Doctor.Pandoc, "--version").Split('\n')[0]}");
                    break;
                case "help": Console.WriteLine(Help); break;
                case "doctor": Doctor.Print(o.Json); break;
                case "get-mode": Console.WriteLine(Preferences.Read()); break;
                case "set-mode": Preferences.Save(o.Mode!); break;
                case "settings" or "updates":
                    using (var app = Workflow.LaunchApp(o.Action == "settings" ? "--settings" : "--check-updates"))
                    {
                        app.WaitForExit();
                        return app.ExitCode;
                    }
                default: return Workflow.Run(o, new Terminal(o.Window));
            }
            return 0;
        }
        catch (ClipException e) { Console.Error.WriteLine("md-clip: " + e.Message); return e.ExitCode; }
        catch (Exception e) { Console.Error.WriteLine($"md-clip: Ausführung fehlgeschlagen ({e.GetType().Name})."); return 3; }
    }
}
