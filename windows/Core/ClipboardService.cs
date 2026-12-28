using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace MdClip;

public sealed record ClipboardInput(byte[]? Html, byte[]? Rtf, byte[]? Plain, string? Token, bool Secured,
    bool? WordHtml = null, bool InvalidHtml = false);

public static class ClipboardService
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan IdleExit = TimeSpan.FromSeconds(10);
    private static readonly Lazy<string> PipeName = new(GetPipeName);
    private static readonly Lazy<uint> Session = new(() =>
    {
        using var process = Process.GetCurrentProcess();
        return checked((uint)process.SessionId);
    });

    public static bool IsInteractive() => OperatingSystem.IsWindows() && Environment.UserInteractive && Session.Value != 0;

    public static ClipboardInput Read(bool prepare, string sourceFormat = "auto")
    {
        EnsureInteractive();
        if (!prepare)
            return ClipboardSource.ToInput(ClipboardReader.Read(null, sourceFormat).Sources);

        var (token, secured, sources) = Request(ClipboardCommand.Prepare, true, sourceFormat, null, response =>
        {
            var prepared = response.ReadText(64);
            var snapshotAvailable = response.ReadInt() == 1;
            return (prepared, snapshotAvailable, response.ReadEntries(3 * ClipboardNative.MaxBytes, maxCount: 3));
        });
        try
        {
            return ClipboardSource.ToInput(sources, token, secured);
        }
        catch
        {
            Cancel(token);
            throw;
        }
    }

    internal static void ValidateText(string text)
    {
        if (text.Contains('\0'))
            throw new ClipException(3, "Windows-Zwischenablagetext darf keine Nullzeichen enthalten.");
        if (text.Length > (ClipboardNative.MaxBytes - 2) / 2)
            throw new ClipException(3, "Das Ergebnis überschreitet die Größenbegrenzung der Zwischenablage.");
    }

    public static void Replace(string token, string text)
    {
        ValidateText(text);
        var bytes = new byte[Encoding.Unicode.GetByteCount(text) + 2];
        Encoding.Unicode.GetBytes(text.AsSpan(), bytes.AsSpan());
        Request(ClipboardCommand.Replace, false, token, bytes, _ => true);
    }

    public static void Cancel(string token)
    {
        try
        {
            Request(ClipboardCommand.Cancel, false, token, null, _ => true);
        }
        catch (ClipException)
        {
            // Bei einem nicht erreichbaren Dienst endet die Vorbereitung mit dem
            // Aufrufer oder mit ihrer unveränderten Frist.
        }
    }

    public static void Undo() => Request(ClipboardCommand.Undo, false, null, null, _ => true);

    internal static void UndoPreview(string token) =>
        Request(ClipboardCommand.UndoPreview, false, token, null, _ => true);

    public static (bool Valid, bool Undo) Status(string token)
    {
        try
        {
            return Request(ClipboardCommand.Status, false, token, null,
                response => (response.ReadInt() == 1, response.ReadInt() == 1));
        }
        catch (ClipException)
        {
            return (false, false);
        }
    }

    private sealed class UnsupportedPreviewStatus : Exception;

    public static (bool Valid, bool Undo, bool StandaloneOnly) PreviewStatus(string token)
    {
        try
        {
            // Der gemeinsame v1-Dienst kann älter als die Vorschau sein.
            // Nur eine Antwort auf den neuen Befehl bestätigt tokengebundenes Undo.
            return Request(ClipboardCommand.PreviewStatus, false, token, null,
                response => (response.ReadInt() == 1, response.ReadInt() == 1, false));
        }
        catch (UnsupportedPreviewStatus)
        {
            var legacy = Status(token);
            return (legacy.Valid, false, legacy.Valid && legacy.Undo);
        }
    }

    public static void StopForSetup()
    {
        if (!IsInteractive()) return;
        Request(ClipboardCommand.StopForSetup, false, null, null, _ => true);
        using var mutex = new Mutex(false, $@"Local\{PipeName.Value}");
        try
        {
            if (!mutex.WaitOne(TimeSpan.FromSeconds(3))) throw Unavailable();
        }
        catch (AbandonedMutexException) { }
        mutex.ReleaseMutex();
    }

    public static int RunReadWorker() => IsInteractive() ? ClipboardReader.RunWorker() : 1;

    public static int RunServer()
    {
        if (!IsInteractive())
            return 1;
        using var mutex = new Mutex(false, $@"Local\{PipeName.Value}");
        try
        {
            if (!mutex.WaitOne(0))
                return 0;
        }
        catch (AbandonedMutexException)
        {
            // Die vorherige Instanz hat ihren ausschließlich flüchtigen Zustand verloren.
        }

        var window = ClipboardNative.CreateOwnerWindow();
        try
        {
            using var state = new ServerState(window);
            using var pipe = new NamedPipeServerStream(PipeName.Value, PipeDirection.InOut, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | PipeOptions.FirstPipeInstance);
            var idle = Stopwatch.StartNew();
            while (true)
            {
                var connection = pipe.WaitForConnectionAsync();
                while (!connection.IsCompleted)
                {
                    ClipboardNative.PumpOwnerWindow();
                    state.Refresh();
                    if (!state.HasState && idle.Elapsed >= IdleExit)
                        return 0;
                    Thread.Sleep(40);
                }
                connection.GetAwaiter().GetResult();
                try
                {
                    if (GetNamedPipeClientSessionId(pipe.SafePipeHandle, out var session) && session == Session.Value &&
                        GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var pid) && IsSameUser(pid))
                        Serve(pipe, pid, state);
                }
                catch (Exception error) when (error is IOException or InvalidDataException or OperationCanceledException)
                {
                    // Ein fehlerhafter oder verschwundener Client beendet den Dienst nicht.
                }
                finally
                {
                    pipe.Disconnect();
                    idle.Restart();
                }
                if (state.Stopping) return 0;
            }
        }
        finally
        {
            ClipboardNative.DestroyWindow(window);
            mutex.ReleaseMutex();
        }
    }

    internal static ProcessStartInfo ServerStartInfo()
    {
        var info = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "md-clip.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
        };
        info.ArgumentList.Add("--internal-clipboard-server");
        return info;
    }

    private static void Serve(NamedPipeServerStream pipe, uint pid, ServerState state)
    {
        using var readDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var request = new ClipboardWire(pipe, readDeadline.Token);
        if (request.ReadInt() != ClipboardWire.Version)
            return;
        var command = (ClipboardCommand)request.ReadInt();
        var token = request.ReadText(64);
        var bytes = command == ClipboardCommand.Replace ? request.ReadBytes(ClipboardNative.MaxBytes) : null;
        ClipboardCapture? capture = null;
        string? prepared = null;
        (bool Valid, bool Undo) status = default;
        ClipException? failure = null;
        state.Refresh();
        try
        {
            switch (command)
            {
                case ClipboardCommand.Prepare:
                    (prepared, capture) = state.Prepare(pid, token);
                    break;
                case ClipboardCommand.Replace:
                    if (bytes is null || bytes.Length < 2 || bytes.Length % 2 != 0 || bytes[^1] != 0 || bytes[^2] != 0)
                        throw ClipboardWire.Invalid();
                    state.Replace(token, bytes);
                    break;
                case ClipboardCommand.Cancel:
                    state.Cancel(token);
                    break;
                case ClipboardCommand.Undo:
                    state.UndoLast();
                    break;
                case ClipboardCommand.UndoPreview:
                    state.UndoLast(token);
                    break;
                case ClipboardCommand.StopForSetup:
                    state.Stop();
                    break;
                case ClipboardCommand.Status:
                case ClipboardCommand.PreviewStatus:
                    status = state.Status(token);
                    break;
                default:
                    throw ClipboardWire.Invalid();
            }
        }
        catch (ClipException error)
        {
            failure = error;
        }

        using var writeDeadline = new CancellationTokenSource(TimeSpan.FromSeconds(capture is null ? 3 : 6));
        var response = new ClipboardWire(pipe, writeDeadline.Token);
        try
        {
            if (failure is not null)
            {
                response.WriteError(failure);
                response.ReadInt();
                return;
            }
            response.WriteInt(0);
            if (capture is not null && prepared is not null)
            {
                response.WriteText(prepared);
                response.WriteInt(capture.Snapshot is null ? 0 : 1);
                response.WriteEntries(capture.Sources);
            }
            if (command is ClipboardCommand.Status or ClipboardCommand.PreviewStatus)
            {
                response.WriteInt(status.Valid ? 1 : 0);
                response.WriteInt(status.Undo ? 1 : 0);
            }
            // DisconnectNamedPipe verwirft ungelesene Bytes. Die Quittung belegt,
            // dass die vollständige Antwort beim Client angekommen ist.
            if (response.ReadInt() != ClipboardWire.Version)
                throw ClipboardWire.Invalid();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or OperationCanceledException)
        {
            if (prepared is not null)
                state.Cancel(prepared);
            throw;
        }
    }

    private static T Request<T>(ClipboardCommand command, bool start, string? token, byte[]? payload,
        Func<ClipboardWire, T> decode)
    {
        EnsureInteractive();
        try
        {
            using var deadline = new CancellationTokenSource(command is ClipboardCommand.Status or ClipboardCommand.PreviewStatus or ClipboardCommand.Cancel
                ? TimeSpan.FromMilliseconds(600)
                : TimeSpan.FromSeconds(command == ClipboardCommand.Prepare ? 18 : 11));
            using var pipe = Connect(PipeName.Value, start, deadline.Token);
            if (pipe is null)
            {
                if (command is ClipboardCommand.Status or ClipboardCommand.PreviewStatus or ClipboardCommand.Cancel or ClipboardCommand.StopForSetup)
                    return default!;
                throw new ClipException(1, command == ClipboardCommand.Undo
                    ? "Es gibt keine gültige Ersetzung zum Rückgängigmachen."
                    : "Die Vorbereitung der Zwischenablage ist nicht mehr gültig.");
            }
            // Die Sitzung kann zwischen der Setup-Prüfung und Connect zu
            // einer portablen Kopie gewechselt haben. Nie deren Undo löschen.
            if (command == ClipboardCommand.StopForSetup && !OwnHelper(pipe))
                throw Unavailable();
            var wire = new ClipboardWire(pipe, deadline.Token);
            wire.WriteInt(ClipboardWire.Version);
            wire.WriteInt((int)command);
            wire.WriteText(token ?? "");
            if (payload is not null)
                wire.WriteBytes(payload);
            try
            {
                wire.CheckResult();
            }
            catch (IOException) when (command == ClipboardCommand.PreviewStatus && !deadline.IsCancellationRequested)
            {
                // Alte Dienste schließen die Verbindung nach dem unbekannten
                // Befehl. Verbindungsfehler und Zeitlimits bleiben Statusfehler.
                throw new UnsupportedPreviewStatus();
            }
            catch (ClipException)
            {
                wire.WriteInt(ClipboardWire.Version);
                throw;
            }
            var result = decode(wire);
            wire.WriteInt(ClipboardWire.Version);
            return result;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or OperationCanceledException or Win32Exception)
        {
            throw Unavailable();
        }
    }

    internal static NamedPipeClientStream? Connect(string name, bool start, CancellationToken deadline)
    {
        var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, TokenImpersonationLevel.Identification);
        try
        {
            bool launched = false;
            while (true)
            {
                deadline.ThrowIfCancellationRequested();
                try
                {
                    pipe.ConnectAsync(250, deadline).GetAwaiter().GetResult();
                    break;
                }
                catch (TimeoutException)
                {
                    // Solange Prepare die einzige Pipe belegt, weiter warten.
                    // Der bisherige Dienst kann sich inzwischen beendet haben.
                    if (Mutex.TryOpenExisting($@"Local\{name}", out var server))
                    {
                        server.Dispose();
                        continue;
                    }
                    if (!start)
                    {
                        pipe.Dispose();
                        return null;
                    }
                    if (!launched)
                    {
                        StartDetachedServer();
                        launched = true;
                    }
                }
            }
            if (!GetNamedPipeServerSessionId(pipe.SafePipeHandle, out var session) || session != Session.Value ||
                !GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var pid) || !IsSameUser(pid))
                throw Unavailable();
            return pipe;
        }
        catch
        {
            pipe.Dispose();
            throw;
        }
    }

    // Der Dienst überlebt den Aufrufer. Selbst bei umgeleiteten Standardkanälen
    // würde Process.Start weitere vererbbare Pipe-Handles übernehmen und z. B.
    // PowerShell bis zum Ablauf der Rücknahme auf EOF warten lassen.
    private static void StartDetachedServer()
    {
        string path = ServerStartInfo().FileName;
        if (!WindowsProcess.StartDetached(path, "--internal-clipboard-server"))
            throw Unavailable();
    }

    private static string GetPipeName()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User?.Value ?? throw Unavailable();
        return $"md-clip-clipboard-v{ClipboardWire.Version}-{sid}-{Session.Value}";
    }

    internal static bool OwnHelper(NamedPipeClientStream pipe)
    {
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var pid)) return false;
        using var process = OpenProcessForQuery(0x1000, false, pid);
        var path = new StringBuilder(32768);
        int size = path.Capacity;
        return !process.IsInvalid && QueryFullProcessImageNameW(process, 0, path, ref size) &&
            string.Equals(path.ToString(), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSameUser(uint pid)
    {
        if (pid == 0)
            return false;
        using var process = OpenProcessForQuery(0x1000, false, pid);
        if (process.IsInvalid || !OpenProcessToken(process, 0x0008, out var token))
            return false;
        using (token)
        using (var peer = new WindowsIdentity(token.DangerousGetHandle()))
        using (var user = WindowsIdentity.GetCurrent())
            return peer.User is { } sid && sid == user.User;
    }

    private static void EnsureInteractive()
    {
        if (!IsInteractive())
            throw new ClipException(1, "Eine interaktive Windows-Zwischenablage ist nicht verfügbar.");
    }

    private static ClipException Unavailable() => new(1, "Der Windows-Zwischenablagedienst ist nicht erreichbar.");

    private sealed class ServerState(nint window) : IDisposable
    {
        private Pending? _pending;
        private Saved? _undo;
        internal bool Stopping { get; private set; }

        internal void Stop()
        {
            if (_pending != null) throw new ClipException(1, "Bitte zuerst die laufende Vorschau schließen.");
            Stopping = true;
        }

        internal bool HasState => _pending is not null || _undo is not null;

        internal void Refresh()
        {
            var current = ClipboardNative.CurrentStamp();
            if (_undo is { } undo && (Stopwatch.GetElapsedTime(undo.Created) >= Lifetime || undo.Stamp != current))
                _undo = null;
            if (_pending is { } pending && (pending.Stamp != current || !IsActive(pending)))
                ClearPending();
        }

        private static bool IsActive(Pending pending) => Stopwatch.GetElapsedTime(pending.Created) < Lifetime &&
            WaitForSingleObject(pending.Process, 0) == 0x102;

        internal (string Token, ClipboardCapture Capture) Prepare(uint pid, string sourceFormat)
        {
            if (_pending is not null)
                throw new ClipException(1, "Eine andere Ersetzung ist bereits vorbereitet.");
            var process = OpenProcess(0x00100000, false, pid);
            try
            {
                if (process.IsInvalid)
                    throw new ClipException(1, "Die vorbereitende Anwendung ist nicht mehr erreichbar.");
                var capture = ClipboardReader.Read(ClipboardNative.ReadStamp(), sourceFormat);
                if (ClipboardNative.ReadStamp() != capture.Stamp)
                    throw new ClipException(1, "Die Zwischenablage wurde während der Vorbereitung geändert.");
                if (WaitForSingleObject(process, 0) != 0x102)
                    throw new ClipException(1, "Die vorbereitende Anwendung wurde beendet.");
                var token = Guid.NewGuid().ToString("N");
                _pending = new Pending(token, capture.Stamp, capture.Snapshot, Stopwatch.GetTimestamp(), process);
                return (token, capture);
            }
            finally
            {
                if (_pending is null)
                    process.Dispose();
            }
        }

        internal void Replace(string token, byte[] text)
        {
            if (_pending is not { } pending || pending.Token != token)
                throw new ClipException(1, "Die Vorbereitung ist abgelaufen oder die Zwischenablage wurde geändert.");
            try
            {
                var stamp = ClipboardNative.Write(window, pending.Stamp,
                    [new ClipboardEntry(ClipboardNative.UnicodeText, text)], () => IsActive(pending));
                _undo = pending.Snapshot is { } entries ? new Saved(stamp, entries, Stopwatch.GetTimestamp()) : null;
            }
            catch (ClipboardWriteException error)
            {
                if (error.Stamp is { } stamp)
                    _undo = pending.Snapshot is { } entries ? new Saved(stamp, entries, Stopwatch.GetTimestamp()) : null;
                throw new ClipException(1, error.Message);
            }
            finally
            {
                ClearPending();
            }
        }

        internal void UndoLast(string? previewToken = null)
        {
            // Der Dienst bearbeitet genau eine Anfrage zugleich. Jede neue
            // Ersetzung verbraucht die Vorbereitung und damit auch deren Token.
            var pending = previewToken is null ? null : _pending;
            if (previewToken != null && pending?.Token != previewToken)
                throw new ClipException(1, "Diese Vorschau ist nicht mehr gültig.");
            if (_undo is not { } undo)
                throw new ClipException(1, "Es gibt keine gültige Ersetzung zum Rückgängigmachen.");
            try
            {
                ClipboardNative.Write(window, undo.Stamp, undo.Entries, () =>
                    Stopwatch.GetElapsedTime(undo.Created) < Lifetime && (pending is null || IsActive(pending)));
                _undo = null;
                ClearPending();
            }
            catch (ClipboardWriteException error)
            {
                if (error.Stamp is { } stamp)
                    _undo = undo with { Stamp = stamp };
                throw new ClipException(1, error.Message);
            }
        }

        internal void Cancel(string token)
        {
            if (_pending?.Token == token)
                ClearPending();
        }

        internal (bool Valid, bool Undo) Status(string token)
        {
            bool valid = _pending?.Token == token;
            return (valid, valid && _undo is not null);
        }

        private void ClearPending()
        {
            _pending?.Process.Dispose();
            _pending = null;
        }

        public void Dispose() => ClearPending();
    }

    private sealed record Pending(string Token, ClipboardStamp Stamp, ClipboardEntry[]? Snapshot, long Created, SafeWaitHandle Process);
    private sealed record Saved(ClipboardStamp Stamp, ClipboardEntry[] Entries, long Created);

    [DllImport("kernel32.dll")] private static extern bool GetNamedPipeClientSessionId(SafePipeHandle pipe, out uint session);
    [DllImport("kernel32.dll")] private static extern bool GetNamedPipeServerSessionId(SafePipeHandle pipe, out uint session);
    [DllImport("kernel32.dll")] private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint pid);
    [DllImport("kernel32.dll")] private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint pid);
    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, uint flags, StringBuilder path, ref int size);
    [DllImport("kernel32.dll", EntryPoint = "OpenProcess")]
    private static extern SafeProcessHandle OpenProcessForQuery(uint access, bool inheritHandle, uint pid);
    [DllImport("kernel32.dll")] private static extern SafeWaitHandle OpenProcess(uint access, bool inheritHandle, uint pid);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(SafeWaitHandle handle, uint timeout);
    [DllImport("advapi32.dll")]
    private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);
}
