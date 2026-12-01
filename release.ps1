# Arma una versión para publicar en GitHub:
#   dist\release\v<versión>\  CopyLightRay.exe, CopyLightRay-mac.zip, CopyLightRay-User-Guide.pdf,
#                             SHA256SUMS.txt (+ .sig), copylightray-update.json (+ .sig)
# El manifiesto y la lista de SHA-256 van firmados con la clave privada de versiones, que vive FUERA del
# repositorio (su ruta va en -Key o en la variable COPYLIGHTRAY_SIGNING_KEY). Sin esa clave no se puede
# publicar una versión que el programa acepte.
#
#   .\release.ps1 -Version 2.34
#   (notas en release-notes\v2.34.en.md y release-notes\v2.34.es.md; la primera línea es el resumen)
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$Key = $env:COPYLIGHTRAY_SIGNING_KEY,
    [switch]$NoBuild
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$repo = 'refection/CopyLightRay'
$openssl = (Get-Command openssl -ErrorAction SilentlyContinue).Source
if (-not $openssl) { $openssl = 'C:\Program Files\Git\usr\bin\openssl.exe' }
$pub = Join-Path $root 'docs\release-signing-key.pub.pem'

if (-not $Key -or -not (Test-Path $Key)) { throw "Falta la clave privada de firma (-Key o COPYLIGHTRAY_SIGNING_KEY): $Key" }
if ((Resolve-Path $Key).Path.StartsWith($root, [StringComparison]::OrdinalIgnoreCase)) { throw 'La clave privada no puede estar dentro del repositorio.' }
$appVersion = [regex]::Match((Get-Content "$root\src\App.cs" -Raw), 'Version = "([^"]+)"').Groups[1].Value
if ($appVersion -ne $Version) { throw "src\App.cs dice $appVersion y se pidió publicar $Version." }
$notesEn = "$root\release-notes\v$Version.en.md"; $notesEs = "$root\release-notes\v$Version.es.md"
foreach ($n in $notesEn, $notesEs) { if (-not (Test-Path $n)) { throw "Faltan las notas: $n" } }

if (-not $NoBuild) {
    & "$root\build.ps1" | Out-Null
    python -I "$root\build-mac.py" | Out-Null
}

$out = Join-Path $root "dist\release\v$Version"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Force $out | Out-Null
Copy-Item "$root\dist\CopyLightRay.exe", "$root\dist\CopyLightRay-mac.zip", "$root\docs\CopyLightRay-User-Guide.pdf" $out

function Sha($f) { (Get-FileHash $f -Algorithm SHA256).Hash.ToLowerInvariant() }
$files = 'CopyLightRay.exe', 'CopyLightRay-mac.zip', 'CopyLightRay-User-Guide.pdf'
$sums = ($files | ForEach-Object { (Sha "$out\$_") + "  " + $_ }) -join "`n"
[IO.File]::WriteAllText("$out\SHA256SUMS.txt", $sums + "`n", (New-Object Text.UTF8Encoding $false))

$tag = "v$Version"
$dl = "https://github.com/$repo/releases/download/$tag"
$manifest = [ordered]@{
    app      = 'CopyLightRay'
    version  = $Version
    date     = (Get-Date -Format 'yyyy-MM-dd')
    page     = "https://github.com/$repo/releases/tag/$tag"
    windows  = [ordered]@{ url = "$dl/CopyLightRay.exe"; sha256 = (Sha "$out\CopyLightRay.exe") }
    mac      = [ordered]@{ url = "$dl/CopyLightRay-mac.zip"; sha256 = (Sha "$out\CopyLightRay-mac.zip") }
    notes_en = ([IO.File]::ReadAllText($notesEn)).Trim()
    notes_es = ([IO.File]::ReadAllText($notesEs)).Trim()
}
$json = $manifest | ConvertTo-Json -Depth 4
[IO.File]::WriteAllText("$out\copylightray-update.json", $json + "`n", (New-Object Text.UTF8Encoding $false))

foreach ($f in 'copylightray-update.json', 'SHA256SUMS.txt') {
    & $openssl dgst -sha256 -sign $Key -out "$out\$f.sig" "$out\$f"
    if ($LASTEXITCODE -ne 0) { throw "No se pudo firmar $f" }
    $check = & $openssl dgst -sha256 -verify $pub -signature "$out\$f.sig" "$out\$f" 2>&1
    if ($check -notmatch 'Verified OK') { throw "La firma de $f no verifica con docs\release-signing-key.pub.pem: $check" }
}

Get-ChildItem $out | Select-Object Name, @{ n = 'KB'; e = { [math]::Round($_.Length / 1KB) } }
"Listo: $out"
