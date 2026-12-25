#requires -Version 5.1
# Aufruf in Windows 11: .\install.ps1 [-InstallerPath PFAD] [-AddToPath] [-Silent]
[CmdletBinding()]
param(
    [string] $InstallerPath,
    [switch] $AddToPath,
    [switch] $Silent
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not $InstallerPath) {
    $versionLine = Select-String -LiteralPath "$PSScriptRoot\bin\md-clip" -Pattern '^VERSION="([^"]+)"$'
    if (-not $versionLine) { throw 'VERSION fehlt in bin/md-clip.' }
    $version = $versionLine.Matches[0].Groups[1].Value
    $processor = Get-CimInstance Win32_Processor | Select-Object -First 1
    $architecture = switch ($processor.Architecture) {
        9 { 'x64' }
        12 { 'arm64' }
        default { throw 'Unterstuetzt werden Windows 11 x64 und ARM64.' }
    }
    & "$PSScriptRoot\build.ps1" -Architecture $architecture
    $InstallerPath = "$PSScriptRoot\build\windows\md-clip-$version-windows-$architecture-setup.exe"
}

$installer = Get-Item -LiteralPath $InstallerPath
if ($installer.PSIsContainer -or $installer.Extension -ne '.exe') {
    throw 'Der Installer-Pfad muss auf eine Setup-EXE zeigen.'
}

$setupArguments = @('/NORESTART')
if ($AddToPath) { $setupArguments += '/MERGETASKS=addtopath' }
if ($Silent) { $setupArguments += '/VERYSILENT', '/SUPPRESSMSGBOXES' }
$setup = Start-Process -FilePath $installer.FullName -ArgumentList $setupArguments -Wait -PassThru
if ($setup.ExitCode -ne 0) { throw "Die Installation wurde mit Exitcode $($setup.ExitCode) beendet." }
Write-Host 'INSTALL OK: md-clip'
