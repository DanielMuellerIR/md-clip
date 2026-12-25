using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using MdClip;

// Nur im Arbeitsspeicher signieren. Ein lokaler Testfeed kann niemals ein
// Update für eine ausgelieferte Installation autorisieren.
using RSA key = RSA.Create(3072);
var folder = Directory.CreateTempSubdirectory("md-clip-update-test-");
try
{
    var dir = folder.FullName;
    var version = args.Length == 0 ? new Version(1, 11, 0) : new Version(args[1]);
    var arch = UpdateFeed.Architecture;
    var file = Path.Combine(dir, $"md-clip-{version}-windows-{arch}-setup.exe");
    if (args.Length != 0) File.Copy(args[0], file);
    else File.WriteAllBytes(file, "Testpaket, nicht ausführbar"u8.ToArray());
    var source = Path.Combine(dir, "md-clip-" + arch + ".json");
    var target = Directory.CreateDirectory(Path.Combine(dir, "download")).FullName;
    var url = Path.Combine(dir, "update-url.txt");
    var pem = Path.Combine(dir, "update-public.pem");
    File.WriteAllText(pem, key.ExportSubjectPublicKeyInfoPem());
    File.WriteAllText(url, "https://example.invalid/updates/");
    _ = new UpdateFeed(dir, requireHttps: true);
    void RejectConfig()
    {
        try { _ = new UpdateFeed(dir, requireHttps: true); }
        catch (Exception error) when (error is InvalidDataException or CryptographicException or UriFormatException) { return; }
        throw new Exception("Ungültige Paketkonfiguration akzeptiert.");
    }
    using (var small = RSA.Create(1024))
        File.WriteAllText(pem, small.ExportSubjectPublicKeyInfoPem());
    RejectConfig();
    File.WriteAllText(pem, key.ExportSubjectPublicKeyInfoPem());
    foreach (string address in new[] { "https:///", "http://example.invalid/", "https://example.invalid/path",
        "https://user@example.invalid/", "https://example.invalid/?test", "https://example.invalid/#hash" })
    {
        File.WriteAllText(url, address);
        RejectConfig();
    }
    File.WriteAllText(url, new Uri(dir + Path.DirectorySeparatorChar).AbsoluteUri);
    RejectConfig();
    var feed = new UpdateFeed(dir);
    using var package = File.OpenRead(file);
    var info = new UpdateInfo(version.ToString(), arch, Convert.ToHexString(SHA256.HashData(package)));
    package.Close();

    void Sign(UpdateInfo value)
    {
        byte[] manifest = JsonSerializer.SerializeToUtf8Bytes(value);
        File.WriteAllBytes(source, manifest);
        File.WriteAllBytes(source + ".sig", key.SignData(manifest, HashAlgorithmName.SHA256, RSASignaturePadding.Pss));
    }
    static async Task MustReject(Func<Task> action, string test)
    {
        try { await action(); }
        catch (InvalidDataException) { return; }
        throw new Exception(test + " wurde unerwartet akzeptiert.");
    }

    var installed = new Version(1, 0, 0);
    Sign(info);
    if (await feed.Check(version) != null || await feed.Check(new Version(99, 0, 0)) != null)
        throw new Exception("Gleiche oder ältere Version angeboten.");
    File.AppendAllText(source, " ");
    await MustReject(() => feed.Check(installed), "Manipuliertes Manifest");
    Sign(info with { Architecture = "other" });
    await MustReject(() => feed.Check(installed), "Falsche Architektur");
    Sign(info with { Sha256 = new string('0', 64) });
    var damaged = await feed.Check(installed);
    await MustReject(() => feed.Download(damaged!, target), "Falsche Prüfsumme");
    if (Directory.EnumerateFiles(target).Any()) throw new Exception("Ungültiges Update blieb liegen.");
    Sign(info);
    var update = await feed.Check(installed) ?? throw new Exception("Gültiges Update fehlt.");
    var path = await feed.Download(update, target);
    if (args is [_, _, "--install-isolated"] && OperatingSystem.IsWindows())
    {
        var current = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "md-clip", "md-clip.exe");
        if (!File.Exists(current)) throw new Exception("Zuerst ältere Testinstallation bereitstellen.");
        var before = FileVersionInfo.GetVersionInfo(current);
        if (new Version(before.FileMajorPart, before.FileMinorPart, before.FileBuildPart) >= version)
            throw new Exception("Kein Upgrade.");
        // Den lokalen Testschlüssel ausschließlich in einer Wegwerfkopie der
        // alten App einrichten. Die eigentliche Installation bleibt unangetastet.
        string previous = Path.GetDirectoryName(current)!;
        foreach (var runtimeFile in Directory.EnumerateFiles(previous))
        {
            string name = Path.GetFileName(runtimeFile);
            if (name.StartsWith("unins") || name.StartsWith("update-")) continue;
            File.Copy(runtimeFile, Path.Combine(dir, name));
        }
        using (var app = Process.Start(new ProcessStartInfo(Path.Combine(dir, "md-clip-app.exe"), "--check-updates")
               { UseShellExecute = false })!)
        {
            try
            {
                var elapsed = Stopwatch.StartNew();
                while (!app.HasExited && app.MainWindowHandle == 0 && elapsed.Elapsed.TotalSeconds < 15)
                {
                    await Task.Delay(100);
                    app.Refresh();
                }
                if (app.HasExited || app.MainWindowTitle != "md-clip – Update" ||
                    Native.GetDlgItem(app.MainWindowHandle, 7) == 0 ||
                    !Native.PostMessageW(app.MainWindowHandle, 0x111, 7, 0) ||
                    !app.WaitForExit(6000) || app.ExitCode != 4)
                    throw new Exception("Manuelle Update-Suche oder Ablehnung fehlgeschlagen.");
                Console.WriteLine("OK: Die App bietet das signierte Update an und respektiert Nein.");
            }
            finally { if (!app.HasExited) { app.Kill(); app.WaitForExit(); } }
        }
        using var setup = Process.Start(new ProcessStartInfo(path)
        {
            Arguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /NOCLOSEAPPLICATIONS",
            UseShellExecute = false
        })!;
        if (!setup.WaitForExit(120000) || setup.ExitCode != 0) throw new Exception("Upgrade fehlgeschlagen.");
        var after = FileVersionInfo.GetVersionInfo(current);
        if (new Version(after.FileMajorPart, after.FileMinorPart, after.FileBuildPart) != version)
            throw new Exception("Upgrade hat die falsche Version installiert.");
        Console.WriteLine("OK: Upgrade auf " + version);
    }
    Console.WriteLine("OK: Signatur, Architektur, Versionsvergleich, manipuliertes Manifest und Paket, gültiger Download.");
}
finally { folder.Delete(true); }

internal static class Native
{
    [DllImport("user32.dll")] internal static extern nint GetDlgItem(nint window, int id);
    [DllImport("user32.dll")] internal static extern bool PostMessageW(nint window, uint message, nint wParam, nint lParam);
}
