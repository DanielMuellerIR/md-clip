namespace MdClip;

public sealed record ConversionResult(byte[] Bytes, string Source, string Notes);

public static class Conversion
{
    public static ConversionResult Run(byte[]? html, byte[]? rtf, byte[]? plain, string from,
        string to, string images, string tables, bool strict, bool verbose, Action<string> log,
        bool? wordHtml = null, bool invalidHtml = false)
    {
        var notes = new List<string>();
        var order = from == "auto" ? new[] { "html", "rtf", "plain" } : new[] { from };
        if (from == "auto" && html is { Length: > 0 } && (wordHtml ?? ClipboardSource.IsWordFile(html)))
        {
            order = ["rtf", "html", "plain"];
            Verbose(UiText.Pick("Microsoft Word: Reihenfolge RTF → HTML → Klartext", "Microsoft Word: trying RTF → HTML → plain text"));
        }

        string? timeout = null;
        bool hadSource = false;
        bool failedRich = false;
        foreach (string source in order)
        {
            byte[]? input = source switch
            {
                "html" => html,
                "rtf" => rtf,
                "plain" => plain,
                _ => throw new ClipException(2, UiText.Pick("Ungültiges Eingabeformat.", "Invalid input format.")),
            };
            if (source == "html" && invalidHtml)
            {
                if (from != "auto")
                    throw new ClipException(3, UiText.Pick("Ungültiges Windows-HTML-Format.", "Invalid Windows HTML format."));
                hadSource = failedRich = true;
                Note(UiText.Pick("md-clip: HTML übersprungen: ungültiges Windows-HTML-Format.", "md-clip: Skipped HTML: invalid Windows HTML format."));
                continue;
            }
            if (input is null || input.Length == 0)
            {
                if (from == "auto")
                    continue;
                string reason = input is null ? UiText.Pick("konnte nicht gelesen werden", "could not be read") : UiText.Pick("ist leer", "is empty");
                throw new ClipException(1, (UiText.German ? $"Quelle {source} {reason}." : $"Source {source} {reason}."));
            }

            hadSource = true;
            if (source == "plain")
            {
                if (strict && failedRich)
                    throw new ClipException(3,
                        UiText.Pick("Strenger Modus: Rich Text konnte nicht übernommen werden; Rückfall auf Klartext abgelehnt.", "Strict mode: could not convert rich text. Falling back to plain text is disabled."));
                return Success(input, source, null);
            }

            var attempt = ConversionPipeline.Run(input, source, to, images, tables, strict);
            Verbose(source == "html" ? UiText.Pick("Pfad: HTML → pandoc", "Path: HTML → pandoc") : UiText.Pick("Pfad: RTF → HTML → pandoc", "Path: RTF → HTML → pandoc"));
            if (attempt.Bytes is { } output)
            {
                LogToolDiagnostic(attempt.Diagnostic);
                return Success(output, source, attempt.Report);
            }

            string failure = attempt.TimedOut ? attempt.Diagnostic.TrimEnd('.') :
                attempt.Report.FailureReason(strict, attempt.ExitCode);
            if (from != "auto")
            {
                if (attempt.TimedOut)
                    throw new ClipException(3, attempt.Diagnostic);
                if (attempt.Report.Reason is not null || attempt.Report.HasSimplifications)
                {
                    LogToolDiagnostic(attempt.Diagnostic);
                    throw new ClipException(attempt.ExitCode,
                        (UiText.German ? $"Konvertierung von {Label(source)} abgelehnt: {failure}." : $"Conversion from {Label(source)} rejected: {failure}."));
                }
                string detail = attempt.Diagnostic.Length > 0 ? $"\n{attempt.Diagnostic}" : "";
                throw new ClipException(attempt.ExitCode, (UiText.German ? $"Konvertierung von {source} fehlgeschlagen.{detail}" : $"Conversion from {source} failed.{detail}"));
            }
            if (attempt.TimedOut) timeout = attempt.Diagnostic;
            failedRich = true;
            Note((UiText.German ? $"md-clip: {Label(source)} übersprungen: {failure}." : $"md-clip: Skipped {Label(source)}: {failure}."));
            Verbose((UiText.German ? $"Quelle {source} nicht konvertierbar (Exit {attempt.ExitCode}); nächste Quelle" : $"Could not convert {source} (exit {attempt.ExitCode}). Trying the next source."));
            if (!attempt.TimedOut)
                LogToolDiagnostic(attempt.Diagnostic);
        }
        if (timeout != null) throw new ClipException(3, timeout);
        throw new ClipException(hadSource ? 3 : 1, UiText.Pick("Keine Quelle liefert Inhalt; Clipboard bleibt unverändert.", "No source provided content. The clipboard is unchanged."));

        void Note(string message)
        {
            notes.Add(message);
            log(message);
        }

        void Verbose(string message)
        {
            if (verbose)
                log($"[md-clip] {message}");
        }

        void LogToolDiagnostic(string diagnostic)
        {
            if (verbose && diagnostic.Length > 0)
                log(diagnostic);
        }

        ConversionResult Success(byte[] bytes, string source, ConversionReport? report)
        {
            Verbose((UiText.German ? $"Quelle: {source}" : $"Source: {source}"));
            if (failedRich)
                Note((UiText.German ? $"md-clip: Rückfall: {Label(source)} verwendet." : $"md-clip: Fell back to {Label(source)}."));
            if (report is not null)
            {
                foreach (string note in report.Notes())
                    Note(note);
            }
            return new ConversionResult(bytes, source, string.Join("\n", notes));
        }
    }

    public static string QueryTool(string executable, string[] arguments)
    {
        if (!File.Exists(executable)) return "";
        var result = ConversionPipeline.RunProcess(executable, [], arguments, AppContext.BaseDirectory,
            new Dictionary<string, string>(), true, TimeSpan.FromSeconds(8)).GetAwaiter().GetResult();
        return result.Success ? System.Text.Encoding.UTF8.GetString(result.Bytes).Trim() : "";
    }

    public static bool Probe()
    {
        byte[] html = "<table><tr><th>A</th></tr><tr><td>x<br>y</td></tr></table>"u8.ToArray();
        try
        {
            var result = ConversionPipeline.Run(html, "html", "gfm", "keep", "reject", false);
            return result.Bytes is not null && result.Report.HasSimplifications;
        }
        catch (ClipException)
        {
            return false;
        }
    }

    private static string Label(string source) => source switch
    {
        "html" => "HTML",
        "rtf" => "RTF",
        _ => UiText.Pick("Klartext", "Plain text"),
    };
}
