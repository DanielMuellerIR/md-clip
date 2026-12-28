using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using MdClip;

// Ohne Zugriff auf den Inhalt der interaktiven Zwischenablage ausführbar.
internal static class Contracts
{
    internal static int Run()
    {
        byte[] plain = Encoding.Unicode.GetBytes("Klartext\0");
        var invalid = ClipboardSource.ToInput([
            new(ClipboardNative.HtmlFormat, "StartHTML:-1\r\nkein HTML"u8.ToArray()),
            new(ClipboardNative.UnicodeText, plain)]);
        Reject(() => Conversion.Run(invalid.Html, null, invalid.Plain, "auto", "gfm", "keep", "reject",
            true, false, _ => { }, invalid.WordHtml, invalid.InvalidHtml));
        foreach (var header in new[] { "StartFragment:999999\r\nEndFragment:999999\r\n",
            "StartFragment:+0000000055\r\nEndFragment:+0000000058\r\n",
            "StartFragment:abc\r\n", "StartFragment:0\r\nEndFragment:7\r\n", "StartFragment:3\r\nEndFragment:1\r\n" })
        {
            var broken = Html(header + "<p>Kontext</p>");
            if (!broken.InvalidHtml || broken.Html != null) throw new Exception("Ungültige Auswahl übernommen.");
            Reject(() => Conversion.Run(broken.Html, null, null, "html", "gfm", "keep", "reject",
                true, false, _ => { }, broken.WordHtml, broken.InvalidHtml));
            var selected = Html(header + "<p>vor<!--StartFragment-->Text<!--EndFragment-->nach</p>");
            if (selected.InvalidHtml || !selected.Html.AsSpan().SequenceEqual("Text"u8))
                throw new Exception("Gültige Fragmentmarker ignoriert.");
        }
        if (!Html("<p>Text</p>").Html.AsSpan().SequenceEqual("<p>Text</p>"u8))
            throw new Exception("HTML ohne Header verworfen.");
        if (Html("<p>" + string.Concat(Enumerable.Repeat("mso-x", 10)) + "</p>").WordHtml != true)
            throw new Exception("Word am Clipboard-Eingang nicht erkannt.");

        static ClipboardInput Html(string text) => ClipboardSource.ToInput([
            new(ClipboardNative.HtmlFormat, Encoding.UTF8.GetBytes(text))]);

        var word = ClipboardSource.ToInput([new(ClipboardNative.HtmlFormat,
            "<html><!--microsoft-com:office--><!--StartFragment-->Text<!--EndFragment--></html>"u8.ToArray())]);
        if (word.WordHtml != true || !word.Html.AsSpan().SequenceEqual("Text"u8))
            throw new Exception("Word-Kontext oder Fragment falsch.");
        if (!ClipboardSource.IsWordFile(Encoding.Unicode.GetBytes(string.Concat(Enumerable.Repeat("mso-x", 10)))))
            throw new Exception("Word aus UTF-16 nicht erkannt.");
        ClipboardService.ValidateText(new string('x', 33554431));
        Reject(() => ClipboardService.ValidateText(new string('x', 33554432)));
        CheckBusyService();
        var work = Directory.CreateTempSubdirectory("md-clip Prozess ");
        try
        {
            const string argument = "Grüße \"mit Leerzeichen\"\\";
            var input = new byte[1024 * 1024];
            Random.Shared.NextBytes(input);
            var echo = ConversionPipeline.RunProcess(Environment.ProcessPath!, input, ["--echo", argument],
                work.FullName, new Dictionary<string, string> { ["MD_CLIP_TEST_ARGUMENT"] = argument },
                false, TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            if (!echo.Success || !input.AsSpan().SequenceEqual(echo.Bytes) || echo.Diagnostic != "diagnostic")
                throw new Exception("Prozessargument, Umgebung oder Standardkanäle beschädigt.");

            string pidFile = Path.Combine(work.FullName, "Nachkomme.txt");
            foreach (var mode in new[] { "--block", "--keep-pipe" })
            {
                var watch = Stopwatch.StartNew();
                var result = ConversionPipeline.RunProcess(Environment.ProcessPath!, new byte[1024 * 1024],
                    mode == "--block" ? [mode] : [mode, pidFile], work.FullName,
                    new Dictionary<string, string>(), false, TimeSpan.FromSeconds(2))
                    .WaitAsync(TimeSpan.FromSeconds(7)).GetAwaiter().GetResult();
                if (result.Success || !result.TimedOut || watch.Elapsed.TotalSeconds > 6)
                    throw new Exception("Prozessfrist nicht eingehalten: " + mode);
            }
            VerifyExit(pidFile);
            File.Delete(pidFile);
            using var aborted = Process.Start(new ProcessStartInfo(Environment.ProcessPath!) {
                UseShellExecute = false, ArgumentList = { "--abrupt", pidFile }
            })!;
            if (!aborted.WaitForExit(8000) || aborted.ExitCode != 0) throw new Exception("Abbruchprobe fehlgeschlagen.");
            VerifyExit(pidFile);
            CheckPortableHelper(work.FullName);
        }
        finally { work.Delete(true); }
        Console.WriteLine("OK: Strict, Word-Kontext, UTF-16-Grenze, Dienstpfade und Prozessabbruch.");
        return 0;

        static void VerifyExit(string pidFile)
        {
            int pid = int.Parse(File.ReadAllText(pidFile));
            try
            {
                using var descendant = Process.GetProcessById(pid);
                if (!descendant.WaitForExit(1000)) throw new Exception("Nachkomme läuft nach Timeout weiter.");
            }
            catch (ArgumentException) { } // Windows hat den Prozess schon freigegeben.
        }
    }

    private static void CheckPortableHelper(string folder)
    {
        foreach (var file in Directory.GetFiles(AppContext.BaseDirectory))
            File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
        string name = "md-clip-portable-" + Guid.NewGuid().ToString("N");
        using var helper = Process.Start(new ProcessStartInfo(Path.Combine(folder, Path.GetFileName(Environment.ProcessPath!))) {
            UseShellExecute = false, ArgumentList = { "--pipe", name }
        })!;
        try
        {
            using (var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut))
            {
                pipe.Connect(5000);
                if (ClipboardService.OwnHelper(pipe)) throw new Exception("Portable Kopie als eigener Dienst erkannt.");
            }
            if (!helper.WaitForExit(3000) || helper.ExitCode != 0) throw new Exception("Fremde Pipe beschrieben.");
        }
        finally { if (!helper.HasExited) { helper.Kill(); helper.WaitForExit(); } }
    }

    private static void CheckBusyService()
    {
        string name = "md-clip-test-" + Guid.NewGuid().ToString("N");
        using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var mutex = new Mutex(false, $@"Local\{name}");
        using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using var first = new NamedPipeClientStream(".", name, PipeDirection.InOut);
        var ready = server.WaitForConnectionAsync(lifetime.Token);
        first.Connect(1000);
        ready.GetAwaiter().GetResult();
        var second = Task.Run(() => ClipboardService.Connect(name, false, lifetime.Token));
        Thread.Sleep(650);
        first.Dispose();
        server.Disconnect();
        server.WaitForConnectionAsync(lifetime.Token).GetAwaiter().GetResult();
        using var client = second.GetAwaiter().GetResult();
        if (client?.IsConnected != true || !ClipboardService.OwnHelper(client)) throw new Exception("Belegter Dienst als fehlend behandelt.");
    }

    private static void Reject(Action operation)
    {
        try { operation(); }
        catch (ClipException error) when (error.ExitCode == 3) { return; }
        throw new Exception("Erwarteter Abbruch mit Exit 3 fehlt.");
    }
}
