using System.Text.Json;

namespace MdClip;

internal static class Doctor
{
    private sealed record Problem(string code, string severity, string message, string next_step);
    private static string YesNo(bool value) => value ? UiText.Pick("ja", "yes") : UiText.Pick("nein", "no");
    internal static string Pandoc => Path.Combine(AppContext.BaseDirectory, "tools", "pandoc", "pandoc.exe");
    private static string Perl => Path.Combine(AppContext.BaseDirectory, "tools", "perl", "bin", "perl.exe");

    internal static string Query(string command, params string[] args)
    {
        try { return Conversion.QueryTool(command, args); }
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
        string reinstall = UiText.Pick("md-clip vollständig neu installieren.", "Reinstall the complete md-clip package.");
        if (!session) Issue("windows-session-missing", UiText.Pick("Keine interaktive Windows-Sitzung.", "No interactive Windows session."), UiText.Pick("Am Desktop aufrufen.", "Run md-clip from the desktop."), "warning");
        if (pandoc == "") Issue(File.Exists(Pandoc) ? "pandoc-unusable" : "pandoc-missing", UiText.Pick("Pandoc ist nicht verfügbar.", "Pandoc is unavailable."), reinstall);
        else
        {
            if (!sandbox) Issue("pandoc-no-sandbox", UiText.Pick("Sandbox fehlt.", "Sandbox unavailable."), reinstall);
            if (!rtf) Issue("pandoc-no-rtf", UiText.Pick("RTF-Reader fehlt.", "RTF reader missing."), reinstall);
            if (!table) Issue("table-filter-unavailable", UiText.Pick("Tabellenprüfung fehlgeschlagen.", "Table check failed."), reinstall);
        }
        if (perl == "") Issue("perl-missing", UiText.Pick("Perl ist nicht verfügbar.", "Perl is unavailable."), reinstall);
        if (!app) Issue("preview-helper-missing", UiText.Pick("Fenstervorschau fehlt.", "Preview window unavailable."), reinstall, "warning");
        if (!cli) Issue("undo-helper-missing", UiText.Pick("Undo-Helfer fehlt.", "Undo helper missing."), reinstall);
        if (!json)
        {
            Console.WriteLine($"md-clip {Workflow.Version} · Windows\npandoc {pandoc}\nPerl {perl}\n" +
                (UiText.German ? $"Fähigkeiten: Klartext ja, HTML {YesNo(rich)}, RTF {YesNo(rich && rtf)}, Zwischenablage {YesNo(session)}, Fenstervorschau {YesNo(app)}" : $"Capabilities: plain text yes, HTML {YesNo(rich)}, RTF {YesNo(rich && rtf)}, clipboard {YesNo(session)}, preview window {YesNo(app)}"));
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
