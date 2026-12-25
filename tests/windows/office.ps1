#requires -Version 5.1
<#
.SYNOPSIS
    Prüft echtes Kopieren aus Edge und aus einer vorhandenen Office-Anwendung.
.DESCRIPTION
    In einer interaktiven Windows-Testsitzung ohne andere Clipboard-Nutzer ausführen.
    Die Probe ersetzt die Zwischenablage. Während des Laufs Tastatur und Maus frei lassen.
    Edge läuft in einem temporären Profil. Word oder LibreOffice wird bei verfügbarer
    Installation mit einem synthetischen RTF-Dokument geöffnet. Beim ersten Start
    müssen etwaige Einrichtungsdialoge vor dem Test im jeweiligen Programm erledigt sein.
    Die Browserkopie prüft Konvertierung, Ersetzung und Wiederherstellung der angebotenen
    Text-/Rich-Formate. Die Office-Probe prüft die angebotenen Formate sowie explizite
    und automatische Konvertierung sowie die Ersetzung. Bei aktiven OLE-Formaten
    muss safe die Kopie erhalten und always ausdrücklich ohne Undo ersetzen.
.EXAMPLE
    powershell.exe -STA -File tests\windows\office.ps1 -Isolated -Cli C:\Test\md-clip.exe
#>
param(
    [switch] $Isolated,
    [Parameter(Mandatory = $true)]
    [string] $Cli
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if (-not $Isolated -or -not [Environment]::UserInteractive) {
    throw 'Die Kopierprobe benötigt -Isolated und eine interaktive Windows-Testsitzung.'
}
if ([Threading.Thread]::CurrentThread.GetApartmentState() -ne [Threading.ApartmentState]::STA) {
    throw 'Die Kopierprobe mit powershell.exe -STA starten.'
}

$cliPath = (Resolve-Path -LiteralPath $Cli).ProviderPath
if (-not [IO.File]::Exists($cliPath)) { throw "CLI fehlt: $cliPath" }
Add-Type -AssemblyName System.Windows.Forms
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public static class MdClipOfficeProbe {
    [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint format);
    [DllImport("kernel32.dll")] static extern UIntPtr GlobalSize(IntPtr data);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr data);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr data);
    public static string ReadBytes(uint format) {
        for (int i = 0; !OpenClipboard(IntPtr.Zero); i++) {
            if (i == 50) throw new Exception("Zwischenablage belegt.");
            System.Threading.Thread.Sleep(10);
        }
        try {
            var handle = GetClipboardData(format);
            var ptr = GlobalLock(handle);
            if (ptr == IntPtr.Zero) throw new Exception("Format fehlt: " + format);
            try {
                byte[] data = new byte[checked((int)GlobalSize(handle).ToUInt64())];
                Marshal.Copy(ptr, data, 0, data.Length);
                return Convert.ToBase64String(data);
            } finally { GlobalUnlock(handle); }
        } finally { CloseClipboard(); }
    }
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll")] public static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] public static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern uint RegisterClipboardFormat(string format);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr window, uint message, UIntPtr wparam, IntPtr lparam);
}
'@

$utf8 = New-Object Text.UTF8Encoding($false)
$htmlFormat = [MdClipOfficeProbe]::RegisterClipboardFormat('HTML Format')
$rtfFormat = [MdClipOfficeProbe]::RegisterClipboardFormat('Rich Text Format')
if ($htmlFormat -eq 0 -or $rtfFormat -eq 0) { throw 'Clipboard-Formate sind nicht registrierbar.' }
$script:ownedSequence = $null

function Find-Executable([string[]] $Paths) {
    foreach ($path in $Paths) {
        if ($path -and (Test-Path -LiteralPath $path -PathType Leaf)) { return $path }
    }
}

function Find-ProbeWindow([string] $Title, [string[]] $Executables) {
    foreach ($process in Get-Process -Name @('msedge', 'WINWORD', 'soffice', 'soffice.bin') -ErrorAction SilentlyContinue) {
        if ($process.MainWindowHandle -ne [IntPtr]::Zero -and $process.MainWindowTitle.Contains($Title) -and
                $process.Path -in $Executables) {
            return [pscustomobject] @{ Handle = $process.MainWindowHandle; ProcessId = $process.Id }
        }
    }
}

function Wait-ProbeWindow([string] $Title, [string[]] $Executables) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        $window = Find-ProbeWindow $Title $Executables
        if ($null -ne $window) { return $window }
        Start-Sleep -Milliseconds 150
    } while ($timer.Elapsed.TotalSeconds -lt 25)
    throw "Kein eigenes Testfenster für '$Title' gefunden. Programmstart und Ersteinrichtung prüfen."
}

function Send-ProbeKeys($Window, [string] $Title, [string[]] $Executables, [string] $Keys) {
    $observed = Find-ProbeWindow $Title $Executables
    $ownerId = [uint32] 0
    [void] [MdClipOfficeProbe]::GetWindowThreadProcessId($Window.Handle, [ref] $ownerId)
    if ($null -eq $observed -or $observed.Handle -ne $Window.Handle -or $ownerId -ne $Window.ProcessId -or
            [MdClipOfficeProbe]::GetForegroundWindow() -ne $Window.Handle) {
        throw 'Das Testfenster hat den Fokus verloren. Das Tastenkürzel wurde abgebrochen.'
    }
    [Windows.Forms.SendKeys]::SendWait($Keys)
}

function Copy-ProbeSelection($Window, [string] $Title, [string[]] $Executables, [string] $Marker) {
    [void] [MdClipOfficeProbe]::SetForegroundWindow($Window.Handle)
    Start-Sleep -Milliseconds 200
    Send-ProbeKeys $Window $Title $Executables '^a'
    $previous = [MdClipOfficeProbe]::GetClipboardSequenceNumber()
    Send-ProbeKeys $Window $Title $Executables '^c'
    $timer = [Diagnostics.Stopwatch]::StartNew()
    do {
        Start-Sleep -Milliseconds 100
        try {
            # Das Lesen fordert verzögert bereitgestellten Office-Text an.
            $text = [Windows.Forms.Clipboard]::GetText()
        } catch [Runtime.InteropServices.ExternalException] {
            continue
        }
        $sequence = [MdClipOfficeProbe]::GetClipboardSequenceNumber()
        if ($sequence -ne $previous -and $text.Contains($Marker)) {
            $script:ownedSequence = $sequence
            return $text
        }
    } while ($timer.Elapsed.TotalSeconds -lt 8)
    throw "Die Kopie enthält den Testtext '$Marker' nicht."
}

function Get-RichFormats {
    if ([MdClipOfficeProbe]::IsClipboardFormatAvailable($htmlFormat)) { 'html' }
    if ([MdClipOfficeProbe]::IsClipboardFormatAvailable($rtfFormat)) { 'rtf' }
}

function Invoke-ProbeCli([string[]] $Arguments, [int] $ExpectedExit = 0) {
    $start = New-Object Diagnostics.ProcessStartInfo
    $start.FileName = $cliPath
    $start.Arguments = $Arguments -join ' '
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.StandardOutputEncoding = $utf8
    $start.StandardErrorEncoding = $utf8
    $process = [Diagnostics.Process]::Start($start)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit(30000)) {
            $process.Kill()
            throw "md-clip $($Arguments -join ' '): Zeitlimit erreicht."
        }
        if (-not [Threading.Tasks.Task]::WaitAll([Threading.Tasks.Task[]] @($stdout, $stderr), 5000)) {
            throw 'Die Ausgabepipes von md-clip wurden nicht geschlossen.'
        }
        if ($process.ExitCode -ne $ExpectedExit) {
            throw "md-clip $($Arguments -join ' '): Exit $($process.ExitCode). $($stderr.Result.Trim())"
        }
        return $stdout.Result
    } finally {
        $process.Dispose()
    }
}

function Assert-Markdown([string] $Markdown, [string] $Marker, [switch] $Browser) {
    if (-not $Markdown.Contains($Marker) -or -not $Markdown.Contains('**Fett**')) {
        throw "Markdown enthält den Testtext '$Marker' und die erwartete Fettschrift nicht vollständig."
    }
    if ($Browser -and ($Markdown -cnotmatch '(?m)^# Browserprobe Grüße\r?$' -or
            -not $Markdown.Contains('[Beispiellink](https://example.com/md-clip-test)'))) {
        throw 'Edge-Kopie enthält die erwartete Markdown-Überschrift oder den Link nicht.'
    }
}

function Close-ProbeWindow([string] $Title, [string[]] $Executables) {
    if ($Title) {
        $window = Find-ProbeWindow $Title $Executables
        if ($null -ne $window) {
            [void] [MdClipOfficeProbe]::PostMessage($window.Handle, 0x0010, [UIntPtr]::Zero, [IntPtr]::Zero)
        }
    }
}

$programRoots = @($env:ProgramFiles, ${env:ProgramFiles(x86)}) | Where-Object { $_ } | Select-Object -Unique
$edge = Find-Executable @($programRoots | ForEach-Object { Join-Path $_ 'Microsoft\Edge\Application\msedge.exe' })
if (-not $edge) { throw 'Microsoft Edge ist für die Browserprobe erforderlich.' }

$nonce = [Guid]::NewGuid().ToString('N')
$work = Join-Path ([IO.Path]::GetTempPath()) "md-clip-office-probe-$nonce"
$edgeTitle = "md-clip-edge-$nonce"
$officeTitle = $null
$officeExecutables = @()
[void] [IO.Directory]::CreateDirectory($work)
try {
    $edgePath = Join-Path $work "$edgeTitle.html"
    $edgeProfile = Join-Path $work 'edge-profile'
    $html = @"
<!doctype html>
<html lang="de">
<meta charset="UTF-8">
<title>$edgeTitle</title>
<main contenteditable="true" autofocus>
  <h1>Browserprobe Grüße</h1>
  <p><strong>Fett</strong> und <a href="https://example.com/md-clip-test">Beispiellink</a></p>
</main>
</html>
"@
    [IO.File]::WriteAllText($edgePath, $html, $utf8)
    $edgeUri = ([Uri] $edgePath).AbsoluteUri
    Start-Process -FilePath $edge -ArgumentList @('--no-first-run', '--disable-background-mode',
        "--user-data-dir=`"$edgeProfile`"", '--new-window', "`"$edgeUri`"")
    $window = Wait-ProbeWindow $edgeTitle @($edge)
    $originalText = Copy-ProbeSelection $window $edgeTitle @($edge) 'Browserprobe Grüße'
    $originalRich = @(Get-RichFormats)
    if ('html' -notin $originalRich) { throw 'Edge bietet nach dem Kopieren kein CF_HTML an.' }
    Write-Output 'OK Edge: echter Kopiervorgang liefert Unicode-Text und CF_HTML.'

    $originalHtml = [MdClipOfficeProbe]::ReadBytes($htmlFormat)
    $expected = Invoke-ProbeCli @('--quiet', '--from', 'html')
    Assert-Markdown $expected 'Browserprobe Grüße' -Browser
    if ((Invoke-ProbeCli @('--quiet')) -cne $expected) {
        throw 'Die automatische Quellenwahl weicht bei dieser Edge-Kopie vom HTML-Pfad ab.'
    }
    Write-Output 'OK Edge: explizite und automatische Konvertierung stimmen überein.'

    [void] (Invoke-ProbeCli @('--quiet', '--replace'))
    $script:ownedSequence = [MdClipOfficeProbe]::GetClipboardSequenceNumber()
    if ([Windows.Forms.Clipboard]::GetText() -cne ($expected -creplace '\r?\n\z', '') -or
            @(Get-RichFormats).Count -ne 0) {
        throw 'Die Ersetzung liefert nicht ausschließlich den erwarteten Markdown-Text.'
    }
    Write-Output 'OK Edge: Ersetzung schreibt Markdown und entfernt die Rich-Formate.'

    [void] (Invoke-ProbeCli @('--quiet', '--undo'))
    $script:ownedSequence = [MdClipOfficeProbe]::GetClipboardSequenceNumber()
    if ([MdClipOfficeProbe]::ReadBytes($htmlFormat) -cne $originalHtml -or
            [Windows.Forms.Clipboard]::GetText() -cne $originalText -or
            (@(Get-RichFormats) -join ',') -cne ($originalRich -join ',') -or
            (Invoke-ProbeCli @('--quiet', '--from', 'html')) -cne $expected) {
        throw 'Undo stellt Text, Rich-Formate und die konvertierbare HTML-Auswahl nicht vollständig wieder her.'
    }
    Write-Output 'OK Edge: Undo stellt Text und Rich-Angebote wieder her.'
    Close-ProbeWindow $edgeTitle @($edge)

    $wordPaths = @('HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\Winword.exe',
        'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\Winword.exe',
        'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths\Winword.exe')
    $wordFromRegistry = @($wordPaths | ForEach-Object {
        if (Test-Path -LiteralPath $_) { (Get-Item -LiteralPath $_).GetValue('') }
    })
    $wordFromOffice = @($programRoots | ForEach-Object { Join-Path $_ 'Microsoft Office\root\Office16\WINWORD.EXE' })
    $word = Find-Executable ($wordFromRegistry + $wordFromOffice)
    $libre = Find-Executable @($programRoots | ForEach-Object { Join-Path $_ 'LibreOffice\program\soffice.exe' })
    if (-not $word -and -not $libre) {
        Write-Output 'Übersprungen: Word und LibreOffice sind auf diesem Windows nicht installiert.'
        return
    }

    $officeTitle = "md-clip-office-$nonce"
    $officePath = Join-Path $work "$officeTitle.rtf"
    $rtf = @'
{\rtf1\ansi\ansicpg1252\uc1
Officeprobe Gr\u252?\u223?e\par
{\b Fett} und {\field{\*\fldinst HYPERLINK "https://example.com/md-clip-test"}{\fldrslt Beispiellink}}\par
}
'@
    [IO.File]::WriteAllText($officePath, $rtf, [Text.Encoding]::ASCII)
    if ($word) {
        $appName = 'Word'
        $officeExecutables = @($word)
        Start-Process -FilePath $word -ArgumentList @('/n', '/q', "`"$officePath`"")
    } else {
        $appName = 'LibreOffice'
        $officeExecutables = @($libre, [IO.Path]::ChangeExtension($libre, '.bin'))
        $profileUri = ([Uri] (Join-Path $work 'libreoffice-profile')).AbsoluteUri
        Start-Process -FilePath $libre -ArgumentList @("-env:UserInstallation=$profileUri",
            '--writer', '--norestore', "`"$officePath`"")
    }
    $window = Wait-ProbeWindow $officeTitle $officeExecutables
    $officeText = Copy-ProbeSelection $window $officeTitle $officeExecutables 'Officeprobe Grüße'
    $officeRich = @(Get-RichFormats)
    if ($officeRich.Count -eq 0) { throw "$appName liefert kein verfügbares Rich-Format." }
    Write-Output "OK ${appName}: echter Kopiervorgang liefert Unicode-Text und $($officeRich -join ', ')."
    $flavor = if ('rtf' -in $officeRich) { 'rtf' } else { 'html' }
    Assert-Markdown (Invoke-ProbeCli @('--quiet', '--from', $flavor)) 'Officeprobe Grüße'
    $automatic = Invoke-ProbeCli @('--quiet')
    Assert-Markdown $automatic 'Officeprobe Grüße'
    Write-Output "OK ${appName}: expliziter $flavor-Pfad und Auto konvertieren den kopierten Rich Text."
    $raw = @{}
    foreach ($format in $officeRich) {
        $id = if ($format -eq 'rtf') { $rtfFormat } else { $htmlFormat }
        $raw[$id] = [MdClipOfficeProbe]::ReadBytes($id)
    }
    $ole = @('DataObject','Ole Private Data','ObjectLink','OwnerLink','Link Source',
        'Link Source Descriptor','Embedded Object','Embed Source','FileContents') |
        Where-Object { [MdClipOfficeProbe]::IsClipboardFormatAvailable([MdClipOfficeProbe]::RegisterClipboardFormat($_)) }
    if ($ole) {
        [void] (Invoke-ProbeCli @('--replace','--undo-mode','safe','--quiet') 1)
        if ([Windows.Forms.Clipboard]::GetText() -cne $officeText) { throw 'safe hat den Office-Text geändert.' }
        foreach ($id in $raw.Keys) {
            if ([MdClipOfficeProbe]::ReadBytes($id) -cne $raw[$id]) { throw "safe hat Format $id geändert." }
        }
        Write-Output "OK ${appName}: safe erhält die Office-Kopie mit OLE-Daten ($($ole -join ', '))."
    }
    [void] (Invoke-ProbeCli @('--replace','--undo-mode','always','--quiet'))
    $script:ownedSequence = [MdClipOfficeProbe]::GetClipboardSequenceNumber()
    if ([Windows.Forms.Clipboard]::GetText() -cne ($automatic -creplace '\r?\n\z','') -or @(Get-RichFormats).Count) {
        throw 'Die Ersetzung liefert nicht das erwartete Office-Markdown.'
    }
    if ($ole) {
        [void] (Invoke-ProbeCli @('--undo','--quiet') 1)
        Write-Output "OK ${appName}: always ersetzt trotz OLE und bietet kein unvollständiges Undo an."
    } else {
        [void] (Invoke-ProbeCli @('--undo','--quiet'))
        $script:ownedSequence = [MdClipOfficeProbe]::GetClipboardSequenceNumber()
        if ([Windows.Forms.Clipboard]::GetText() -cne $officeText) { throw 'Undo hat den Office-Text geändert.' }
        foreach ($id in $raw.Keys) {
            if ([MdClipOfficeProbe]::ReadBytes($id) -cne $raw[$id]) { throw "Undo hat Format $id geändert." }
        }
        Write-Output "OK ${appName}: Undo hat Text und Rich-Formate wiederhergestellt."
    }
} finally {
    Close-ProbeWindow $officeTitle $officeExecutables
    Close-ProbeWindow $edgeTitle @($edge)
    if ($null -ne $script:ownedSequence -and
            [MdClipOfficeProbe]::GetClipboardSequenceNumber() -eq $script:ownedSequence) {
        try {
            [Windows.Forms.Clipboard]::Clear()
        } catch [Runtime.InteropServices.ExternalException] {
            Write-Warning 'Die Zwischenablage ist noch belegt. Der Testinhalt bleibt verfügbar.'
        }
    }
    for ($retry = 0; $retry -lt 12 -and (Test-Path -LiteralPath $work); $retry++) {
        try {
            Remove-Item -LiteralPath $work -Recurse -Force
        } catch {
            Start-Sleep -Milliseconds 250
        }
    }
    if (Test-Path -LiteralPath $work) { Write-Warning "Testordner wird noch verwendet: $work" }
}
