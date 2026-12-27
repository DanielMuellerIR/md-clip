function Invoke-BuildTool {
    param([string] $Executable, [string[]] $Arguments)

    & $Executable @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "${Executable} wurde mit Exitcode $LASTEXITCODE beendet."
    }
}

function Find-InnoCompiler {
    param([string] $ExplicitPath)

    if ($ExplicitPath) {
        return (Get-Item -LiteralPath $ExplicitPath).FullName
    }
    $command = Get-Command ISCC.exe -CommandType Application -ErrorAction SilentlyContinue
    if ($command) { return $command.Source }
    foreach ($directory in "${env:ProgramFiles(x86)}\Inno Setup 6", "$env:ProgramFiles\Inno Setup 6",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6") {
        $candidate = Join-Path $directory 'ISCC.exe'
        if (Test-Path -LiteralPath $candidate -PathType Leaf) { return $candidate }
    }
    throw 'ISCC.exe aus Inno Setup 6.3+ fehlt. -ISCCPath oder -SkipInstaller angeben.'
}

function Get-VerifiedArchive {
    param($Dependency, [string] $Cache)

    $fileName = [IO.Path]::GetFileName(([uri] $Dependency.url).AbsolutePath)
    $archive = Join-Path $Cache $fileName
    if ((Test-Path -LiteralPath $archive -PathType Leaf) -and
        (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -eq $Dependency.sha256) {
        return $archive
    }

    $temporary = "$archive.$([guid]::NewGuid().ToString('N')).part"
    try {
        Write-Host "Lade $fileName"
        Invoke-WebRequest -UseBasicParsing -Uri $Dependency.url -OutFile $temporary
        $actual = (Get-FileHash -LiteralPath $temporary -Algorithm SHA256).Hash
        if ($actual -ne $Dependency.sha256) {
            throw "SHA-256 stimmt fuer $fileName nicht. Erwartet: $($Dependency.sha256), erhalten: $actual."
        }
        Move-Item -LiteralPath $temporary -Destination $archive -Force
    }
    finally {
        if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary -Force }
    }
    return $archive
}

function Expand-SelectedZipEntries {
    param([string] $Archive, [scriptblock] $SelectDestination)

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($Archive)
    try {
        foreach ($entry in $zip.Entries) {
            if (-not $entry.Name) { continue }
            $path = $entry.FullName.Replace('\', '/')
            if ($path -match '(^|/)\.\.?(/|$)|:|^/') { throw "Unerwarteter Archivpfad: $path" }
            $destination = & $SelectDestination $path $entry
            if ($destination) {
                [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination)) | Out-Null
                [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $destination)
            }
        }
    }
    finally {
        $zip.Dispose()
    }
}

function Install-BuildDependencies {
    param($Dependencies, [string] $Cache, [string] $Tools, [string] $Licenses, [string] $RetiredPerlDocs)

    $pandocArchive = Get-VerifiedArchive $Dependencies.pandoc $Cache
    $perlArchive = Get-VerifiedArchive $Dependencies.perl $Cache
    $pandocRoot = [regex]::Escape("pandoc-$($Dependencies.pandoc.version)")
    Expand-SelectedZipEntries $pandocArchive {
        param($Path)
        if ($Path -match "^$pandocRoot/pandoc\.exe$") { return "$Tools\pandoc\pandoc.exe" }
        if ($Path -match "^$pandocRoot/(COPYING\.rtf|COPYRIGHT\.txt)$") {
            return (Join-Path "$Licenses\pandoc" $Matches[1])
        }
    }
    $retired = [Collections.Generic.List[string]]::new()
    Expand-SelectedZipEntries $perlArchive {
        param($Path, $Entry)
        # Perl sucht seine Kernmodule relativ zu perl.exe. Den Compiler,
        # CPAN-Pakete und Entwicklungsdateien braucht die Pipeline nicht.
        # Separate POD-Dateien sind Handbuchseiten. Die Module und ihre
        # Unicode-Daten bleiben vollständig, ebenso das Lizenzverzeichnis.
        if ($Path -match '^perl/(lib/(?!CORE/|auto/).+\.pod)$') {
            # Beim Upgrade darf Setup nur bytegleiche Dateien älterer Pakete entfernen.
            $relative = $Matches[1].Replace('/', '\')
            $stream = $Entry.Open()
            try { $digest = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash }
            finally { $stream.Dispose() }
            $retired.Add("$digest $relative")
            return
        }
        if ($Path -match '^perl/(bin/(?:perl\.exe|perl542\.dll)|lib/(?!CORE/|auto/).+)$') {
            return (Join-Path "$Tools\perl" $Matches[1])
        }
        # Die GCC-Laufzeit kommt neben perl.exe, damit kein PATH-Eintrag
        # fuer das private Strawberry Perl benoetigt wird.
        if ($Path -match '^c/bin/(libgcc_s_seh-1\.dll|libstdc\+\+-6\.dll|libwinpthread-1\.dll)$') {
            return (Join-Path "$Tools\perl\bin" $Matches[1])
        }
        if ($Path -match '^licenses/(.+)$') {
            return (Join-Path "$Licenses\strawberry-perl" $Matches[1])
        }
    }
    [IO.File]::WriteAllLines($RetiredPerlDocs, $retired)
    foreach ($file in "$Tools\pandoc\pandoc.exe", "$Licenses\pandoc\COPYING.rtf",
        "$Licenses\pandoc\COPYRIGHT.txt", "$Tools\perl\bin\perl.exe", "$Tools\perl\bin\perl542.dll",
        "$Tools\perl\lib\strict.pm", "$Tools\perl\lib\warnings.pm", "$Licenses\strawberry-perl\License.rtf",
        "$Licenses\strawberry-perl\perl\Artistic", "$Licenses\strawberry-perl\perl\Copying") {
        if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Im Archiv fehlt $file." }
    }
}

function Merge-PublishDirectory {
    param([string] $Source, [string] $Destination)

    foreach ($file in (Get-ChildItem -LiteralPath $Source -File -Recurse)) {
        $relative = $file.FullName.Substring($Source.Length + 1)
        $target = Join-Path $Destination $relative
        if (Test-Path -LiteralPath $target -PathType Leaf) {
            if ((Get-FileHash -LiteralPath $target).Hash -ne (Get-FileHash -LiteralPath $file.FullName).Hash) {
                throw "App und CLI liefern unterschiedliche Versionen von $relative."
            }
        }
        else {
            [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
            Copy-Item -LiteralPath $file.FullName -Destination $target
        }
    }
}

function Test-BuildDependencies {
    param([string] $Directory, [string] $Architecture, [string] $HostArchitecture)

    foreach ($dll in 'perl542.dll', 'libgcc_s_seh-1.dll', 'libstdc++-6.dll', 'libwinpthread-1.dll') {
        if (-not (Test-Path -LiteralPath "$Directory\tools\perl\bin\$dll" -PathType Leaf)) {
            throw "Im Perl-Verzeichnis fehlt $dll."
        }
    }

    Push-Location -LiteralPath $Directory
    try {
        $pandocVersion = Invoke-BuildTool "$Directory\tools\pandoc\pandoc.exe" @('--version')
        Write-Host ($pandocVersion | Select-Object -First 1)
        Invoke-BuildTool "$Directory\tools\perl\bin\perl.exe" @('-Mstrict', '-Mwarnings', '-e', 'exit 0')
        if ($Architecture -eq 'arm64' -and $HostArchitecture -eq 'x64') {
            Write-Host 'ARM64-Paketinhalt geprueft. --doctor auf Windows ARM64 ausfuehren.'
            return
        }
        # Der echte Konvertierungsweg prueft auch Lua -> Perl und Unicode-Tabellen.
        $doctor = (Invoke-BuildTool "$Directory\md-clip.exe" @('--doctor', '--json')) | ConvertFrom-Json
        if (-not $doctor.capabilities.html_conversion -or -not $doctor.capabilities.rtf_conversion) {
            throw ("Unvollstaendige Konvertierung im Paket: " + ($doctor.diagnostics.code -join ', '))
        }
    }
    finally {
        Pop-Location
    }
}

function Remove-BuildStage {
    param([string] $Directory)
    # Der Echtzeitschutz kann gerade ausgefuehrte Dateien kurz offen halten.
    for ($i = 0; $i -lt 8; $i++) {
        try {
            if (Test-Path -LiteralPath $Directory) {
                Remove-Item -LiteralPath $Directory -Recurse -Force -ErrorAction Stop
            }
            return
        }
        catch {
            if ($i -eq 7) { Write-Warning "Build-Verzeichnis noch belegt: $Directory"; return }
            Start-Sleep -Milliseconds 500
        }
    }
}
