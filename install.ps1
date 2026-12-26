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

function Get-SetupText([string] $German, [string] $English) {
    if ($env:MD_CLIP_LANGUAGE -eq 'de' -or
        ($env:MD_CLIP_LANGUAGE -ne 'en' -and [Globalization.CultureInfo]::CurrentUICulture.TwoLetterISOLanguageName -eq 'de')) {
        return $German
    }
    return $English
}

if (-not $InstallerPath) {
    $versionLine = Select-String -LiteralPath "$PSScriptRoot\bin\md-clip" -Pattern '^VERSION="([^"]+)"$'
    if (-not $versionLine) { throw (Get-SetupText 'VERSION fehlt in bin/md-clip.' 'VERSION is missing from bin/md-clip.') }
    $version = $versionLine.Matches[0].Groups[1].Value
    $processor = Get-CimInstance Win32_Processor | Select-Object -First 1
    $architecture = switch ($processor.Architecture) {
        9 { 'x64' }
        12 { 'arm64' }
        default { throw (Get-SetupText 'Unterstuetzt werden Windows 11 x64 und ARM64.' 'Supported systems are Windows 11 x64 and ARM64.') }
    }
    & "$PSScriptRoot\build.ps1" -Architecture $architecture
    $InstallerPath = "$PSScriptRoot\build\windows\md-clip-$version-windows-$architecture-setup.exe"
}

$installer = Get-Item -LiteralPath $InstallerPath
if ($installer.PSIsContainer -or $installer.Extension -ne '.exe') {
    throw (Get-SetupText 'Der Installer-Pfad muss auf eine Setup-EXE zeigen.' 'The installer path must point to a setup EXE.')
}

$setupArguments = @('/NORESTART')
if ($AddToPath) { $setupArguments += '/MERGETASKS=addtopath' }
if ($Silent) { $setupArguments += '/VERYSILENT', '/SUPPRESSMSGBOXES' }
$setup = Start-Process -FilePath $installer.FullName -ArgumentList $setupArguments -Wait -PassThru
if ($setup.ExitCode -ne 0) { throw (Get-SetupText "Die Installation wurde mit Exitcode $($setup.ExitCode) beendet." "Installation finished with exit code $($setup.ExitCode).") }
Write-Host 'INSTALL OK: md-clip'
