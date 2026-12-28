using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace MdClip;

internal sealed record ConversionAttempt(byte[]? Bytes, int ExitCode, ConversionReport Report, string Diagnostic, bool TimedOut = false);

internal static class ConversionPipeline
{
    private static readonly string Tools = Path.Combine(AppContext.BaseDirectory, "tools");
    private static readonly string Pandoc = Path.Combine(Tools, "pandoc", "pandoc.exe");
    private static readonly string Perl = Path.Combine(Tools, "perl", "bin", "perl.exe");
    private static readonly string[] Scripts =
        ["conversion-support.pl", "preprocess-html.pl", "tidy-markdown.pl", "pandoc-filter.lua"];
    private static readonly UTF8Encoding Utf8 = new(false);

    internal static ConversionAttempt Run(byte[] input, string source, string target, string images,
        string tables, bool strict)
    {
        if (!File.Exists(Pandoc))
            return Unavailable(UiText.Pick("Fehlende Dependency: pandoc.", "Missing dependency: pandoc."));
        if (!File.Exists(Perl))
            return Unavailable(UiText.Pick("Fehlende Dependency: Perl.", "Missing dependency: Perl."));
        string library = Path.Combine(AppContext.BaseDirectory, "lib");
        foreach (string script in Scripts)
        {
            if (!File.Exists(Path.Combine(library, script)))
                return Unavailable((UiText.German ? $"Pipeline-Ressource fehlt: {script}." : $"Missing pipeline resource: {script}."));
        }

        DirectoryInfo? workspace = null;
        try
        {
            workspace = Directory.CreateTempSubdirectory("md-clip-");
            // Die Werkzeuge erhalten feste Dateinamen relativ zum von .NET gesetzten
            // Unicode-Arbeitsverzeichnis. Perl und Lua müssen so keine Windows-Pfade
            // mit Zeichen außerhalb der lokalen Codepage öffnen.
            foreach (string script in Scripts)
                File.Copy(Path.Combine(library, script), Path.Combine(workspace.FullName, script));
            return RunInWorkspace(workspace.FullName, input, source, target, images, tables, strict);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new ClipException(3, UiText.Pick("Temporäre Konvertierungsdateien konnten nicht verarbeitet werden.", "Could not process temporary conversion files."));
        }
        finally
        {
            if (workspace is not null)
            {
                try { workspace.Delete(true); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    private static ConversionAttempt Unavailable(string message) => new(null, 2, new ConversionReport(), message);

    private static ConversionAttempt RunInWorkspace(string folder, byte[] input, string source,
        string target, string images, string tables, bool strict)
    {
        const string resultFile = "result.tsv";
        string reportPath = Path.Combine(folder, resultFile);
        try
        {
            using var report = File.Open(reportPath, FileMode.CreateNew, FileAccess.Write);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new ClipException(3, UiText.Pick("Konvertierungsbericht konnte nicht angelegt werden.", "Could not create the conversion report."));
        }
        string path = Path.Combine(Tools, "perl", "bin");
        var env = new Dictionary<string, string>
        {
            ["MD_CLIP_RESULT_FILE"] = resultFile,
            ["MD_CLIP_LANGUAGE"] = UiText.German ? "de" : "en",
            ["MD_CLIP_STRICT"] = strict ? "1" : "0",
            ["MD_CLIP_IMAGES"] = images,
            ["MD_CLIP_TABLES"] = tables,
            ["MD_CLIP_WIN_PERL_HEX"] = System.Convert.ToHexString(Utf8.GetBytes(Perl)),
            ["PATH"] = path + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"),
        };
        var diagnostic = new StringBuilder();
        try
        {
            if (!Stage(Pandoc, [], ["--sandbox", "-f", "html", "-t", "plain"]).Success)
            {
                diagnostic.AppendLine(UiText.Pick("Das installierte pandoc unterstützt die erforderliche Sandbox nicht.", "The installed version of pandoc does not support the required sandbox."));
                return Finish(2, null);
            }

            if (source == "rtf")
            {
                var formats = Stage(Pandoc, [], ["--list-input-formats"]);
                if (!formats.Success || !Encoding.ASCII.GetString(formats.Bytes).Split('\n')
                        .Any(format => format.TrimEnd('\r') == "rtf"))
                {
                    diagnostic.AppendLine(UiText.Pick("Pandoc unterstützt das Eingabeformat RTF nicht.", "Pandoc does not support RTF input."));
                    return Finish(2, null);
                }
                if (!Stage(Perl, input, ["conversion-support.pl", "rtf-header"], allowEarlyClose: true).Success)
                    return Finish(3, null);
                var fixedRtf = Stage(Perl, input, ["conversion-support.pl", "rtf-newlines"]);
                if (!fixedRtf.Success)
                    return Finish(3, null);
                var import = Stage(Pandoc, fixedRtf.Bytes, ["--sandbox", "--eol=lf", "-f", "rtf", "-t", "html"]);
                if (!import.Success)
                    return Finish(3, null);
                input = import.Bytes;
            }
            else
            {
                input = HtmlUtf8(input);
            }

            var prepared = Stage(Perl, input, ["preprocess-html.pl", source == "rtf" ? "rtf-html" : "html"]);
            if (!prepared.Success)
                return Finish(3, null);
            string writer = target switch
            {
                "markdown" => "markdown-raw_html-simple_tables-multiline_tables-backtick_code_blocks",
                "commonmark" => "commonmark-raw_html+pipe_tables",
                _ => "gfm-raw_html",
            };
            var markdown = Stage(Pandoc, prepared.Bytes,
                ["--sandbox", "--eol=lf", "--wrap=none", "--lua-filter=pandoc-filter.lua", "-f", "html", "-t", writer]);
            if (!markdown.Success)
                return Finish(3, null);
            var tidy = Stage(Perl, markdown.Bytes, ["tidy-markdown.pl", target, "--require-visible"]);
            if (!tidy.Success || tidy.Bytes.Length == 0)
                return Finish(3, null);
            return Finish(0, tidy.Bytes);
        }
        catch (TimeoutException error)
        {
            // Auch nach einem Timeout muss ein beschädigter Bericht den Lauf
            // abbrechen. Frühere Hinweise dürfen den Timeout nicht verdecken.
            return Finish(3, null) with { TimedOut = true, Diagnostic = error.Message };
        }
        catch (DecoderFallbackException)
        {
            diagnostic.AppendLine(UiText.Pick("HTML konnte nicht als Unicode gelesen werden.", "Could not read HTML as Unicode."));
            return Finish(3, null);
        }
        catch (Win32Exception error)
        {
            diagnostic.AppendLine((UiText.German ? $"Konvertierungswerkzeug konnte nicht gestartet werden. {error.Message}" : $"Could not start the conversion tool. {error.Message}"));
            return Finish(2, null);
        }

        ConversionAttempt Finish(int exitCode, byte[]? bytes)
        {
            var report = ConversionReport.Read(reportPath);
            if (exitCode == 0 && (report.Reason is not null || (strict && report.HasSimplifications)))
                return new ConversionAttempt(null, 3, report, diagnostic.ToString().Trim());
            return new ConversionAttempt(bytes, exitCode, report, diagnostic.ToString().Trim());
        }

        StageResult Stage(string executable, byte[] data, string[] arguments, bool allowEarlyClose = false)
        {
            var result = RunProcess(executable, data, arguments, folder, env, allowEarlyClose,
                TimeSpan.FromSeconds(60)).GetAwaiter().GetResult();
            if (result.TimedOut)
                throw new TimeoutException(result.Diagnostic);
            if (ConversionReport.IsWriteError(result.Diagnostic))
                throw new ClipException(3, ConversionReport.WriteError);
            if (result.Diagnostic.Length > 0)
                diagnostic.AppendLine(result.Diagnostic);
            return result;
        }
    }

    private static byte[] HtmlUtf8(byte[] input)
    {
        ReadOnlySpan<byte> bytes = input;
        if (bytes.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }))
            return bytes[3..].ToArray();
        if (bytes.StartsWith(new byte[] { 0xFF, 0xFE }))
            return Utf8.GetBytes(new UnicodeEncoding(false, false, true).GetString(bytes[2..]));
        if (bytes.StartsWith(new byte[] { 0xFE, 0xFF }))
            return Utf8.GetBytes(new UnicodeEncoding(true, false, true).GetString(bytes[2..]));
        return input;
    }

    internal static async Task<StageResult> RunProcess(string executable, byte[] input, string[] arguments,
        string folder, IReadOnlyDictionary<string, string> env, bool allowEarlyClose, TimeSpan timeout)
    {
        var startInfo = new ProcessStartInfo(executable) { WorkingDirectory = folder };
        foreach (string argument in arguments)
            startInfo.ArgumentList.Add(argument);
        // Die mitgelieferten Module verwenden, auch wenn ein anderes Perl eingerichtet ist.
        startInfo.Environment.Remove("PERL5OPT");
        startInfo.Environment.Remove("PERL5LIB");
        startInfo.Environment.Remove("PERLLIB");
        foreach (var (name, value) in env)
            startInfo.Environment[name] = value;

        using var job = CreateJobObjectW(0, null);
        if (job.IsInvalid) throw new Win32Exception();
        // Auch bei Strg+C oder abruptem Ende schließt Windows das letzte Job-Handle.
        var limits = new ExtendedLimitInformation { LimitFlags = 0x2000 }; // KILL_ON_JOB_CLOSE
        if (!SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf<ExtendedLimitInformation>()))
            throw new Win32Exception();
        using var stdin = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
        using var stdout = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
        using var stderr = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
        using var process = WindowsProcess.StartInJob(startInfo, job, stdin, stdout, stderr);
        using var output = new MemoryStream();
        using var errors = new StreamReader(stderr, Utf8);
        var read = stdout.CopyToAsync(output);
        var diagnostic = errors.ReadToEndAsync();
        var sent = SendInput(stdin, input);
        var exit = Task.Run(() => WindowsProcess.Wait(process));
        var completed = Task.WhenAll(read, diagnostic, sent, exit);
        try
        {
            await completed.WaitAsync(timeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // Der Job umfasst auch Nachkommen, die noch eine Pipe offen halten.
            if (!TerminateJobObject(job, 1))
                throw new ClipException(3, UiText.Pick("Konvertierungswerkzeug konnte nicht beendet werden.",
                    "Could not stop the conversion tool."));
            try { await completed.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false); }
            catch (Exception error) when (error is IOException or ObjectDisposedException or TimeoutException
                or OperationCanceledException) { }
            if (diagnostic.IsCompletedSuccessfully && ConversionReport.IsWriteError(diagnostic.Result))
                throw new ClipException(3, ConversionReport.WriteError);
            return new StageResult(false, [], UiText.Pick("Zeitlimit für das Konvertierungswerkzeug überschritten.",
                "The conversion tool timed out."), TimedOut: true);
        }
        bool succeeded = exit.Result == 0 && (allowEarlyClose || sent.Result);
        return new StageResult(succeeded, output.ToArray(), diagnostic.Result.TrimEnd());
    }

    private static async Task<bool> SendInput(Stream stream, byte[] input)
    {
        try
        {
            using (stream)
                await stream.WriteAsync(input).ConfigureAwait(false);
            return true;
        }
        catch (IOException)
        {
            // Prüfungen und früh abgebrochene Reader können ihre Pipe bereits geschlossen haben.
            return false;
        }
    }

    // JOBOBJECT_EXTENDED_LIMIT_INFORMATION, mit plattformbreiten SIZE_T-Feldern.
    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimitInformation
    {
        public long ProcessTime, JobTime;
        public uint LimitFlags;
        public nuint MinimumWorkingSet, MaximumWorkingSet;
        public uint ActiveProcesses;
        public nuint Affinity;
        public uint PriorityClass, SchedulingClass;
        public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes;
        public nuint ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int informationClass,
        ref ExtendedLimitInformation limits, int size);

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateJobObjectW(nint attributes, string? name);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateJobObject(SafeFileHandle job, uint exitCode);

    internal sealed record StageResult(bool Success, byte[] Bytes, string Diagnostic, bool TimedOut = false);
}
