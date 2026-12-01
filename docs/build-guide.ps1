# Genera la guía para distribuir, a partir de docs\CopyLightRay-User-Guide.html (la fuente, que se edita):
#   dist\CopyLightRay-User-Guide.html  con las imágenes ADENTRO del archivo (se ve bien en cualquier lado:
#                                      mandado por mail, en Drive, en una vista previa, sin la carpeta img)
#   dist\CopyLightRay-User-Guide.pdf   impreso con Edge (A4, sin encabezados del navegador)
$ErrorActionPreference = 'Stop'
$docs = $PSScriptRoot
$root = Split-Path $docs -Parent
$src = Join-Path $docs 'CopyLightRay-User-Guide.html'
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null

# 1) HTML autocontenido: cada src="img/x.png" pasa a data:image/png;base64,...
$html = [IO.File]::ReadAllText($src, [Text.Encoding]::UTF8)
$missing = @()
$html = [regex]::Replace($html, 'src="img/([^"]+)"', {
    param($m)
    $f = Join-Path $docs ('img\' + $m.Groups[1].Value)
    if (-not (Test-Path $f)) { $script:missing += $m.Groups[1].Value; return $m.Value }
    $mime = if ($f -match '\.jpe?g$') { 'image/jpeg' } else { 'image/png' }
    'src="data:' + $mime + ';base64,' + [Convert]::ToBase64String([IO.File]::ReadAllBytes($f)) + '"'
})
if ($missing.Count) { throw ('Faltan imágenes en docs\img: ' + ($missing -join ', ')) }
$outHtml = Join-Path $dist 'CopyLightRay-User-Guide.html'
[IO.File]::WriteAllText($outHtml, $html, (New-Object Text.UTF8Encoding $false))

# 2) PDF con Edge sin ventana
$edge = "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe"
if (-not (Test-Path $edge)) { $edge = "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe" }
$pdf = Join-Path $dist 'CopyLightRay-User-Guide.pdf'
Remove-Item $pdf -ErrorAction SilentlyContinue
$profile = Join-Path $env:TEMP 'copylightray-edge-pdf'
$p = Start-Process $edge -ArgumentList '--headless=new', '--disable-gpu', '--no-pdf-header-footer', "--user-data-dir=`"$profile`"",
    "--print-to-pdf=`"$pdf`"", ('file:///' + $outHtml.Replace('\', '/')) -PassThru -WindowStyle Hidden
if (-not $p.WaitForExit(180000)) { Stop-Process -Id $p.Id -Force; throw 'Edge tardó demasiado en generar el PDF' }
if (-not (Test-Path $pdf)) { throw 'No se generó el PDF' }
$pages = ([regex]::Matches([Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($pdf)), '/Type\s*/Page[^s]')).Count
"HTML: {0}  ({1:N1} MB, imágenes adentro)" -f $outHtml, ((Get-Item $outHtml).Length / 1MB)
"PDF:  {0}  ({1} páginas)" -f $pdf, $pages
