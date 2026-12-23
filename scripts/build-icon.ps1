# Renders assets/branding/app-icon*.svg into the 512 px PNG and the multi-size app.ico of the app.
# Uses the Edge that comes with Windows, so nothing has to be installed. Run from anywhere:
#   powershell -ExecutionPolicy Bypass -File scripts/build-icon.ps1
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = Split-Path -Parent $PSScriptRoot
$brand = Join-Path $root 'assets/branding'
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256   # 20 and 40 are the small and large icon at 125 %
$smallBelow = 32

$edge = "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe" | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $edge) { throw 'Microsoft Edge was not found.' }

$work = Join-Path ([IO.Path]::GetTempPath()) ("owo-icon-" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $work | Out-Null
try {
  # All sizes on one transparent page, one below the other; cut apart afterwards.
  $y = 0; $places = @(); $html = '<style>body{margin:0}img{position:absolute;left:0}</style>'
  foreach ($size in @(512) + $sizes) {
    $svg = if ($size -lt $smallBelow) { 'app-icon-small.svg' } else { 'app-icon.svg' }
    $html += "<img src=`"$(([Uri](Join-Path $brand $svg)).AbsoluteUri)`" width=$size height=$size style=`"top:${y}px`">"
    $places += , @($size, $y); $y += $size + 8
  }
  Set-Content (Join-Path $work 'page.html') $html -Encoding utf8
  $shot = Join-Path $work 'page.png'
  $arguments = '--headless=new', '--disable-gpu', '--hide-scrollbars', '--force-device-scale-factor=1', '--default-background-color=00000000', '--allow-file-access-from-files',
    "--user-data-dir=`"$work\profile`"", "--window-size=600,$y", "--screenshot=`"$shot`"", "`"$(([Uri](Join-Path $work 'page.html')).AbsoluteUri)`""
  Start-Process $edge $arguments -Wait
  for ($i = 0; $i -lt 50 -and -not (Test-Path $shot); $i++) { Start-Sleep -Milliseconds 200 }
  if (-not (Test-Path $shot)) { throw 'Edge did not render the icon.' }

  $page = [Drawing.Bitmap]::FromFile($shot)
  $frames = @()
  foreach ($place in $places) {
    $size, $top = $place
    $cut = $page.Clone([Drawing.Rectangle]::new(0, $top, $size, $size), [Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $stream = [IO.MemoryStream]::new(); $cut.Save($stream, [Drawing.Imaging.ImageFormat]::Png); $cut.Dispose()
    if ($size -eq 512) { [IO.File]::WriteAllBytes((Join-Path $brand 'app-icon.png'), $stream.ToArray()) } else { $frames += , @($size, $stream.ToArray()) }
  }
  $page.Dispose()

  # ICONDIR, one ICONDIRENTRY per size, then the PNGs. A size of 256 is written as 0.
  $ico = [IO.MemoryStream]::new(); $w = [IO.BinaryWriter]::new($ico)
  $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$frames.Count)
  $offset = 6 + 16 * $frames.Count
  foreach ($f in $frames) {
    $w.Write([byte]($f[0] % 256)); $w.Write([byte]($f[0] % 256)); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$f[1].Length); $w.Write([uint32]$offset); $offset += $f[1].Length
  }
  foreach ($f in $frames) { $w.Write([byte[]]$f[1]) }
  [IO.File]::WriteAllBytes((Join-Path $root 'src/OwOWinDeployer.App/app.ico'), $ico.ToArray())
  Write-Host "Icon built: $($sizes -join ', ') px, $([Math]::Round($ico.Length / 1KB)) KB"
}
finally { Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue }
