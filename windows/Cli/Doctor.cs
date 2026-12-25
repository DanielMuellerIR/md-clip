using System.Diagnostics;
using System.Text.Json;

namespace MdClip;

internal static class Doctor
{
    private sealed record Problem(string code, string severity, string message, string next_step);
    private static string YesNo(bool value) => value ? "ja" : "nein";
    internal static string Pandoc => Path.Combine(AppContext.BaseDirectory, "tools", "pandoc", "pandoc.exe");
    private static string Perl => Path.Combine(AppContext.BaseDirectory, "tools", "perl", "bin", "perl.exe");

    internal static string Query(string command, params string[] args)
    {
        if (!File.Exists(command)) return "";
        try
        {
            var start = new ProcessStartInfo(command)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                RedirectStandardError = true, RedirectStandardInput = true
            };
            foreach (var arg in args) start.ArgumentList.Add(arg);
            using var proc = Process.Start(start)!;
            proc.StandardInput.Close();
            var output = proc.StandardOutput.ReadToEndAsync();
            _ = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(8000)) { proc.Kill(true); return ""; }
            return proc.ExitCode == 0 ? output.GetAwaiter().GetResult().Trim() : "";
        }
        catch (Exception) { return ""; }
    }

    private static string FirstLine(string value) =>
        new(value.Split('\n')[0].Where(c => !char.IsControl(c)).Take(200).ToArray());

    public static void Print(bool json)
    {
        var problems = new List<Problem>();
        void Issue(string code, string message, string next_step, string severity = "error") =>
            problems.Add(new Problem(code, severity, message, next_step));
        string pandoc = FirstLine(Query(Pandoc, "--version"));
        string perl = FirstLine(Query(Perl, "-e", "printf \"%vd\", $^V"));
        bool rtf = Query(Pandoc, "--list-input-formats").Split('\n').Any(s => s.Trim() == "rtf");
        bool sandbox = Query(Pandoc, "--sandbox", "--version").StartsWith("pandoc ");
        bool table;
        try { table = Conversion.Probe(); } catch { table = false; }
        bool rich = table && sandbox && pandoc != "" && perl != "";
        bool session = ClipboardService.IsInteractive();
        bool app = File.Exists(Workflow.AppPath);
        bool cli = File.Exists(Path.Combine(AppContext.BaseDirectory, "md-clip.exe"));
        const string reinstall = "md-clip vollständig neu installieren.";
        if (!session) Issue("windows-session-missing", "Keine interaktive Windows-Sitzung.", "Am Desktop aufrufen.", "warning");
        if (pandoc == "") Issue(File.Exists(Pandoc) ? "pandoc-unusable" : "pandoc-missing", "Pandoc ist nicht verfügbar.", reinstall);
        else
        {
            if (!sandbox) Issue("pandoc-no-sandbox", "Sandbox fehlt.", reinstall);
            if (!rtf) Issue("pandoc-no-rtf", "RTF-Reader fehlt.", reinstall);
            if (!table) Issue("table-filter-unavailable", "Tabellenprüfung fehlgeschlagen.", reinstall);
        }
        if (perl == "") Issue("perl-missing", "Perl ist nicht verfügbar.", reinstall);
        if (!app) Issue("preview-helper-missing", "Fenstervorschau fehlt.", reinstall, "warning");
        if (!cli) Issue("undo-helper-missing", "Undo-Helfer fehlt.", reinstall);
        if (!json)
        {
            Console.WriteLine($"md-clip {Workflow.Version} · Windows\npandoc {pandoc}\nPerl {perl}\n" +
                $"Fähigkeiten: Klartext ja, HTML {YesNo(rich)}, RTF {YesNo(rich && rtf)}, Zwischenablage {YesNo(session)}, Fenstervorschau {YesNo(app)}");
            foreach (var problem in problems) Console.WriteLine($"{problem.code}: {problem.message} {problem.next_step}");
            return;
        }
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            version = Workflow.Version, backend = "windows", sandbox, rtf_reader = rtf, table_filter = table,
            stdin = true, files = true, preview = true, native_preview = app, strict = true,
            image_modes = new[] { "keep", "alt", "omit" }, table_modes = new[] { "reject", "text" },
            undo = cli && session, diagnostics_version = 1,
            dependencies = new { pandoc = new { available = pandoc != "", version = pandoc },
                                 perl = new { available = perl != "", version = perl } },
            session = new { status = session ? "ready" : "unavailable", code = session ? "ok" : "windows-session-missing" },
            clipboard_tools = new { read = true, write = cli },
            capabilities = new { plain_input = true, html_conversion = rich, rtf_conversion = rich && rtf,
                clipboard_read = session, clipboard_replace = session && cli },
            diagnostics = problems
        }));
    }
}
