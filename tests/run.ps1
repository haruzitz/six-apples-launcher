$ErrorActionPreference = "Stop"
if (Get-Process -Name 'vodka*','larp*' -ErrorAction SilentlyContinue) { throw "Close the game first" }
$root = Split-Path $PSScriptRoot
$work = New-Item -ItemType Directory -Path (Join-Path $env:TEMP ("Haru test " + [Guid]::NewGuid().ToString("N")))
$work = $work.FullName
$exe = Join-Path $work "Haru Launcher.exe"
Copy-Item -LiteralPath (Join-Path $root "Haru Launcher.exe") -Destination $exe
New-Item -ItemType Directory -Force (Join-Path $work "saves\presets"),(Join-Path $work "cache"),(Join-Path $work "web\achievements") | Out-Null
Copy-Item -LiteralPath (Join-Path $root "saves\presets\prologo.zip") -Destination (Join-Path $work "saves\presets\prologo.zip")
Copy-Item -LiteralPath (Join-Path $root "saves\presets\prologo-reforma-casa.zip") -Destination (Join-Path $work "saves\presets\prologo-reforma-casa.zip")
if (Test-Path -LiteralPath (Join-Path $root "web\achievements")) {
  Copy-Item -Path (Join-Path $root "web\achievements\*") -Destination (Join-Path $work "web\achievements") -Force
}
foreach ($zip in 'gta6-discord-rpc-windows-x64.zip','VISE-Runner-Bundle-0.7.1-windows-x64.zip','ViceCrash-v1.2.0-win64.zip') {
  $srcZip = Join-Path $root ("cache\" + $zip)
  if (Test-Path -LiteralPath $srcZip) { Copy-Item -LiteralPath $srcZip -Destination (Join-Path $work ("cache\" + $zip)) -Force }
}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$work\ProfileTests.exe" "/r:$exe" "/r:System.IO.Compression.FileSystem.dll" "$PSScriptRoot\ProfileTests.cs"
if ($LASTEXITCODE) { throw "Smoke build failed" }
if (Get-Process -Name 'vodka*','larp*' -ErrorAction SilentlyContinue) { throw "Close the game first" }
$env:HARU_TEST_ALLOW_HOST_GAME = '1'
if ($env:HARU_MIGRATION_TEST -ne '1') {
  $env:HARU_MIGRATION_TEST = '1'
  try {
    & $PSCommandPath
    if ($LASTEXITCODE) { throw "Migration tests failed" }
  } finally { Remove-Item Env:HARU_MIGRATION_TEST }
}
& "$work\ProfileTests.exe"
if ($LASTEXITCODE) { throw "Smoke failed ($work)" }
