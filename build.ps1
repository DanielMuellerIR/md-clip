#requires -Version 5.1
# Aufruf in Windows 11: .\build.ps1 [-Architecture arm64|x64|all] [-SkipInstaller]
[CmdletBinding()]
param(
    [ValidateSet('arm64', 'x64', 'all')]
    [string] $Architecture,
    [string] $Version,
    [switch] $SkipInstaller,
    [string] $UpdateConfig,
    [string] $ISCCPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\windows\Packaging\BuildSupport.ps1"

if (-not $Version) {
    $versionLine = Select-String -LiteralPath "$PSScriptRoot\bin\md-clip" -Pattern '^VERSION="([^"]+)"$'
    if (-not $versionLine) { throw 'VERSION fehlt in bin/md-clip.' }
    $Version = $versionLine.Matches[0].Groups[1].Value
}
if ($Version -notmatch '^(0|[1-9][0-9]{0,4})(\.(0|[1-9][0-9]{0,4})){2}\z' -or
    @($Version.Split('.') | Where-Object { [int] $_ -gt 65535 }).Count -gt 0) {
    throw 'Die Version muss drei numerische Komponenten von 0 bis 65535 haben.'
}

$processor = Get-CimInstance Win32_Processor | Select-Object -First 1
$hostArchitecture = switch ($processor.Architecture) {
    9 { 'x64' }
    12 { 'arm64' }
    default { throw 'Unterstuetzt werden Windows 11 x64 und ARM64.' }
}
if (-not $Architecture) { $Architecture = $hostArchitecture }
$architectures = if ($Architecture -eq 'all') { @('arm64', 'x64') } else { @($Architecture.ToLowerInvariant()) }

$dotnet = (Get-Command dotnet.exe -CommandType Application).Source
$sdk = & $dotnet --version
if ($LASTEXITCODE -ne 0 -or $sdk -notmatch '^10\.') {
    throw 'Der Build benoetigt das .NET 10 SDK. dotnet --version muss Version 10 melden.'
}
if (-not $SkipInstaller) { $iscc = Find-InnoCompiler $ISCCPath }

$buildRoot = Join-Path $PSScriptRoot 'build\windows'
$cache = Join-Path $buildRoot 'cache'
$stage = Join-Path $buildRoot ('.stage-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $cache, $stage | Out-Null

try {
    $packaging = Join-Path $PSScriptRoot 'windows\Packaging'
    if ($UpdateConfig) {
        $config = New-Item -ItemType Directory -Path "$stage\update"
        foreach ($file in 'update-url.txt','update-public.pem') {
            Copy-Item -LiteralPath (Join-Path $UpdateConfig $file) -Destination $config.FullName
        }
        Invoke-BuildTool $dotnet @('build', "$packaging\CheckUpdateConfig\CheckUpdateConfig.csproj",
            '-c', 'Release', '--artifacts-path', "$stage\dotnet", '-o', "$stage\check")
        & $dotnet "$stage\check\CheckUpdateConfig.dll" $config.FullName
        if ($LASTEXITCODE -ne 0) { throw 'Update-Konfiguration ist ungueltig.' }
    }
    $dependencies = Get-Content -Raw -LiteralPath "$packaging\dependencies.json" | ConvertFrom-Json
    $tools = Join-Path $stage 'tools'
    $licenses = Join-Path $stage 'Licenses'
    $retiredPerlDocs = Join-Path $stage 'RetiredPerlDocs.txt'
    Install-BuildDependencies -Dependencies $dependencies -Cache $cache -Tools $tools -Licenses $licenses -RetiredPerlDocs $retiredPerlDocs
    Copy-Item -LiteralPath "$PSScriptRoot\LICENSE" -Destination "$licenses\md-clip-LICENSE.txt"
    Copy-Item -LiteralPath "$PSScriptRoot\windows\App\Fonts\OFL.txt" -Destination "$licenses\Geist-OFL.txt"
    Copy-Item -LiteralPath "$PSScriptRoot\windows\App\Fonts\SOURCE.json" -Destination "$licenses\Geist-SOURCE.json"
    Copy-Item -LiteralPath "$packaging\THIRD-PARTY.txt" -Destination "$licenses\README.txt"

    foreach ($arch in $architectures) {
        $rid = "win-$arch"
        $publish = Join-Path $stage $rid
        $cliPublish = Join-Path $stage "$rid-cli"
        $artifacts = Join-Path $stage 'dotnet'
        Invoke-BuildTool $dotnet @('publish', "$PSScriptRoot\windows\App\App.csproj", '-c', 'Release',
            '-r', $rid, '--self-contained', 'true', '--artifacts-path', $artifacts, '-o', $publish,
            "-p:MdClipVersion=$Version", '-p:ContinuousIntegrationBuild=true', '-p:DebugType=none')
        Invoke-BuildTool $dotnet @('publish', "$PSScriptRoot\windows\Cli\Cli.csproj", '-c', 'Release',
            '-r', $rid, '--self-contained', 'true', '--artifacts-path', $artifacts, '-o', $cliPublish,
            "-p:MdClipVersion=$Version", '-p:ContinuousIntegrationBuild=true', '-p:DebugType=none')
        Merge-PublishDirectory -Source $cliPublish -Destination $publish
        Copy-Item -LiteralPath $tools, $licenses -Destination $publish -Recurse
        New-Item -ItemType Directory -Path "$publish\lib" -Force | Out-Null
        Get-ChildItem -LiteralPath "$PSScriptRoot\lib" -File |
            Where-Object Extension -in '.pl', '.lua' |
            Copy-Item -Destination "$publish\lib"
        foreach ($file in 'md-clip-app.exe', 'md-clip.exe', 'lib\pandoc-filter.lua',
            'lib\preprocess-html.pl', 'lib\conversion-support.pl', 'lib\tidy-markdown.pl') {
            if (-not (Test-Path -LiteralPath (Join-Path $publish $file) -PathType Leaf)) {
                throw "Im Publish-Verzeichnis fehlt $file."
            }
        }
        if ($UpdateConfig) {
            Copy-Item -LiteralPath "$stage\update\update-url.txt", "$stage\update\update-public.pem" -Destination $publish
        }
        Test-BuildDependencies -Directory $publish -Architecture $arch -HostArchitecture $hostArchitecture

        if (-not $SkipInstaller) {
            $installerName = "md-clip-$Version-windows-$arch-setup"
            Invoke-BuildTool $iscc @("/DPublishDir=$publish", "/DProductVersion=$Version",
                "/DTargetArchitecture=$arch", "/DInstallerName=$installerName", "/DRetiredPerlDocs=$retiredPerlDocs",
                "/O$stage", "$packaging\md-clip.iss")
        }

        $output = Join-Path $buildRoot $rid
        if (Test-Path -LiteralPath $output) { Remove-Item -LiteralPath $output -Recurse -Force }
        Move-Item -LiteralPath $publish -Destination $output
        Write-Host "BUILD OK: $output"
        if (-not $SkipInstaller) {
            $installer = Join-Path $buildRoot "$installerName.exe"
            Move-Item -LiteralPath "$stage\$installerName.exe" -Destination $installer -Force
            Write-Host "INSTALLER OK: $installer"
        }
    }
}
finally {
    Remove-BuildStage $stage
}
