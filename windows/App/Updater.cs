using System.Diagnostics;
using System.IO;
using System.Windows;

namespace MdClip;

internal static class Updater
{
    private static bool Configured => File.Exists(Path.Combine(AppContext.BaseDirectory, "update-url.txt"))
        && File.Exists(Path.Combine(AppContext.BaseDirectory, "update-public.pem"));

    public static void Schedule()
    {
        if (!Configured) return;
        try
        {
            // Die erste Instanz beansprucht das Zeitfenster vor dem Netzwerkzugriff.
            Directory.CreateDirectory(Preferences.DirectoryPath);
            var path = Path.Combine(Preferences.DirectoryPath, "last-update-check");
            using var stamp = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            DateTime now = DateTime.UtcNow;
            if (stamp.Length > 0 && File.GetLastWriteTimeUtc(path) is var last && last <= now &&
                now - last < TimeSpan.FromHours(24)) return;
            stamp.WriteByte(1);
            using var helper = Workflow.LaunchApp("--internal-background");
        }
        catch (Exception) { /* Eine fehlgeschlagene stille Suche ändert das Konvertierungsergebnis nicht. */ }
    }

    public static int Run(bool silent)
    {
        if (!Configured)
        {
            if (!silent) MessageBox.Show(UiText.Pick("Für diese Installation ist keine signierte Updatequelle eingerichtet.", "No signed update source is configured for this installation."), "md-clip");
            return 2;
        }
        using var mutex = new Mutex(false, @"Local\md-clip-update");
        try { if (!mutex.WaitOne(0)) return 0; } catch (AbandonedMutexException) { }
        try
        {
            try { CleanDownloads(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Gesperrte Altdateien dürfen die nächste Updatesuche nicht verhindern.
            }
            var feed = new UpdateFeed(AppContext.BaseDirectory);
            var update = feed.Check(new Version(Workflow.Version)).GetAwaiter().GetResult();
            if (update == null)
            {
                if (!silent) MessageBox.Show(UiText.Pick("md-clip ist aktuell.", "md-clip is up to date."), "md-clip");
                return 0;
            }
            if (MessageBox.Show((UiText.German ? $"md-clip {update.Version} herunterladen und installieren?\n\n" : $"Download and install md-clip {update.Version}?\n\n") +
                    UiText.Pick("Die App wird danach nicht automatisch gestartet. Eine noch mögliche Rücknahme kann verfallen.", "The app will not restart automatically. You may lose the option to undo the last replacement."),
                    "md-clip – Update", MessageBoxButton.YesNo, MessageBoxImage.Question,
                    MessageBoxResult.No) != MessageBoxResult.Yes) return 4;
            string folder = Path.Combine(Preferences.DirectoryPath, "Updates", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string setup = feed.Download(update, folder).GetAwaiter().GetResult();
            using var installer = Process.Start(new ProcessStartInfo(setup) { UseShellExecute = false, WorkingDirectory = folder });
            return installer == null ? 3 : 0;
        }
        catch (Exception)
        {
            if (!silent) MessageBox.Show(UiText.Pick("Das Update konnte nicht abgerufen oder verifiziert werden.", "Could not download or verify the update."), "md-clip",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return 3;
        }
        finally { mutex.ReleaseMutex(); }
    }

    private static void CleanDownloads()
    {
        string root = Path.Combine(Preferences.DirectoryPath, "Updates");
        if (!Directory.Exists(root)) return;
        foreach (var dir in new DirectoryInfo(root).EnumerateDirectories())
        {
            try
            {
                if (!Guid.TryParseExact(dir.Name, "N", out _) || dir.Attributes.HasFlag(FileAttributes.ReparsePoint)
                    || dir.LastWriteTimeUtc > DateTime.UtcNow.AddDays(-1)) continue;
                foreach (var old in dir.EnumerateFiles("md-clip-*-setup.exe")) old.Delete();
                if (!dir.EnumerateFileSystemInfos().Any()) dir.Delete();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Andere Downloadordner bleiben unabhängig davon bereinigbar.
            }
        }
    }
}
