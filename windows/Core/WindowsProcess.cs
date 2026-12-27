using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace MdClip;

// Process.Start lässt zwischen Start und Job-Zuordnung Zeit für weitere
// Prozesse. Windows muss den Job und genau die drei Pipes schon beim Start
// zuweisen, damit ein früher Nachkomme die Zeitgrenze nicht umgehen kann.
internal static class WindowsProcess
{
    private const uint ExtendedStartupInfoPresent = 0x80000, UnicodeEnvironment = 0x400, NoWindow = 0x08000000;
    private const uint UseStdHandles = 0x100;
    private const int HandleList = 0x20002, JobList = 0x2000D;

    internal static bool StartDetached(string path, string argument)
    {
        var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>() };
        var command = new StringBuilder().Append('"').Append(path).Append('"');
        AppendArgument(command, argument);
        if (!CreateProcessW(path, command, 0, 0, false, NoWindow, 0, AppContext.BaseDirectory, ref startup, out var process))
            return false;
        using var thread = new SafeFileHandle(process.Thread, true);
        using var child = new SafeProcessHandle(process.Process, true);
        return true;
    }

    internal static SafeProcessHandle StartInJob(ProcessStartInfo info, SafeFileHandle job,
        AnonymousPipeServerStream input, AnonymousPipeServerStream output, AnonymousPipeServerStream error)
    {
        var command = new StringBuilder().Append('"').Append(info.FileName).Append('"');
        foreach (var argument in info.ArgumentList)
            AppendArgument(command, argument);
        var environment = new StringBuilder();
        foreach (var pair in info.Environment.OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase))
            environment.Append(pair.Key).Append('=').Append(pair.Value).Append('\0');
        environment.Append('\0');

        var startup = new StartupInfoEx
        {
            Info = new StartupInfo
            {
                Size = Marshal.SizeOf<StartupInfoEx>(), Flags = UseStdHandles,
                Input = input.ClientSafePipeHandle.DangerousGetHandle(),
                Output = output.ClientSafePipeHandle.DangerousGetHandle(),
                Error = error.ClientSafePipeHandle.DangerousGetHandle(),
            },
        };
        nuint size = 0;
        InitializeProcThreadAttributeList(0, 2, 0, ref size);
        if (size == 0) throw new Win32Exception();
        // Die Attributliste verweist bis DeleteProcThreadAttributeList auf die
        // vier Handles im selben Speicherblock.
        nint block = Marshal.AllocHGlobal(checked((nint)size + 4 * IntPtr.Size));
        try
        {
            if (!InitializeProcThreadAttributeList(block, 2, 0, ref size))
                throw new Win32Exception();
            startup.Attributes = block;
            nint handles = block + (nint)size;
            Marshal.Copy(new[] { startup.Info.Input, startup.Info.Output, startup.Info.Error, job.DangerousGetHandle() },
                0, handles, 4);
            if (!UpdateProcThreadAttribute(block, 0, HandleList, handles, 3 * IntPtr.Size, 0, 0) ||
                !UpdateProcThreadAttribute(block, 0, JobList, handles + 3 * IntPtr.Size, IntPtr.Size, 0, 0) ||
                !CreateProcessW(info.FileName, command, 0, 0, true,
                    ExtendedStartupInfoPresent | UnicodeEnvironment | NoWindow, environment.ToString(),
                    info.WorkingDirectory, ref startup, out var process))
                throw new Win32Exception();
            using var thread = new SafeFileHandle(process.Thread, true);
            return new SafeProcessHandle(process.Process, true);
        }
        finally
        {
            if (startup.Attributes != 0) DeleteProcThreadAttributeList(block);
            Marshal.FreeHGlobal(block);
            input.DisposeLocalCopyOfClientHandle();
            output.DisposeLocalCopyOfClientHandle();
            error.DisposeLocalCopyOfClientHandle();
            GC.KeepAlive(job);
        }
    }

    private static void AppendArgument(StringBuilder command, string argument)
    {
        // Windows-CRT: Backslashes vor einem Anführungszeichen verdoppeln.
        command.Append(" \"");
        int slashes = 0;
        foreach (char c in argument)
        {
            if (c == '\\') { slashes++; continue; }
            command.Append('\\', c == '"' ? 2 * slashes + 1 : slashes).Append(c);
            slashes = 0;
        }
        command.Append('\\', 2 * slashes).Append('"');
    }

    internal static uint Wait(SafeProcessHandle process)
    {
        if (WaitForSingleObject(process, uint.MaxValue) != 0 || !GetExitCodeProcess(process, out uint code))
            throw new ClipException(3, UiText.Pick("Prozessstatus des Konvertierungswerkzeugs nicht verfügbar.",
                "Could not read the conversion tool’s exit status."));
        return code;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public int Size;
        public nint Reserved, Desktop, Title;
        public uint X, Y, Width, Height, Columns, Rows, Attributes, Flags;
        public ushort ShowWindow, ReservedSize;
        public nint ReservedBytes, Input, Output, Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        public nint Process, Thread;
        public uint ProcessId, ThreadId;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool CreateProcessW(string application, StringBuilder command, nint processAttributes,
        nint threadAttributes, bool inheritHandles, uint flags, nint environment, string directory,
        ref StartupInfo startup, out ProcessInfo process);

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfoEx
    {
        public StartupInfo Info;
        public nint Attributes;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(nint list, int count, int flags, ref nuint size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(nint list, uint flags, nint attribute, nint value,
        nint size, nint previous, nint result);
    [DllImport("kernel32.dll")]
    private static extern void DeleteProcThreadAttributeList(nint list);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CreateProcessW(string application, StringBuilder command, nint processAttributes,
        nint threadAttributes, bool inheritHandles, uint flags, string environment, string directory,
        ref StartupInfoEx startup, out ProcessInfo process);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(SafeProcessHandle process, uint milliseconds);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(SafeProcessHandle process, out uint code);
}
