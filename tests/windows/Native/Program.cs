using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using MdClip;

// Eigener Win32-Lieferant und Leser für eine isolierte Windows-Sitzung.
// Nur der Test für einen Fehler nach EmptyClipboard ruft die Schreibfunktion direkt auf.
internal sealed class Provider : NativeWindow
{
    private const uint Bitmap = 2, Unicode = 13, Dib = 8;
    private const string Original = "Verzögert geliefert — Grüße";
    private const string Replacement = "Neue Kopie";
    private readonly string cli;
    private int renders;

    private Provider(string cli)
    {
        this.cli = cli;
        CreateHandle(new CreateParams());
    }

    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--contracts"]) return Contracts.Run();
        if (args is ["--pipe", var name])
        {
            using var server = new System.IO.Pipes.NamedPipeServerStream(name);
            server.WaitForConnection();
            return server.ReadByte() == -1 ? 0 : 1;
        }
        if (args is ["--abrupt", var marker])
        {
            _ = ConversionPipeline.RunProcess(Environment.ProcessPath!, [], ["--keep-pipe", marker],
                AppContext.BaseDirectory, new Dictionary<string, string>(), false, TimeSpan.FromSeconds(30));
            Environment.Exit(SpinWait.SpinUntil(() => File.Exists(marker) && new FileInfo(marker).Length > 0, 5000) ? 0 : 1);
        }
        if (args is ["--echo", var value])
        {
            if (value != Environment.GetEnvironmentVariable("MD_CLIP_TEST_ARGUMENT")) return 2;
            Console.OpenStandardInput().CopyTo(Console.OpenStandardOutput());
            Console.Error.Write("diagnostic");
            return 0;
        }
        if (args is ["--block"]) { Thread.Sleep(15000); return 0; }
        if (args is ["--keep-pipe", var pidFile])
        {
            using var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--block")
                { UseShellExecute = false });
            File.WriteAllText(pidFile, child!.Id.ToString());
            return 0;
        }
        if (args is not ["--isolated", var path] || !File.Exists(path)) return 2;
        var provider = new Provider(Path.GetFullPath(path));
        try
        {
            provider.TestDelayed();
            provider.TestPreviewUndo();
            provider.TestBitmap();
            provider.TestAfterClear();
            return 0;
        }
        finally { provider.DestroyHandle(); }
    }

    protected override void WndProc(ref Message message)
    {
        if (message.Msg == 0x305 && message.WParam == Unicode) // WM_RENDERFORMAT
        {
            renders++;
            Thread.Sleep(125);
            var data = Encoding.Unicode.GetBytes(Original + "\0");
            var memory = GlobalAlloc(0x42, (nuint)data.Length);
            var ptr = GlobalLock(memory);
            if (ptr != 0)
            {
                Marshal.Copy(data, 0, ptr, data.Length);
                GlobalUnlock(memory);
                if (SetClipboardData(Unicode, memory) != 0) return;
            }
            GlobalFree(memory);
            return;
        }
        base.WndProc(ref message);
    }

    private void TestDelayed()
    {
        Open();
        try
        {
            Check(EmptyClipboard(), "Leeren");
            SetClipboardData(Unicode, 0);
        }
        finally { CloseClipboard(); }
        Run("--stdin --plain --replace --undo-mode safe", Replacement);
        Check(renders == 1, "WM_RENDERFORMAT");
        Run("--undo");
        Check(Clipboard.GetText() == Original, "Rücknahme des verzögerten Textes");
        Console.WriteLine("OK: Verzögerte Quelle und synthetisierte Textformate.");
    }

    private void TestPreviewUndo()
    {
        Run("--stdin --plain --replace --undo-mode safe", Replacement);
        string stale = ClipboardService.Read(true, "none").Token!;
        Check(ClipboardService.PreviewStatus(stale) == (true, true, false), "Vorschau mit Undo");
        ClipboardService.Cancel(stale);
        Run("--stdin --plain --replace --undo-mode safe", "Zweite Ersetzung");
        try
        {
            ClipboardService.UndoPreview(stale);
            throw new Exception("Abgelaufene Vorschau hat die neuere Ersetzung zurückgenommen.");
        }
        catch (ClipException error) when (error.ExitCode == 1) { }
        Check(Clipboard.GetText() == "Zweite Ersetzung", "Neuere Ersetzung");
        string active = ClipboardService.Read(true, "none").Token!;
        ClipboardService.UndoPreview(active);
        Check(Clipboard.GetText() == Replacement, "Undo der aktiven Vorschau");
        Console.WriteLine("OK: Nur eine gültige Vorschau kann ihr Undo verbrauchen.");
    }

    private void TestBitmap()
    {
        byte[] pixels = [0x00, 0x22, 0x44, 0, 0x88, 0xAA, 0xCC, 0];
        Open();
        try
        {
            Check(EmptyClipboard(), "Leeren");
            var bitmap = CreateBitmap(2, 1, 1, 32, pixels);
            Check(bitmap != 0, "Testbitmap");
            if (SetClipboardData(Bitmap, bitmap) == 0)
            {
                DeleteObject(bitmap);
                throw new Exception("Testbitmap nicht übernommen.");
            }
        }
        finally { CloseClipboard(); }
        var original = ReadPixels();
        Check(original.SequenceEqual(pixels), "Pixel der Ausgangskopie");
        Run("--stdin --plain --replace --undo-mode safe", Replacement);
        Check(Clipboard.GetText() == Replacement, "Bitmap ersetzen");
        Run("--undo");
        Check(ReadPixels().SequenceEqual(original), "Wiederhergestellte Pixel");
        Console.WriteLine("OK: Bitmap-Handle, synthetisiertes DIB und identische Pixeldaten.");
    }

    private byte[] ReadPixels()
    {
        Open();
        try
        {
            var bytes = new byte[8];
            Check(GetBitmapBits(GetClipboardData(Bitmap), bytes.Length, bytes) == bytes.Length, "Bitmap lesen");
            Check(GetClipboardData(Dib) != 0, "DIB fehlt");
            return bytes;
        }
        finally { CloseClipboard(); }
    }

    private void TestAfterClear()
    {
        // Ungültige Formatnummer nach einem gültigen Format. Der Teilerfolg
        // muss zur eigenen Generation gehören, sonst wäre jede Rücknahme riskant.
        var stamp = ClipboardNative.ReadStamp();
        var text = new ClipboardEntry(Unicode, Encoding.Unicode.GetBytes(Original + "\0"));
        try
        {
            ClipboardNative.Write(Handle, stamp, [text, new ClipboardEntry(uint.MaxValue, [1])], () => true);
            throw new Exception("Windows hat die ungültige Formatnummer akzeptiert.");
        }
        catch (ClipboardWriteException error) when (error.Stamp is { } changed)
        {
            Check(changed != stamp && changed == ClipboardNative.ReadStamp(), "Generation nach Schreibfehler");
            ClipboardNative.Write(Handle, changed, [text], () => true);
            Check(Clipboard.GetText() == Original, "Wiederholung nach Fehler");
        }
        Open();
        try { Check(EmptyClipboard(), "Aufräumen"); }
        finally { CloseClipboard(); }
        Console.WriteLine("OK: Schreibfehler nach dem Leeren und erneutes Schreiben.");
    }

    private void Run(string arguments, string? content = null)
    {
        using var child = Process.Start(new ProcessStartInfo(cli, arguments)
        {
            UseShellExecute = false, RedirectStandardInput = true, CreateNoWindow = true,
            StandardInputEncoding = new UTF8Encoding(false)
        })!;
        if (content != null) child.StandardInput.Write(content);
        child.StandardInput.Close();
        var watch = Stopwatch.StartNew();
        while (!child.WaitForExit(10))
        {
            Application.DoEvents();
            if (watch.Elapsed.TotalSeconds > 25)
            {
                child.Kill();
                throw new TimeoutException(arguments);
            }
        }
        Check(child.ExitCode == 0, arguments);
    }

    private void Open()
    {
        for (int i = 0; i < 50; i++)
        {
            if (OpenClipboard(Handle)) return;
            Thread.Sleep(10);
        }
        throw new Exception("Zwischenablage belegt.");
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new Exception(message);
    }

    [DllImport("user32.dll")] private static extern bool OpenClipboard(nint owner);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern nint SetClipboardData(uint format, nint value);
    [DllImport("user32.dll")] private static extern nint GetClipboardData(uint format);
    [DllImport("gdi32.dll")] private static extern nint CreateBitmap(int width, int height, uint planes, uint bits, byte[] pixels);
    [DllImport("gdi32.dll")] private static extern int GetBitmapBits(nint handle, int size, [Out] byte[] pixels);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint handle);
    [DllImport("kernel32.dll")] private static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint handle);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(nint handle);
    [DllImport("kernel32.dll")] private static extern nint GlobalFree(nint handle);
}
