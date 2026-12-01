# Compila dist\CopyLightRay.exe con el csc.exe que trae Windows (.NET Framework 4).
# Para actualizar rclone: reemplazar vendor\rclone.exe, cambiar RcloneVersion en src\ConsoleMenu.cs y volver a correr esto.
#   .\build.ps1          -> dist\CopyLightRay.exe, pide administrador al abrirlo
#   .\build.ps1 -Test    -> dist\CopyLightRay-test.exe sin UAC, para probar desde una consola normal
param([switch]$Test)
$ErrorActionPreference = 'Stop'
$root   = $PSScriptRoot
$csc    = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$rclone = Join-Path $root 'vendor\rclone.exe'
$dist   = Join-Path $root 'dist'
$obj    = Join-Path $root 'obj'
New-Item -ItemType Directory -Force $dist, $obj | Out-Null

if (-not (Test-Path $rclone)) { throw "Falta $rclone" }

# Ícono propio: un rayo amarillo sobre un cuadrado azul, en 16/24/32/48/64/256 px (PNG dentro del .ico).
Add-Type -AssemblyName System.Drawing
$ico = Join-Path $obj 'copylightray.ico'
$sizes = 16, 24, 32, 48, 64, 256
$pngs = foreach ($s in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $k = $s / 256.0
    $r = [Math]::Max(2, [int](52 * $k)); $d = $r * 2
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc(0, 0, $d, $d, 180, 90); $path.AddArc($s - $d - 1, 0, $d, $d, 270, 90)
    $path.AddArc($s - $d - 1, $s - $d - 1, $d, $d, 0, 90); $path.AddArc(0, $s - $d - 1, $d, $d, 90, 90); $path.CloseFigure()
    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.Point 0, 0), (New-Object System.Drawing.Point $s, $s), ([System.Drawing.Color]::FromArgb(30, 64, 175)), ([System.Drawing.Color]::FromArgb(14, 116, 224))
    $g.FillPath($bg, $path)
    $pts = @(@(150, 22), @(64, 144), @(120, 144), @(100, 234), @(196, 106), @(138, 106), @(170, 22)) |
        ForEach-Object { New-Object System.Drawing.PointF ([float]($_[0] * $k)), ([float]($_[1] * $k)) }
    $g.FillPolygon((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(250, 204, 21))), [System.Drawing.PointF[]]$pts)
    if ($s -ge 32) { $g.DrawPolygon((New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(161, 98, 7)), ([float][Math]::Max(1, 5 * $k))), [System.Drawing.PointF[]]$pts) }
    $g.Dispose()
    $ms = New-Object IO.MemoryStream; $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
    , $ms.ToArray()
}
$fs = [IO.File]::Create($ico); $w = New-Object IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $b = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$b); $w.Write([byte]$b); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Close()

$level    = if ($Test) { 'asInvoker' } else { 'requireAdministrator' }
$manifest = Join-Path $obj "app.$level.manifest"
(Get-Content (Join-Path $root 'src\app.manifest') -Raw).Replace('__LEVEL__', $level) | Set-Content $manifest -Encoding utf8

$out  = if ($Test) { Join-Path $dist 'CopyLightRay-test.exe' } else { Join-Path $dist 'CopyLightRay.exe' }
# winexe: abre la ventana sin consola; el menú de consola se abre con --consola
$cscArgs = @('/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001',
          "/out:$out", "/win32manifest:$manifest", "/win32icon:$ico",
          "/resource:$rclone,rclone.exe",
          ("/resource:" + (Join-Path $root 'licencias\rclone-COPYING.txt') + ",rclone-COPYING.txt"),
          ("/resource:" + (Join-Path $root 'LICENSE') + ",LICENSE.txt"),
          ("/resource:" + (Join-Path $root 'i18n\en.txt') + ",i18n-en.txt"),
          ("/resource:" + (Join-Path $root 'licencias\LEGAL-NOTICE.txt') + ",LEGAL-NOTICE.txt"),
          ("/resource:" + (Join-Path $root 'licencias\AVISO-LEGAL.txt') + ",AVISO-LEGAL.txt"),
          '/reference:System.Windows.Forms.dll', '/reference:System.Drawing.dll', '/reference:System.Web.Extensions.dll', '/reference:System.Management.dll')
if ($Test) { $cscArgs += '/define:NOADMIN_TEST' }
$cscArgs += (Get-ChildItem (Join-Path $root 'src') -Filter *.cs | ForEach-Object FullName)

# Permiso propio de Google (proyecto "CopyLightRay" en Google Cloud) para Google Drive. El JSON que da Google
# Cloud ("App de escritorio") va en _privado\google\client_secret.json, fuera de git. Google aclara que en una
# app de escritorio el "secreto" no es secreto (viaja dentro del programa); igual no se publica en el repositorio.
# Sin el archivo se compila igual y Drive usa el permiso compartido de rclone.
$gjson = if ($env:COPYLIGHTRAY_GOOGLE_CLIENT) { $env:COPYLIGHTRAY_GOOGLE_CLIENT } else { Join-Path $root '_privado\google\client_secret.json' }
$gid = ''; $gsecret = ''
if (Test-Path $gjson) {
    $g = (Get-Content $gjson -Raw | ConvertFrom-Json).installed
    $gid = $g.client_id; $gsecret = $g.client_secret
} else { Write-Warning "Sin $gjson : Google Drive va a usar el permiso compartido de rclone" }
$gcs = Join-Path $obj 'GoogleClient.cs'
"// Generado por build.ps1 a partir de _privado\google\client_secret.json. No editar.`r`nstatic class GoogleClient`r`n{`r`n    public const string Id = `"$gid`";`r`n    public const string Secret = `"$gsecret`";`r`n}`r`n" |
    Set-Content $gcs -Encoding utf8
$cscArgs += $gcs

& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "csc fallo con codigo $LASTEXITCODE" }
Get-Item $out | Select-Object FullName, @{n='MB';e={[math]::Round($_.Length/1MB,1)}}
