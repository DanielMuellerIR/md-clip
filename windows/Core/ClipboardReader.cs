using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace MdClip;

internal sealed record ClipboardCapture(ClipboardStamp Stamp, ClipboardEntry[] Sources, ClipboardEntry[]? Snapshot);

internal static class ClipboardReader
{
    private static readonly TimeSpan RenderTimeout = TimeSpan.FromSeconds(5);

    internal static ClipboardCapture Read(ClipboardStamp? expected, string sourceFormat)
    {
        using var process = StartWorker();
        ClipboardCapture? partial = null;
        var task = Task.Run(() =>
        {
            var request = new ClipboardWire(process.StandardInput.BaseStream);
            request.WriteInt(ClipboardWire.Version);
            request.WriteInt(expected is null ? 0 : 1);
            if (expected is { } stamp)
                request.WriteStamp(stamp);
            request.WriteText(sourceFormat);
            // Das Schreibende bleibt zur Lebenszeitüberwachung offen. Die kurze
            // Anfrage muss trotzdem sofort beim Leser ankommen.
            process.StandardInput.BaseStream.Flush();
            var response = new ClipboardWire(process.StandardOutput.BaseStream);
            response.CheckResult();
            var sourceStamp = response.ReadStamp();
            var sourceList = new List<ClipboardEntry>(3);
            int remaining = ClipboardNative.MaxBytes;
            int frame;
            while ((frame = response.ReadInt()) != 0)
            {
                if (frame != -1)
                    response.ReadError(frame);
                if (sourceList.Count == 3)
                    throw ClipboardWire.Invalid();
                sourceStamp = response.ReadStamp();
                var format = response.ReadInt();
                if (format <= 0 || format > ushort.MaxValue)
                    throw ClipboardWire.Invalid();
                var bytes = response.ReadBytes(ClipboardNative.MaxBytes) ?? throw ClipboardWire.Invalid();
                sourceList.Add(new ClipboardEntry((uint)format, bytes));
                remaining -= bytes.Length;
                Volatile.Write(ref partial, new ClipboardCapture(sourceStamp, sourceList.ToArray(), null));
            }
            var sources = sourceList.ToArray();
            response.CheckResult();
            var finalStamp = response.ReadStamp();
            if (response.ReadInt() == 0)
                return new ClipboardCapture(finalStamp, sources, null);

            var other = response.ReadEntries(remaining);
            var data = sources.Concat(other).ToDictionary(entry => entry.Format);
            int count = response.ReadInt();
            if (count < 0 || count > data.Count || count > ClipboardNative.MaxFormats)
                throw ClipboardWire.Invalid();
            var ordered = new ClipboardEntry[count];
            for (int i = 0; i < count; i++)
            {
                var format = unchecked((uint)response.ReadInt());
                if (!data.Remove(format, out var entry))
                    throw ClipboardWire.Invalid();
                ordered[i] = entry;
            }
            return new ClipboardCapture(finalStamp, sources, ordered);
        });
        try
        {
            return task.WaitAsync(RenderTimeout).GetAwaiter().GetResult();
        }
        catch (TimeoutException)
        {
            StopWorker(process);
            var captured = Volatile.Read(ref partial);
            if (expected is not { } initial)
                return captured ?? throw new ClipException(1, "Eine Windows-Zwischenablagequelle hat nicht rechtzeitig geantwortet.");
            var capture = captured ?? new ClipboardCapture(initial, [], null);
            if (ClipboardNative.ReadStamp() != capture.Stamp)
                throw new ClipException(1, "Die Zwischenablage wurde während der Sicherung geändert.");
            return capture;
        }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            throw new ClipException(1, "Die Windows-Zwischenablage konnte nicht gelesen werden.");
        }
        finally
        {
            StopWorker(process);
        }
    }

    private static Process StartWorker()
    {
        var startInfo = ClipboardService.ServerStartInfo();
        startInfo.ArgumentList.Add("--read-worker");
        startInfo.RedirectStandardInput = true;
        startInfo.StandardInputEncoding = new UTF8Encoding(false);
        startInfo.RedirectStandardOutput = true;
        try
        {
            return Process.Start(startInfo) ?? throw new InvalidOperationException();
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception)
        {
            throw new ClipException(1, "Der Windows-Zwischenablageprozess konnte nicht gestartet werden.");
        }
    }

    private static void StopWorker(Process worker)
    {
        try
        {
            if (!worker.WaitForExit(100))
            {
                worker.Kill();
                if (!worker.WaitForExit(500))
                    throw new ClipException(1, "Der Windows-Zwischenablageprozess konnte nicht beendet werden.");
            }
        }
        catch (InvalidOperationException) when (worker.HasExited)
        {
            // Der Prozess kann sich zwischen WaitForExit und Kill beenden.
        }
        catch (Win32Exception)
        {
            if (!worker.HasExited)
                throw new ClipException(1, "Der Windows-Zwischenablageprozess konnte nicht beendet werden.");
        }
    }

    internal static int RunWorker()
    {
        if (!Console.IsInputRedirected || !Console.IsOutputRedirected)
            return 1;
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        var request = new ClipboardWire(input);
        var response = new ClipboardWire(output);
        try
        {
            if (request.ReadInt() != ClipboardWire.Version)
                return 1;
            var expected = request.ReadInt() == 0 ? (ClipboardStamp?)null : request.ReadStamp();
            var sourceFormat = request.ReadText(16);
            // Der Elternprozess hält stdin bis zur Antwort offen. Stirbt er bei
            // blockierendem WM_RENDERFORMAT, bleibt auch kein Leser hängen.
            new Thread(() => WatchParent(input)) { IsBackground = true }.Start();
            Capture(response, expected, sourceFormat);
            return 0;
        }
        catch (ClipException error)
        {
            response.WriteError(error);
            return error.ExitCode;
        }
        catch (IOException)
        {
            return 1;
        }
    }

    private static void WatchParent(Stream input)
    {
        try
        {
            input.ReadByte();
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException)
        {
            // Eine geschlossene Pipe bedeutet ebenfalls, dass der Auftrag beendet ist.
        }
        Environment.Exit(1);
    }

    private static void Capture(ClipboardWire response, ClipboardStamp? expected, string sourceFormat)
    {
        uint[] sourceFormats = sourceFormat switch
        {
            "none" => [],
            "html" => [ClipboardNative.HtmlFormat],
            "rtf" => [ClipboardNative.RtfFormat],
            "plain" => [ClipboardNative.UnicodeText],
            "auto" => [ClipboardNative.HtmlFormat, ClipboardNative.RtfFormat, ClipboardNative.UnicodeText],
            _ => throw new ClipException(1, "Das angeforderte Windows-Zwischenablageformat ist unbekannt."),
        };
        using var opened = ClipboardNative.Open(0);
        var initial = ClipboardNative.CurrentStamp();
        if (expected is { } stamp && initial != stamp)
            throw new ClipException(1, "Die Zwischenablage wurde während der Vorbereitung geändert.");

        int remaining = ClipboardNative.MaxBytes;
        bool secured = expected is not null;
        var formats = secured ? ClipboardNative.Enumerate() : [];
        secured &= formats.Length <= ClipboardNative.MaxFormats;
        var sources = new List<ClipboardEntry>(3);
        response.WriteInt(0);
        response.WriteStamp(initial);
        foreach (var format in sourceFormats)
        {
            try
            {
                // Die Alternativen stammen aus derselben geöffneten Generation.
                // Nur die Rücknahme muss insgesamt in eine Sicherung passen.
                var bytes = ClipboardNative.Read(format, ClipboardNative.MaxBytes);
                if (bytes is null)
                    continue;
                var sourceStamp = ClipboardNative.CurrentStamp();
                if (sourceStamp.Owner != initial.Owner)
                    throw new ClipException(1, "Der Zwischenablage-Eigentümer wurde während des Lesens geändert.");
                sources.Add(new ClipboardEntry(format, bytes));
                remaining -= bytes.Length;
                if (remaining < 0) secured = false;
                response.WriteInt(-1);
                response.WriteStamp(sourceStamp);
                response.WriteInt(checked((int)format));
                response.WriteBytes(bytes);
            }
            catch (UnreadableClipboardFormatException)
            {
                if (Array.IndexOf(formats, format) >= 0)
                    secured = false;
            }
        }
        response.WriteInt(0);

        var other = new List<ClipboardEntry>();
        if (secured && formats.All(ClipboardNative.IsReproducible))
        {
            try
            {
                foreach (var format in formats)
                {
                    if (sources.Exists(entry => entry.Format == format))
                        continue;
                    var data = ClipboardNative.Read(format, remaining) ?? throw new UnreadableClipboardFormatException();
                    other.Add(new ClipboardEntry(format, data));
                    remaining -= data.Length;
                }
                // Durch verzögerte Materialisierung dürfen keine Formate verloren gehen.
                secured = formats.SequenceEqual(ClipboardNative.Enumerate());
            }
            catch (UnreadableClipboardFormatException)
            {
                secured = false;
            }
        }
        else
        {
            secured = false;
        }

        var finalStamp = ClipboardNative.CurrentStamp();
        if (finalStamp.Owner != initial.Owner)
            throw new ClipException(1, "Der Zwischenablage-Eigentümer wurde während der Sicherung geändert.");
        opened.Dispose();
        response.WriteInt(0);
        response.WriteStamp(finalStamp);
        response.WriteInt(secured ? 1 : 0);
        if (secured)
        {
            response.WriteEntries(other);
            response.WriteInt(formats.Length);
            foreach (var format in formats)
                response.WriteInt(checked((int)format));
        }
    }
}
