#requires -Version 5.1
# In einem separaten Windows-Benutzerkonto ausfuehren:
# powershell.exe -STA -File .\tests\windows\install.ps1 -Isolated -Installer C:\...\md-clip-setup.exe
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Installer,
    [switch] $Isolated,
    [switch] $KeepInstalled
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Assert-Check {
    param([bool] $Condition, [string] $Message)

    if (-not $Condition) { throw $Message }
}

function Read-UserPath {
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Environment')
    if ($null -eq $key) { return @{ Kind = $null; Value = $null } }
    try {
        if ($key.GetValueNames() -notcontains 'Path') { return @{ Kind = $null; Value = $null } }
        return @{
            Kind = $key.GetValueKind('Path')
            Value = $key.GetValue('Path', $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
        }
    }
    finally { $key.Dispose() }
}

function Find-ExistingRegistration {
    param([string] $KeyName)

    foreach ($hive in 'CurrentUser', 'LocalMachine') {
        foreach ($view in 'Registry64', 'Registry32') {
            $base = [Microsoft.Win32.RegistryKey]::OpenBaseKey($hive, $view)
            try {
                $key = $base.OpenSubKey($KeyName)
                if ($null -ne $key) {
                    $key.Dispose()
                    return "$hive/$view"
                }
            }
            finally { $base.Dispose() }
        }
    }
}

function Invoke-SetupProcess {
    param([string] $Executable, [string[]] $Arguments, [string] $Log)

    $process = Start-Process -FilePath $Executable -ArgumentList ($Arguments + ('/LOG="{0}"' -f $Log)) -PassThru -Wait
    if ($process.ExitCode -ne 0) {
        throw "$(Split-Path -Leaf $Executable) endete mit Exitcode $($process.ExitCode)."
    }
}

function Invoke-InstalledCli {
    param([string[]] $Arguments)

    $stdout = Join-Path $scratch 'stdout.txt'
    $stderr = Join-Path $scratch 'stderr.txt'
    $process = Start-Process -FilePath $cli -ArgumentList $Arguments -PassThru -Wait -NoNewWindow `
        -RedirectStandardOutput $stdout -RedirectStandardError $stderr
    if ($process.ExitCode -ne 0) {
        $detail = ([string] (Get-Content -LiteralPath $stderr -Encoding UTF8 -Raw)).Trim()
        throw "md-clip $($Arguments[0]) endete mit Exitcode $($process.ExitCode). $detail"
    }
    return [string] (Get-Content -LiteralPath $stdout -Encoding UTF8 -Raw)
}

Assert-Check $Isolated.IsPresent 'Der Test benoetigt -Isolated und ein separates Windows-Benutzerkonto.'
Assert-Check ([Threading.Thread]::CurrentThread.GetApartmentState() -eq 'STA') 'PowerShell mit -STA starten.'
Assert-Check ($Installer -match '^(?:[A-Za-z]:[\\/]|\\\\)') '-Installer muss ein absoluter Windows-Pfad sein.'
$setup = Get-Item -LiteralPath $Installer
Assert-Check (-not $setup.PSIsContainer -and $setup.Extension -eq '.exe') '-Installer muss auf eine Setup-EXE zeigen.'

$localData = [Environment]::GetFolderPath('LocalApplicationData')
$programs = [Environment]::GetFolderPath('Programs')
$commonPrograms = [Environment]::GetFolderPath('CommonPrograms')
$installDir = Join-Path $localData 'Programs\md-clip'
$preferences = Join-Path $localData 'md-clip'
$modeFile = Join-Path $preferences 'undo-mode'
$shortcuts = Join-Path $programs 'md-clip'
$app = Join-Path $installDir 'md-clip-app.exe'
$cli = Join-Path $installDir 'md-clip.exe'
$uninstaller = Join-Path $installDir 'unins000.exe'
$registration = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{61A4C02F-0949-4BAD-98D1-1D1100C77963}_is1'
foreach ($path in $installDir, $preferences, $shortcuts, (Join-Path $commonPrograms 'md-clip')) {
    Assert-Check (-not (Test-Path -LiteralPath $path)) "Vorhandene Datei oder Ordner geschuetzt: $path"
}
Assert-Check (-not (Find-ExistingRegistration $registration)) 'Eine vorhandene md-clip-Registrierung ist geschuetzt.'
Assert-Check (-not (Test-Path -LiteralPath 'HKCU:\Software\md-clip\Installer')) 'Vorhandene PATH-Registrierung ist geschuetzt.'

$originalPath = Read-UserPath
Assert-Check ($null -eq $originalPath.Kind -or $originalPath.Kind -in 'String', 'ExpandString') 'Der Benutzer-PATH hat einen unerwarteten Typ.'
foreach ($entry in ([string] $originalPath.Value).Split(';')) {
    $expanded = if ($originalPath.Kind -eq 'ExpandString') { [Environment]::ExpandEnvironmentVariables($entry) } else { $entry }
    Assert-Check ($expanded.Trim().Trim('"').TrimEnd('\') -ne $installDir) 'Der Installationsordner steht bereits im Benutzer-PATH.'
}

$scratch = Join-Path ([IO.Path]::GetTempPath()) ('md-clip-installer-smoke-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $scratch | Out-Null
$uninstallAttempted = $false
$keep = $false
$modeHash = $null
$result = [ordered] @{
    version = $null
    doctor = $null
    shortcuts = @()
    html_conversion = $false
    path_added = $false
    uninstalled = $false
    path_restored = $false
    settings_preserved = $false
    kept_installed = $false
}

try {
    $silent = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART')
    Invoke-SetupProcess $setup.FullName ($silent + @('/LANG=german', '/TASKS=addtopath', '/NOCLOSEAPPLICATIONS', '/NORESTARTAPPLICATIONS')) `
        (Join-Path $scratch 'setup.log')
    foreach ($file in $cli, $app, $uninstaller) {
        Assert-Check (Test-Path -LiteralPath $file -PathType Leaf) "Installierte EXE fehlt: $file"
    }
    Assert-Check ([bool] (Find-ExistingRegistration $registration)) 'Der Deinstallationseintrag fehlt.'

    $installedPath = Read-UserPath
    $expectedPath = if ($originalPath.Value) { "$($originalPath.Value);$installDir" } else { $installDir }
    $expectedKind = if ($null -eq $originalPath.Kind) { 'ExpandString' } else { $originalPath.Kind }
    Assert-Check ($installedPath.Value -ceq $expectedPath -and $installedPath.Kind -eq $expectedKind) 'Benutzer-PATH wurde nicht wie erwartet ergaenzt.'
    $result.path_added = $true

    $shell = New-Object -ComObject WScript.Shell
    try {
        $links = @(Get-ChildItem -LiteralPath $shortcuts -Filter '*.lnk' -File)
        foreach ($label in 'Konvertieren', 'Vorschau', "R$([char]0xfc)ckg$([char]0xe4)ngig", 'Einstellungen') {
            Assert-Check ($links.BaseName -ccontains "md-clip $([char]0x2013) $label") "Deutscher Link fehlt: $label"
        }
        foreach ($link in $links) {
            $shortcut = $shell.CreateShortcut($link.FullName)
            try {
                Assert-Check ($shortcut.TargetPath -eq $app) "Falsches Startmenueziel: $($link.Name)"
                $result.shortcuts += [string] $shortcut.Arguments
            }
            finally { [void] [Runtime.InteropServices.Marshal]::ReleaseComObject($shortcut) }
        }
    }
    finally { [void] [Runtime.InteropServices.Marshal]::ReleaseComObject($shell) }
    Assert-Check ($result.shortcuts.Count -eq 4) 'Es muessen vier Startmenue-Verknuepfungen vorhanden sein.'
    foreach ($argument in '', '--preview', '--undo', '--settings') {
        Assert-Check ($result.shortcuts -ccontains $argument) "Startmenue-Aktion fehlt: '$argument'."
    }

    $versionText = Invoke-InstalledCli @('--version')
    Assert-Check ($versionText -match '(?m)^md-clip ([0-9]+(?:\.[0-9]+){2})\r?$') 'Die CLI meldet keine Produktversion.'
    $result.version = $Matches[1]
    $doctor = (Invoke-InstalledCli @('--doctor', '--json')) | ConvertFrom-Json
    Assert-Check ($doctor.version -eq $result.version -and $doctor.backend -eq 'windows') 'Doctor meldet falsche Produktversion oder Plattform.'
    Assert-Check ($doctor.native_preview -and $doctor.dependencies.pandoc.available -and $doctor.dependencies.perl.available `
        -and $doctor.capabilities.html_conversion -and $doctor.capabilities.rtf_conversion -and $doctor.table_filter) `
        'Doctor meldet unvollstaendige Funktionen oder fehlende Pakete.'
    Assert-Check (@($doctor.diagnostics | Where-Object severity -eq 'error').Count -eq 0) 'Doctor meldet Fehler.'
    $result.doctor = $doctor

    $html = Join-Path $scratch 'input sample.html'
    Set-Content -LiteralPath $html -Value '<h1>Installer smoke</h1><p>An <strong>HTML</strong> sample.</p>' -Encoding ASCII
    $markdown = Invoke-InstalledCli @('--input', ('"{0}"' -f $html), '--from', 'html', '--to', 'gfm')
    Assert-Check ($markdown.Trim().Replace("`r`n", "`n") -ceq "# Installer smoke`n`nAn **HTML** sample.") 'HTML-Konvertierung liefert unerwartetes Markdown.'
    $result.html_conversion = $true

    [void] (Invoke-InstalledCli @('--set-undo-mode', 'safe'))
    Assert-Check ((Invoke-InstalledCli @('--get-undo-mode')).Trim() -ceq 'safe') 'Gespeicherte Undo-Einstellung konnte nicht geladen werden.'
    $modeHash = (Get-FileHash -LiteralPath $modeFile).Hash

    if ($KeepInstalled) {
        $keep = $true
        $result.kept_installed = $true
    }
    else {
        # Auch eine defekte Installation ohne aktiven Dienst ist reparierbar.
        $core = Join-Path $installDir 'MdClip.Core.dll'
        Remove-Item -LiteralPath $core, $cli
        Invoke-SetupProcess $setup.FullName ($silent + @('/LANG=english', '/TASKS=addtopath', '/NOCLOSEAPPLICATIONS')) `
            (Join-Path $scratch 'repair.log')
        Assert-Check (Test-Path -LiteralPath $core -PathType Leaf) 'Reparatur fehlgeschlagen.'
        Assert-Check (Test-Path -LiteralPath $cli -PathType Leaf) 'CLI wurde nicht repariert.'
        $links = @(Get-ChildItem -LiteralPath $shortcuts -Filter '*.lnk' -File)
        Assert-Check ($links.Count -eq 4) 'Sprachwechsel hat alte Verknuepfungen hinterlassen.'
        foreach ($label in 'Convert', 'Preview', 'Undo', 'Settings') {
            Assert-Check ($links.BaseName -ccontains "md-clip $([char]0x2013) $label") "Englischer Link fehlt: $label"
        }
        Remove-Item -LiteralPath $core
        $uninstallAttempted = $true
        Invoke-SetupProcess $uninstaller $silent (Join-Path $scratch 'uninstall.log')
        # Inno entfernt seinen laufenden Uninstaller nach Prozessende.
        $deadline = [DateTime]::UtcNow.AddSeconds(5)
        while ((Test-Path -LiteralPath $installDir) -and [DateTime]::UtcNow -lt $deadline) {
            Start-Sleep -Milliseconds 200
        }
        foreach ($path in $installDir, $shortcuts, 'HKCU:\Software\md-clip\Installer') {
            Assert-Check (-not (Test-Path -LiteralPath $path)) "Deinstallation hat einen Rest hinterlassen: $path"
        }
        Assert-Check (-not (Find-ExistingRegistration $registration)) 'Deinstallationseintrag wurde nicht entfernt.'
        $result.uninstalled = $true
        $finalPath = Read-UserPath
        Assert-Check ($originalPath.Kind -eq $finalPath.Kind -and $originalPath.Value -ceq $finalPath.Value) 'Benutzer-PATH wurde nicht exakt wiederhergestellt.'
        $result.path_restored = $true
        Assert-Check ((Get-FileHash -LiteralPath $modeFile).Hash -eq $modeHash) 'Die Deinstallation hat die Undo-Einstellung veraendert.'
        $result.settings_preserved = $true
    }

    $result | ConvertTo-Json -Depth 7
}
finally {
    try {
        if (-not $keep -and -not $uninstallAttempted -and (Test-Path -LiteralPath $uninstaller -PathType Leaf)) {
            Invoke-SetupProcess $uninstaller $silent (Join-Path $scratch 'cleanup-uninstall.log')
        }
    }
    finally {
        if (-not $keep -and $modeHash -and (Test-Path -LiteralPath $modeFile -PathType Leaf)) {
            if ((Get-FileHash -LiteralPath $modeFile).Hash -eq $modeHash) { Remove-Item -LiteralPath $modeFile }
        }
        if (-not $keep -and (Test-Path -LiteralPath $preferences -PathType Container) -and
            -not (Get-ChildItem -LiteralPath $preferences -Force)) {
            Remove-Item -LiteralPath $preferences
        }
        Remove-Item -LiteralPath $scratch -Recurse -Force
    }
}
