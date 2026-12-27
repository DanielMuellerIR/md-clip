# Nur in einer isolierten Windows-Testsitzung ausführen:
# powershell.exe -NoProfile -STA -File tests\windows\clipboard.ps1 -Cli .\md-clip.exe -Isolated
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$Cli,
    [switch]$Isolated,
    [switch]$Gui,
    [switch]$HelperFailure,
    [switch]$ExpiryOnly
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (-not $Isolated) {
    throw 'Dieser Test überschreibt die Zwischenablage. -Isolated nur in einer isolierten Windows-Testsitzung setzen.'
}
if ([Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT -or
    [Threading.Thread]::CurrentThread.GetApartmentState() -ne [Threading.ApartmentState]::STA) {
    throw 'Windows PowerShell mit -STA ist erforderlich.'
}
$CliPath = (Resolve-Path -LiteralPath $Cli).Path
if (-not (Test-Path -LiteralPath $CliPath -PathType Leaf)) {
    throw "CLI-Datei fehlt: $CliPath"
}

if (-not ('MdClipTestClipboard' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.ExceptionServices;
using System.Threading;

public sealed class MdClipTestClipboard : IDisposable
{
    private readonly Thread owner;
    private IntPtr window;
    private uint threadId;

    public MdClipTestClipboard()
    {
        // Windows benachrichtigt den bisherigen Eigentümer beim Leeren synchron.
        // Der Fensterthread verarbeitet das auch während PowerShell auf die CLI wartet.
        Exception creationError = null;
        using (var started = new ManualResetEvent(false))
        {
            owner = new Thread(delegate()
            {
                threadId = GetCurrentThreadId();
                window = CreateWindowExW(0, "STATIC", "", 0, 0, 0, 0, 0,
                                          IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                if (window == IntPtr.Zero) creationError = Error("CreateWindowExW");
                started.Set();
                if (creationError != null) return;
                try
                {
                    Message message;
                    while (GetMessageW(out message, IntPtr.Zero, 0, 0) > 0)
                        DispatchMessageW(ref message);
                }
                finally { DestroyWindow(window); }
            });
            owner.IsBackground = true;
            owner.SetApartmentState(ApartmentState.STA);
            owner.Start();
            started.WaitOne();
        }
        if (creationError != null) ExceptionDispatchInfo.Capture(creationError).Throw();
    }

    public static uint Register(string name)
    {
        uint format = RegisterClipboardFormatW(name);
        if (format == 0) throw Error("RegisterClipboardFormatW");
        return format;
    }

    public static uint Sequence { get { return GetClipboardSequenceNumber(); } }
    public static int FormatCount { get { return CountClipboardFormats(); } }

    public void Put(IDictionary formats)
    {
        Open(window);
        try
        {
            if (!EmptyClipboard()) throw Error("EmptyClipboard");
            foreach (DictionaryEntry item in formats)
                PutData((uint)item.Key, (byte[])item.Value);
        }
        finally { CloseClipboard(); }
    }

    public byte[] Read(uint format)
    {
        Open(IntPtr.Zero);
        try
        {
            if (!IsClipboardFormatAvailable(format)) return null;
            IntPtr memory = GetClipboardData(format);
            if (memory == IntPtr.Zero) throw Error("GetClipboardData");
            int size = checked((int)GlobalSize(memory).ToUInt64());
            IntPtr address = GlobalLock(memory);
            if (address == IntPtr.Zero) throw Error("GlobalLock");
            try
            {
                var bytes = new byte[size];
                Marshal.Copy(address, bytes, 0, size);
                return bytes;
            }
            finally { GlobalUnlock(memory); }
        }
        finally { CloseClipboard(); }
    }

    public bool Has(uint format)
    {
        return IsClipboardFormatAvailable(format);
    }

    public void ClearIfCurrent(uint sequence)
    {
        Open(window);
        try
        {
            if (Sequence == sequence && !EmptyClipboard()) throw Error("EmptyClipboard");
        }
        finally { CloseClipboard(); }
    }

    public void Dispose()
    {
        if (!PostThreadMessageW(threadId, 0x0012, UIntPtr.Zero, IntPtr.Zero))
            throw Error("PostThreadMessageW");
        if (!owner.Join(5000)) throw new TimeoutException("Testfenster wurde nicht beendet.");
    }

    private static void PutData(uint format, byte[] bytes)
    {
        // Beweglicher, nullinitialisierter Speicher geht bei Erfolg an Windows über.
        IntPtr memory = GlobalAlloc(0x42, new UIntPtr((uint)bytes.Length));
        if (memory == IntPtr.Zero) throw Error("GlobalAlloc");
        try
        {
            IntPtr address = GlobalLock(memory);
            if (address == IntPtr.Zero) throw Error("GlobalLock");
            try { Marshal.Copy(bytes, 0, address, bytes.Length); }
            finally { GlobalUnlock(memory); }
            if (SetClipboardData(format, memory) == IntPtr.Zero) throw Error("SetClipboardData");
            memory = IntPtr.Zero;
        }
        finally { if (memory != IntPtr.Zero) GlobalFree(memory); }
    }

    private static void Open(IntPtr owner)
    {
        for (int attempt = 0; attempt < 50; attempt++)
        {
            if (OpenClipboard(owner)) return;
            Thread.Sleep(20);
        }
        throw Error("OpenClipboard");
    }

    private static Exception Error(string operation)
    {
        return new Win32Exception(Marshal.GetLastWin32Error(), operation);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(uint exStyle, string className, string title,
        uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu,
        IntPtr instance, IntPtr parameter);

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public IntPtr Window;
        public uint Id;
        public UIntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public int X, Y;
        public uint Reserved;
    }

    [DllImport("user32.dll")] private static extern int GetMessageW(out Message message, IntPtr window, uint min, uint max);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessageW(ref Message message);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostThreadMessageW(uint thread, uint message, UIntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr handle);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] private static extern int CountClipboardFormats();
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetClipboardData(uint format, IntPtr memory);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern uint RegisterClipboardFormatW(string name);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalAlloc(uint flags, UIntPtr size);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("kernel32.dll")] private static extern UIntPtr GlobalSize(IntPtr memory);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalFree(IntPtr memory);
}
'@
}

$Utf8 = [Text.UTF8Encoding]::new($false)
$Unicode = [Text.Encoding]::Unicode
$TextFormat = [uint32]13
$HtmlFormat = [MdClipTestClipboard]::Register('HTML Format')
$RtfFormat = [MdClipTestClipboard]::Register('Rich Text Format')
$BinaryFormat = [MdClipTestClipboard]::Register('md-clip isolated clipboard test binary')
$UniqueText = 'md-clip Windows-Clipboard-Test 7f5a: äö😀'
$OriginalText = "$UniqueText – Original"
$ConvertedText = "$UniqueText – Markdown"
$Fragment = '<p><strong>März 😀</strong></p>'
$RtfBytes = [Text.Encoding]::ASCII.GetBytes(('{\rtf1\ansi RTF \b fett\b0}' + [char]0))
$BinaryBytes = [byte[]](0, 255, 13, 10, 128, 42, 0)
$LastTestSequence = $null

function New-HtmlBytes {
    param([string]$Content)
    $prefix = "<html><body>ä<!--StartFragment-->"
    $suffix = '<!--EndFragment--></body></html>'
    $layout = "Version:1.0`r`nStartHTML:{0:D10}`r`nEndHTML:{1:D10}`r`nStartFragment:{2:D10}`r`nEndFragment:{3:D10}`r`n"
    $startHtml = $Utf8.GetByteCount(($layout -f 0, 0, 0, 0))
    $startFragment = $startHtml + $Utf8.GetByteCount($prefix)
    $endFragment = $startFragment + $Utf8.GetByteCount($Content)
    $endHtml = $endFragment + $Utf8.GetByteCount($suffix)
    $header = $layout -f $startHtml, $endHtml, $startFragment, $endFragment
    return ,($Utf8.GetBytes($header + $prefix + $Content + $suffix + [char]0))
}
$HtmlBytes = New-HtmlBytes $Fragment

function Assert-Bytes {
    param([byte[]]$Actual, [byte[]]$Expected, [string]$Label)
    if ($null -eq $Actual -or $Actual.Length -lt $Expected.Length) {
        throw "$Label fehlt oder ist zu kurz."
    }
    for ($i = 0; $i -lt $Expected.Length; $i++) {
        if ($Actual[$i] -ne $Expected[$i]) { throw "$Label weicht bei Byte $i ab." }
    }
    # GlobalAlloc darf den Block aufrunden.
    for ($i = $Expected.Length; $i -lt $Actual.Length; $i++) {
        if ($Actual[$i] -ne 0) { throw "$Label enthält unerwartete weitere Bytes." }
    }
}

function Assert-Text {
    param([string]$Expected)
    Assert-Bytes ($Clipboard.Read($TextFormat)) ($Unicode.GetBytes($Expected + [char]0)) 'CF_UNICODETEXT'
}
function Assert-OriginalFormats {
    Assert-Text $OriginalText
    Assert-Bytes ($Clipboard.Read($HtmlFormat)) $HtmlBytes 'CF_HTML'
    Assert-Bytes ($Clipboard.Read($RtfFormat)) $RtfBytes 'RTF'
    Assert-Bytes ($Clipboard.Read($BinaryFormat)) $BinaryBytes 'Binärformat'
}
function Assert-RichFormatsGone {
    foreach ($format in @($HtmlFormat, $RtfFormat, $BinaryFormat)) {
        if ($Clipboard.Has($format)) { throw "Rich-Format $format blieb nach --replace erhalten." }
    }
}
function Assert-Sequence {
    param([uint32]$Expected)
    if ([MdClipTestClipboard]::Sequence -ne $Expected) {
        throw 'Die Clipboard-Generation hat sich unerwartet geändert.'
    }
}

function Publish-Original {
    param([switch]$Oversize)
    $formats = [ordered]@{}
    # Indizes eines OrderedDictionary sind positionsbasiert. Add bewahrt die Format-ID als Schlüssel.
    $formats.Add($TextFormat, $Unicode.GetBytes($OriginalText + [char]0))
    $formats.Add($HtmlFormat, $HtmlBytes)
    $formats.Add($RtfFormat, $RtfBytes)
    $formats.Add($BinaryFormat, $BinaryBytes)
    if ($Oversize) {
        for ($i = 0; $i -lt 129; $i++) {
            $format = [MdClipTestClipboard]::Register(('md-clip isolated overflow {0:D3}' -f $i))
            $formats.Add($format, [byte[]](23, 45, 67, 89))
        }
    }
    $Clipboard.Put($formats)
    $script:LastTestSequence = [MdClipTestClipboard]::Sequence
}

function Invoke-Cli {
    param(
        [string[]]$Arguments,
        [int]$ExitCode = 0,
        [string]$InputText = '',
        [switch]$ReadOutput
    )
    $info = New-Object Diagnostics.ProcessStartInfo
    $info.FileName = $CliPath
    # Nur feste, leerzeichenfreie Optionen und Werte kommen in Arguments.
    $info.Arguments = $Arguments -join ' '
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardInput = $true
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.StandardOutputEncoding = $Utf8
    $info.StandardErrorEncoding = $Utf8
    $process = [Diagnostics.Process]::Start($info)
    try {
        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        $bytes = $Utf8.GetBytes($InputText)
        try {
            $process.StandardInput.BaseStream.Write($bytes, 0, $bytes.Length)
            $process.StandardInput.Close()
        }
        catch [IO.IOException] {
            # Safe darf vor dem Lesen von stdin abbrechen. Der Exitcode entscheidet.
            if ($ExitCode -eq 0) { throw }
        }
        if (-not $process.WaitForExit(30000)) {
            $process.Kill()
            throw "Zeitlimit für $($info.Arguments)."
        }
        if (-not [Threading.Tasks.Task]::WaitAll(
            [Threading.Tasks.Task[]]@($stdoutTask, $stderrTask), 5000)) {
            throw "Die CLI-Ausgabekanäle bleiben offen: $($info.Arguments)."
        }
        $stdout = $stdoutTask.GetAwaiter().GetResult()
        $stderr = $stderrTask.GetAwaiter().GetResult()
        if ($process.ExitCode -ne $ExitCode) {
            throw "$($info.Arguments): Exit $($process.ExitCode) statt $ExitCode. $stderr"
        }
        if ($ReadOutput) { return $stdout }
        if ($stdout.Length -ne 0) { throw "$($info.Arguments): Unerwartete Ausgabe auf stdout." }
    }
    finally {
        if (-not $process.HasExited) { $process.Kill() }
        $process.Dispose()
    }
}

function Initialize-UiAutomation {
    if ('MdClipTestUi' -as [type]) { return }
    Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, WindowsBase
    $references = @(
        [Diagnostics.Process].Assembly.Location
        [System.Windows.Automation.AutomationElement].Assembly.Location
        [System.Windows.Automation.AutomationIdentifier].Assembly.Location
        [System.Windows.Rect].Assembly.Location
    )
    Add-Type -ReferencedAssemblies $references -TypeDefinition @'
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;

public static class MdClipTestUi
{
    public static bool Act(Process process, string windowId, string target,
                           string action, string expected)
    {
        var job = Task.Run(() => ActCore(process, windowId, target, action, expected));
        // Auch ein hängender UIA-Provider darf das Zeitlimit nicht umgehen.
        if (!((IAsyncResult)job).AsyncWaitHandle.WaitOne(18000))
            throw new TimeoutException("UI Automation antwortet nicht: " + windowId + "/" + target);
        return job.GetAwaiter().GetResult();
    }

    private static bool ActCore(Process process, string windowId, string target,
                                string action, string expected)
    {
        int pid = process.Id;
        var elapsed = Stopwatch.StartNew();
        var pidCondition = new PropertyCondition(AutomationElement.ProcessIdProperty, pid);
        var windowCondition = new AndCondition(pidCondition,
            new PropertyCondition(AutomationElement.AutomationIdProperty, windowId));
        while (elapsed.ElapsedMilliseconds < 15000)
        {
            if (process.HasExited)
                throw new InvalidOperationException("App beendete sich vor UI-Aktion: " + windowId);
            try
            {
                var window = AutomationElement.RootElement.FindFirst(TreeScope.Children, windowCondition);
                if (window != null)
                {
                    if (action == "contains-label")
                    {
                        var labels = window.FindAll(TreeScope.Descendants, new AndCondition(pidCondition,
                            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text)));
                        foreach (AutomationElement label in labels)
                        {
                            if (label.Current.Name.IndexOf(expected, StringComparison.OrdinalIgnoreCase) >= 0)
                                return true;
                        }
                    }
                    else
                    {
                        var item = window.FindFirst(TreeScope.Descendants, new AndCondition(pidCondition,
                            new PropertyCondition(AutomationElement.AutomationIdProperty, target)));
                        if (item != null && action == "disabled" && !item.Current.IsEnabled)
                            return true;
                        if (item != null && item.Current.IsEnabled && action != "disabled" && !process.HasExited)
                        {
                            if (action == "enabled") return true;
                            if (action == "invoke")
                                ((InvokePattern)item.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                            else if (action == "select")
                                ((SelectionItemPattern)item.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
                            else if (action == "value")
                            {
                                var value = ((ValuePattern)item.GetCurrentPattern(ValuePattern.Pattern)).Current;
                                if (!value.IsReadOnly || value.Value.TrimEnd((char)13, (char)10) != expected)
                                    throw new InvalidOperationException("Vorschauinhalt oder Schreibschutz weicht ab.");
                            }
                            else
                            {
                                if (SendKey(window, item, pid, target, action == "escape" ? 0x1B : 0x0D))
                                    return true;
                                if (elapsed.ElapsedMilliseconds > 4500) return false;
                                Thread.Sleep(100);
                                continue;
                            }
                            return true;
                        }
                    }
                }
            }
            catch (ElementNotAvailableException) { }
            catch (ElementNotEnabledException) { }
            Thread.Sleep(75);
        }
        throw new TimeoutException("UI-Aktion nicht möglich: " + windowId + "/" + target + " (" + action + ").");
    }

    private static bool SendKey(AutomationElement window, AutomationElement focus,
                                int pid, string target, int key)
    {
        var handle = new IntPtr(window.Current.NativeWindowHandle);
        uint owner;
        GetWindowThreadProcessId(handle, out owner);
        if (owner != pid || GetForegroundWindow() != handle)
            return false;
        try { focus.SetFocus(); }
        catch (InvalidOperationException) { return false; }
        var focused = AutomationElement.FocusedElement;
        if (focused == null || focused.Current.ProcessId != pid ||
            focused.Current.AutomationId != target || GetForegroundWindow() != handle)
            return false;

        // Tasten nur an das zuvor geprüfte Fenster senden, nie global.
        int pressed = 1 | (int)(MapVirtualKeyW((uint)key, 0) << 16);
        int released = pressed | unchecked((int)0xc0000000);
        if (!PostMessageW(handle, 0x0100, new IntPtr(key), new IntPtr(pressed)) ||
            !PostMessageW(handle, 0x0101, new IntPtr(key), new IntPtr(released)))
            throw new InvalidOperationException("Die Taste konnte nicht an die Test-App gesendet werden.");
        return true;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr handle, out uint pid);
    [DllImport("user32.dll")] private static extern uint MapVirtualKeyW(uint code, uint kind);
    [DllImport("user32.dll")] private static extern bool PostMessageW(IntPtr handle, uint message, IntPtr key, IntPtr flags);
}
'@
}

function Invoke-TestApp {
    param([string]$Argument, [int]$ExitCode, [scriptblock]$Interact, [string]$Language = 'de')
    $info = [Diagnostics.ProcessStartInfo]::new($AppPath, $Argument)
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.EnvironmentVariables['MD_CLIP_LANGUAGE'] = $Language
    $app = [Diagnostics.Process]::Start($info)
    try {
        & $Interact $app
        if (-not $app.WaitForExit(15000)) { throw "$Argument blieb nach der UI-Aktion offen." }
        if ($app.ExitCode -ne $ExitCode) { throw "$Argument lieferte Exit $($app.ExitCode) statt $ExitCode." }
    }
    finally {
        try {
            if (-not $app.HasExited) {
                $app.Kill()
                if (-not $app.WaitForExit(5000)) { throw "Eigener App-Prozess blieb aktiv: $($app.Id)" }
            }
        }
        finally { $app.Dispose() }
    }
}

function Assert-Mode {
    param([string]$Expected)
    $actual = Invoke-Cli -Arguments @('--get-undo-mode') -ReadOutput
    if ($actual.Trim() -cne $Expected) {
        throw "Undo-Modus: $($actual.Trim()) statt $Expected."
    }
}

function Test-CliWindow {
    foreach ($scenario in 'cancel','recopy','parent','accept') {
        Publish-Original
        $start = [Diagnostics.ProcessStartInfo]::new($CliPath, '--replace --preview-window --quiet')
        $start.UseShellExecute = $false
        $start.CreateNoWindow = $true
        $parent = [Diagnostics.Process]::Start($start)
        $child = $null
        try {
            $timer = [Diagnostics.Stopwatch]::StartNew()
            do {
                if ($parent.HasExited) { throw "Unerwartetes CLI-Ende vor der Vorschau: $($parent.ExitCode)" }
                $found = Get-CimInstance Win32_Process -Filter "ParentProcessId=$($parent.Id) AND Name='md-clip-app.exe'" |
                    Where-Object { $_.ExecutablePath -eq $AppPath -and $_.CommandLine -like '*--internal-preview*' }
                if ($found) { $child = [Diagnostics.Process]::GetProcessById($found.ProcessId); break }
                Start-Sleep -Milliseconds 150
            } while ($timer.Elapsed.TotalSeconds -lt 15)
            if ($null -eq $child) { throw 'CLI-Vorschaufenster fehlt.' }
            [void][MdClipTestUi]::Act($child, $previewWindow, $previewContent, 'value', $expectedMarkdown)
            [void][MdClipTestUi]::Act($child, $previewWindow, $previewAccept, 'enabled', '')
            Assert-Sequence $script:LastTestSequence
            if ($scenario -eq 'parent') {
                $parent.Kill()
                if (-not $child.WaitForExit(6000)) { throw 'Verwaiste Vorschau nach CLI-Ende.' }
            } else {
                if ($scenario -eq 'recopy') {
                    Invoke-Cli -Arguments @('--replace','--quiet') -ExitCode 1
                    Assert-Sequence $script:LastTestSequence
                    Publish-Original
                    [void][MdClipTestUi]::Act($child, $previewWindow, $previewAccept, 'disabled', '')
                }
                $button = if ($scenario -eq 'accept') { $previewAccept } else { $previewCancel }
                [void][MdClipTestUi]::Act($child, $previewWindow, $button, 'invoke', '')
                $expectedExit = if ($scenario -eq 'accept') { 0 } else { 4 }
                if (-not $parent.WaitForExit(15000) -or $parent.ExitCode -ne $expectedExit) {
                    throw "Falsches CLI-Ergebnis für $scenario."
                }
            }
            if ($scenario -eq 'accept') {
                $script:LastTestSequence = [MdClipTestClipboard]::Sequence
                Assert-Text $expectedMarkdown
                Invoke-Cli -Arguments @('--undo','--quiet')
                $script:LastTestSequence = [MdClipTestClipboard]::Sequence
                Invoke-Cli -Arguments @('--undo','--quiet') -ExitCode 1
            }
            Assert-Sequence $script:LastTestSequence
            Assert-OriginalFormats
        } finally {
            foreach ($process in $parent, $child) {
                if ($null -ne $process) {
                    if (-not $process.HasExited) { $process.Kill() }
                    $process.Dispose()
                }
            }
        }
    }
    Write-Host 'OK: CLI-Fenster, parallele Vorbereitung, Neukopie, Elternende und einmalige Übernahme.'
}

function Test-Gui {
    $AppPath = Join-Path (Split-Path -Parent $CliPath) 'md-clip-app.exe'
    if (-not (Test-Path -LiteralPath $AppPath -PathType Leaf)) { throw "App fehlt: $AppPath" }
    Initialize-UiAutomation

    $preferenceDirectory = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'md-clip'
    $modeFile = Join-Path $preferenceDirectory 'undo-mode'
    $hadDirectory = [IO.Directory]::Exists($preferenceDirectory)
    $hadModeFile = [IO.File]::Exists($modeFile)
    $modeBytes = $null
    if ($hadModeFile) { $modeBytes = [IO.File]::ReadAllBytes($modeFile) }
    $originalMode = (Invoke-Cli -Arguments @('--get-undo-mode') -ReadOutput).Trim()
    $previewWindow = 'md-clip-preview'
    $previewContent = 'md-clip-preview-content'
    $previewAccept = 'md-clip-preview-accept'
    $previewCancel = 'md-clip-preview-cancel'
    $replacementWindow = 'md-clip-replace-confirmation'
    $expectedMarkdown = '**März 😀**'
    try {
        foreach ($language in 'de', 'en') {
            $warning = if ($language -eq 'de') {
                'Der aktuelle Inhalt der Zwischenablage kann beim Ersetzen verloren gehen'
            } else {
                'You may lose the current clipboard contents'
            }
            Invoke-TestApp -Language $language -Argument '--settings' -ExitCode 0 -Interact {
                param($app)
                [void][MdClipTestUi]::Act($app, 'md-clip-settings', 'md-clip-mode-ask', 'select', '')
                [void][MdClipTestUi]::Act($app, 'md-clip-settings', 'md-clip-settings-save', 'invoke', '')
            }
            Assert-Mode 'ask'

            # Die App-Vorschau erreicht dieselbe Rückfrage wie --convert, ohne die geplante Update-Suche.
            foreach ($decision in @('cancel', 'once', 'always')) {
                Publish-Original -Oversize
                $expectedExit = if ($decision -eq 'cancel') { 4 } else { 0 }
                Invoke-TestApp -Language $language -Argument '--preview' -ExitCode $expectedExit -Interact {
                    param($app)
                    [void][MdClipTestUi]::Act($app, $previewWindow, $previewAccept, 'invoke', '')
                    [void][MdClipTestUi]::Act($app, $replacementWindow, '', 'contains-label', $warning)
                    Assert-Sequence $script:LastTestSequence
                    Assert-OriginalFormats
                    [void][MdClipTestUi]::Act($app, $replacementWindow, "md-clip-replace-$decision", 'invoke', '')
                }
                if ($decision -eq 'cancel') {
                    Assert-Sequence $script:LastTestSequence
                    Assert-OriginalFormats
                }
                else {
                    $script:LastTestSequence = [MdClipTestClipboard]::Sequence
                    Assert-Text $expectedMarkdown
                    Assert-RichFormatsGone
                }
                Invoke-Cli -Arguments @('--undo', '--quiet') -ExitCode 1
                if ($decision -eq 'always') { Assert-Mode 'always' } else { Assert-Mode 'ask' }
            }
        }
        Write-Host 'OK: GUI-Einstellung ask und Rückfrage mit Abbrechen, Einmal ja und Immer ja.'

        foreach ($action in @('escape', 'return')) {
            Publish-Original
            $expectedExit = if ($action -eq 'escape') { 4 } else { 0 }
            $button = if ($action -eq 'escape') { $previewCancel } else { $previewAccept }
            Invoke-TestApp -Argument '--preview' -ExitCode $expectedExit -Interact {
                param($app)
                [void][MdClipTestUi]::Act($app, $previewWindow, $previewContent, 'value', $expectedMarkdown)
                Assert-Sequence $script:LastTestSequence
                Assert-OriginalFormats
                if ([MdClipTestUi]::Act($app, $previewWindow, $button, $action, '')) {
                    Write-Host "Geprüft: Fokus und $action im eigenen Vorschaufenster."
                }
                else {
                    Write-Host "Kein sicherer Tastaturfokus für $action; Schaltfläche per UI Automation geprüft."
                    [void][MdClipTestUi]::Act($app, $previewWindow, $button, 'invoke', '')
                }
            }
            if ($action -eq 'escape') {
                Assert-Sequence $script:LastTestSequence
                Assert-OriginalFormats
                Invoke-Cli -Arguments @('--undo', '--quiet') -ExitCode 1
            }
            else {
                $script:LastTestSequence = [MdClipTestClipboard]::Sequence
                Assert-Text $expectedMarkdown
                Assert-RichFormatsGone
                Invoke-Cli -Arguments @('--undo', '--quiet')
                $script:LastTestSequence = [MdClipTestClipboard]::Sequence
                Assert-OriginalFormats
                Invoke-Cli -Arguments @('--undo', '--quiet') -ExitCode 1
            }
        }
        Write-Host 'OK: Vorschau abbrechen und übernehmen, Clipboard-Bytes und einmaliges Undo.'
        Test-CliWindow
        Publish-Original
        Invoke-TestApp -Argument '' -ExitCode 0 -Interact { param($app) }
        $script:LastTestSequence = [MdClipTestClipboard]::Sequence
        Assert-Text $expectedMarkdown
        Assert-RichFormatsGone
        Invoke-Cli -Arguments @('--undo','--quiet')
        $script:LastTestSequence = [MdClipTestClipboard]::Sequence
        Assert-OriginalFormats
        Write-Host 'OK: Normalstart konvertiert ohne Vorschau und beendet sich.'
    }
    finally {
        if ($hadModeFile) { [IO.File]::WriteAllBytes($modeFile, $modeBytes) }
        else { [IO.File]::Delete($modeFile) }
        if (-not $hadDirectory -and [IO.Directory]::Exists($preferenceDirectory) -and
            [IO.Directory]::GetFileSystemEntries($preferenceDirectory).Length -eq 0) {
            [IO.Directory]::Delete($preferenceDirectory)
        }
        Assert-Mode $originalMode
    }
}

$Clipboard = [MdClipTestClipboard]::new()
try {
    Publish-Original
    Assert-OriginalFormats
    if ($ExpiryOnly) {
        Invoke-Cli -Arguments @('--stdin', '--plain', '--replace', '--undo-mode', 'safe', '--quiet') -InputText $ConvertedText
        $LastTestSequence = [MdClipTestClipboard]::Sequence
        Assert-Text $ConvertedText
        $watch = [Diagnostics.Stopwatch]::StartNew()
        while ($watch.Elapsed.TotalSeconds -lt 602) {
            Start-Sleep -Seconds 2
            Assert-Sequence $LastTestSequence
        }
        Invoke-Cli -Arguments @('--undo', '--quiet') -ExitCode 1
        Assert-Sequence $LastTestSequence
        Assert-Text $ConvertedText
        Write-Host 'OK: Zehn-Minuten-Frist abgelaufen, Ersetzung unverändert.'
        return
    }
    Invoke-Cli -Arguments @('--stdin','--plain','--replace','--quiet') -ExitCode 1
    Invoke-Cli -Arguments @('--stdin','--from','rtf','--replace','--quiet') -InputText 'kein RTF' -ExitCode 3
    Invoke-Cli -Arguments @('--stdin','--plain','--replace','--preview','--quiet') -InputText 'Test' -ExitCode 2
    Assert-Sequence $LastTestSequence
    Assert-OriginalFormats
    Write-Host 'OK: Leere und fehlerhafte Eingaben und eine Terminalvorschau ohne Terminal ändern nichts.'
    $rtf = Invoke-Cli -Arguments @('--from', 'rtf', '--quiet') -ReadOutput
    if ($rtf.TrimEnd([char[]]"`r`n") -cne 'RTF **fett**') {
        throw 'Der echte RTF-Clipboard-Pfad hat Formatierung oder Nutztext verloren.'
    }
    Invoke-Cli -Arguments @('--from', 'html', '--replace', '--undo-mode', 'safe', '--quiet')
    $LastTestSequence = [MdClipTestClipboard]::Sequence
    $markdown = $Unicode.GetString($Clipboard.Read($TextFormat)).Split([char]0)[0]
    if ($markdown.TrimEnd([char[]]"`r`n") -cne '**März 😀**') {
        throw 'Der CF_HTML-Fragmentpfad hat Formatierung oder UTF-8-Text verloren.'
    }
    Assert-RichFormatsGone
    Invoke-Cli -Arguments @('--undo', '--quiet')
    $LastTestSequence = [MdClipTestClipboard]::Sequence
    Assert-OriginalFormats
    Invoke-Cli -Arguments @('--undo', '--quiet') -ExitCode 1
    Assert-Sequence $LastTestSequence
    Assert-OriginalFormats
    Write-Host 'OK: HTML, RTF, Unicode und Binärdaten; Undo genau einmal.'

    $invalid = [ordered]@{}
    $invalid.Add($HtmlFormat, $Utf8.GetBytes("StartHTML:-1`r`nStartFragment:999`r`nkein HTML"))
    $invalid.Add($TextFormat, $Unicode.GetBytes($OriginalText + [char]0))
    $Clipboard.Put($invalid)
    $LastTestSequence = [MdClipTestClipboard]::Sequence
    Invoke-Cli -Arguments @('--strict','--replace','--quiet') -ExitCode 3
    Assert-Sequence $LastTestSequence
    Assert-Text $OriginalText

    # Die Quellformate passen einzeln, die Sicherung insgesamt aber nicht.
    $word = [ordered]@{}
    $wordHtml = [byte[]]::new(40MB)
    $wordRtf = [byte[]]::new(30MB)
    (New-HtmlBytes '<!-- microsoft-com:office --><p>HTML</p>').CopyTo($wordHtml, 0)
    $RtfBytes.CopyTo($wordRtf, 0)
    $word.Add($HtmlFormat, $wordHtml)
    $word.Add($RtfFormat, $wordRtf)
    $Clipboard.Put($word)
    $LastTestSequence = [MdClipTestClipboard]::Sequence
    $chosen = Invoke-Cli -Arguments @('--quiet') -ReadOutput
    if ($chosen.Trim() -cne 'RTF **fett**') { throw 'Große Word-Kopie verwendet nicht RTF.' }
    Invoke-Cli -Arguments @('--replace','--undo-mode','safe','--quiet') -ExitCode 1
    Assert-Sequence $LastTestSequence
    Publish-Original

    $plain = @('--stdin', '--plain', '--replace', '--undo-mode')
    Invoke-Cli -Arguments ($plain + @('always', '--quiet')) -InputText $ConvertedText
    $LastTestSequence = [MdClipTestClipboard]::Sequence
    Assert-Text $ConvertedText
    Assert-RichFormatsGone

    $copy = [ordered]@{}
    $copy.Add($TextFormat, $Unicode.GetBytes($ConvertedText + [char]0))
    $beforeCopy = $LastTestSequence
    $Clipboard.Put($copy)
    $LastTestSequence = [MdClipTestClipboard]::Sequence
    if ($LastTestSequence -eq $beforeCopy) { throw 'Die Neukopie hat keine neue Generation erzeugt.' }
    Invoke-Cli -Arguments @('--undo', '--quiet') -ExitCode 1
    Assert-Sequence $LastTestSequence
    Assert-Text $ConvertedText
    Write-Host 'OK: stdin-Klartext und verlorenes Undo nach bytegleicher Neukopie.'

    Publish-Original -Oversize
    if ([MdClipTestClipboard]::FormatCount -le 128) {
        throw 'Das Testangebot überschreitet das Sicherungslimit von 128 Formaten nicht.'
    }
    Invoke-Cli -Arguments ($plain + @('safe', '--quiet')) -InputText $ConvertedText -ExitCode 1
    Assert-Sequence $LastTestSequence
    Assert-OriginalFormats
    $modeBefore = Invoke-Cli -Arguments @('--get-undo-mode') -ReadOutput
    Invoke-Cli -Arguments ($plain + @('ask', '--preview', '--quiet')) -InputText ('x' * 34MB) -ExitCode 3
    Assert-Sequence $LastTestSequence
    if ((Invoke-Cli -Arguments @('--get-undo-mode') -ReadOutput) -cne $modeBefore) { throw 'Undo-Modus verändert.' }
    Invoke-Cli -Arguments ($plain + @('ask', '--quiet')) -InputText $ConvertedText -ExitCode 4
    Assert-Sequence $LastTestSequence
    Assert-OriginalFormats
    Invoke-Cli -Arguments ($plain + @('always', '--quiet')) -InputText $ConvertedText
    $LastTestSequence = [MdClipTestClipboard]::Sequence
    Assert-Text $ConvertedText
    Assert-RichFormatsGone
    Invoke-Cli -Arguments @('--undo', '--quiet') -ExitCode 1
    Assert-Sequence $LastTestSequence
    Assert-Text $ConvertedText
    Write-Host 'OK: Über 128 Formate; safe lehnt ab, ask bricht ohne Antwort ab, always ersetzt ohne Undo.'
    $large = [ordered]@{}
    $large.Add($TextFormat, $Unicode.GetBytes($OriginalText + [char]0))
    $large.Add($BinaryFormat, [byte[]]::new(64MB))
    $Clipboard.Put($large)
    $large.Clear()
    $LastTestSequence = [MdClipTestClipboard]::Sequence
    Invoke-Cli -Arguments ($plain + @('safe', '--quiet')) -InputText $ConvertedText -ExitCode 1
    Assert-Sequence $LastTestSequence
    Assert-Text $OriginalText
    if (-not $Clipboard.Has($BinaryFormat)) { throw 'Binärdaten fehlen nach sicherer Ablehnung.' }
    Invoke-Cli -Arguments ($plain + @('always', '--quiet')) -InputText $ConvertedText
    $LastTestSequence = [MdClipTestClipboard]::Sequence
    Assert-Text $ConvertedText
    Invoke-Cli -Arguments @('--undo', '--quiet') -ExitCode 1
    Assert-Sequence $LastTestSequence
    Write-Host 'OK: Über 64 MiB; safe erhält die Kopie, always ersetzt ohne Undo.'
    if ($Gui) { Test-Gui }
    if ($HelperFailure) {
        # Ausschließlich den vom Test verwendeten Helfer in dieser Sitzung beenden.
        Publish-Original
        Invoke-Cli -Arguments @('--replace','--undo-mode','safe','--quiet')
        $LastTestSequence = [MdClipTestClipboard]::Sequence
        $session = [Diagnostics.Process]::GetCurrentProcess().SessionId
        $helpers = @(Get-CimInstance Win32_Process -Filter "Name='md-clip.exe' AND SessionId=$session" |
            Where-Object { $_.ExecutablePath -eq $CliPath -and $_.CommandLine -match ' --internal-clipboard-server$' })
        if ($helpers.Count -ne 1) { throw 'Der Testhelfer ist nicht eindeutig.' }
        $helper = [Diagnostics.Process]::GetProcessById($helpers[0].ProcessId)
        try {
            if ($helper.MainModule.FileName -ne $CliPath) { throw 'Fremder Helfer.' }
            $helper.Kill()
            if (-not $helper.WaitForExit(5000)) { throw 'Testhelfer läuft noch.' }
        } finally { $helper.Dispose() }
        $LastTestSequence = [MdClipTestClipboard]::Sequence
        Invoke-Cli -Arguments @('--undo','--quiet') -ExitCode 1
        Assert-Sequence $LastTestSequence
        Assert-Text '**März 😀**'
        Write-Host 'OK: Nach Helferausfall keine Rücknahme, Markdown bleibt erhalten.'
    }
}
finally {
    try {
        if ($null -ne $LastTestSequence) { $Clipboard.ClearIfCurrent($LastTestSequence) }
    }
    finally {
        $Clipboard.Dispose()
    }
}
