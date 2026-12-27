using System.IO;
using System.Text;
using System.Windows;

namespace MdClip;

internal sealed class Desktop : IInteraction
{
    public void Log(string message) { }
    public void Notify(string message) => Notification.Show(message);
    public string Ask() => Views.Ask();
    public bool Confirm(byte[] bytes) => throw new InvalidOperationException();
    public int Preview(string text, string notes, string token) =>
        Views.Preview(text, notes, () => ClipboardService.PreviewStatus(token));
}

internal static class Program
{
    private static void Message(string text, bool error = false) =>
        MessageBox.Show(text, "md-clip", MessageBoxButton.OK, error ? MessageBoxImage.Error : MessageBoxImage.Information);

    [STAThread]
    public static int Main(string[] args)
    {
        bool silent = args is ["--internal-background"] or ["--internal-hud"] or ["--internal-preview"];
        try
        {
            switch (args)
            {
                case [] or ["--convert"]:
                    try { return Workflow.Run(Options.Parse(["--replace", "--notify"]), new Desktop()); }
                    finally { Updater.Schedule(); }
                case ["--preview"]:
                    return Workflow.Run(Options.Parse(["--replace", "--preview-window", "--notify"]), new Desktop());
                case ["--undo"]:
                    return Workflow.Run(Options.Parse(["--undo", "--notify"]), new Desktop());
                case ["--internal-ask"]:
                    return Views.Ask() switch { "once" => 10, "always" => 11, _ => 4 };
                case ["--settings"]:
                    if (Views.Settings(Preferences.Read()) is { } mode) Preferences.Save(mode);
                    return 0;
                case ["--check-updates"] or ["--internal-background"]:
                    return Updater.Run(silent);
                case ["--internal-preview"] or ["--internal-hud"]:
                    return Receive(args[0]);
                case ["--help" or "-h"]:
                    Message(UiText.Pick("Ohne Argument oder mit --convert: Zwischenablage in Markdown umwandeln.\n", "No argument or --convert: convert the clipboard contents to Markdown.\n") +
                        UiText.Pick("--preview: Markdown vor dem Ersetzen prüfen.\n--undo: Letzte Ersetzung zurücknehmen.\n", "--preview: review Markdown before replacing the clipboard contents.\n--undo: undo the last replacement.\n") +
                        UiText.Pick("--settings: Verhalten bei fehlender Rücknahme einstellen.\n--check-updates: Nach Updates suchen.", "--settings: choose what to do when undo is unavailable.\n--check-updates: check for updates."));
                    return 0;
                default: throw new ClipException(2, UiText.Pick("Unbekannte App-Aktion. Siehe --help.", "Unknown app action. See --help."));
            }
        }
        catch (ClipException e) { if (!silent) Message(UiText.ForDisplay(e.Message), true); return e.ExitCode; }
        catch (Exception e)
        {
            if (!silent) Message((UiText.German ? $"md-clip konnte die Aktion nicht abschließen ({e.GetType().Name})." : $"md-clip could not complete the action ({e.GetType().Name})."), true);
            return 3;
        }
    }

    private static int Receive(string action)
    {
        using var input = Console.OpenStandardInput();
        using var reader = new BinaryReader(input, new UTF8Encoding(false, true));
        if (action == "--internal-hud")
        {
            Views.Hud(reader.ReadString());
            return 0;
        }
        var token = reader.ReadString();
        var notes = reader.ReadString();
        var text = reader.ReadString();
        // Unerwartetes Ende des CLI-Prozesses schließt die Pipe. Nur der zugehörige
        // Token wird aufgegeben. Das vorherige Undo bleibt im Dienst erhalten.
        _ = Task.Run(() =>
        {
            try { input.ReadByte(); } catch (IOException) { }
            catch (ObjectDisposedException) { return; }
            try { ClipboardService.Cancel(token); } finally { Environment.Exit(4); }
        });
        int result = new Desktop().Preview(text, notes, token);
        Environment.Exit(result);
        return result;
    }
}
