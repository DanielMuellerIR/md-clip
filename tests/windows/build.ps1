#requires -Version 5.1
# Ungueltige Eingaben muessen scheitern, bevor der Build Archive benoetigt.
$ErrorActionPreference = 'Stop'
$build = Join-Path $PSScriptRoot '..\..\build.ps1'
try {
    & $build -Version '1.11.0.2' -SkipInstaller
    throw 'Build akzeptiert eine vierteilige Version.'
}
catch {
    if ($_.Exception.Message -notlike 'Die Version muss drei *') { throw }
}

$folder = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString('N')))
try {
    Set-Content -LiteralPath "$folder\update-url.txt" -Encoding ASCII -Value 'https://example.invalid/'
    Set-Content -LiteralPath "$folder\update-public.pem" -Encoding ASCII -Value @(
        '-----BEGIN PUBLIC KEY-----', 'AAAA', '-----END PUBLIC KEY-----')
    try {
        & $build -UpdateConfig $folder.FullName -SkipInstaller
        throw 'Build akzeptiert ungueltigen Schluessel.'
    }
    catch {
        if ($_.Exception.Message -ne 'Update-Konfiguration ist ungueltig.') { throw }
    }
}
finally { Remove-Item -LiteralPath $folder.FullName -Recurse -Force }
