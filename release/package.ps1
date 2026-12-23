param([Parameter(Mandatory=$true)][version]$Version)
$ErrorActionPreference='Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)
if ($Version.Build -lt 0) {throw "Expected major.minor.patch"}
$stage=Join-Path $PWD '.pack/payload'
Get-ChildItem '.pack' -Directory -Filter 'previous-*' -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
if(Test-Path $stage){Remove-Item -LiteralPath $stage -Recurse -Force}
New-Item -ItemType Directory -Force "$stage/web/assets" | Out-Null
if(!(Test-Path .pack/obfuscar/tools/Obfuscar.Console.exe)){
 Invoke-WebRequest 'https://api.nuget.org/v3-flatcontainer/obfuscar/2.2.38/obfuscar.2.2.38.nupkg' -OutFile .pack/obfuscar.zip
 if((Get-FileHash .pack/obfuscar.zip).Hash -ne 'B4C90A7CBA01D2B86B85B2F3B285B63E09731B3030F7E9FE7CFC6297F9B720FA'){throw "Unexpected Obfuscar package"}
 Expand-Archive .pack/obfuscar.zip .pack/obfuscar
}
if(!(Test-Path .pack/node_modules/terser/bin/terser)){
 Copy-Item release/package*.json .pack/
 npm.cmd ci --prefix .pack --ignore-scripts --no-fund --no-audit
 if($LASTEXITCODE){throw "Terser unavailable"}
}
& .\build.ps1
& .\.pack\obfuscar\tools\Obfuscar.Console.exe -s release/obfuscar.xml
if($LASTEXITCODE){throw 'Obfuscation failed'}
Copy-Item '.pack/obfuscated/Haru Launcher.exe',Microsoft.Web.WebView2.Core.dll,Microsoft.Web.WebView2.WinForms.dll,WebView2Loader.dll,release/WebView2-LICENSE.txt,release/WebView2-NOTICE.txt $stage
Copy-Item web/index.html,web/style.css "$stage/web"
Copy-Item web/assets/apple-*.mp3,web/assets/haru-apple.png,web/assets/photo-*.jpg,web/assets/bite-*.png,web/assets/six-apples.png,web/assets/vice.png,web/assets/intro.mp4 "$stage/web/assets"
if(Test-Path web/assets/fonts){Copy-Item web/assets/fonts "$stage/web/assets/fonts" -Recurse}
if(Test-Path web/achievements){Copy-Item web/achievements "$stage/web/achievements" -Recurse}
if(Test-Path saves/presets){New-Item -ItemType Directory -Force "$stage/saves" | Out-Null; Copy-Item saves/presets "$stage/saves/presets" -Recurse}
New-Item -ItemType Directory -Force cache,"$stage/cache" | Out-Null
$baselineAssets = @(
  @{ Name='gta6-discord-rpc-windows-x64.zip'; Url='https://github.com/michaelpopi1/GTA-VI-Rich-Presence/releases/download/v1.0.3/gta6-discord-rpc-windows-x64.zip'; Hash='424FAE862FD7728A711862CBC1F115865AECCDED70ADE9C4EEDAB1DBDD9872A1' },
  @{ Name='VISE-Runner-Bundle-0.9.5-windows-x64.zip'; Url='https://github.com/letilav0/VISE/releases/download/v0.9.5/VISE-Runner-Bundle-0.9.5-windows-x64.zip'; Hash='D4295E512904354BD1932D01A71EA2CD91A9FD6718635E68794F2C75E584622E' },
  @{ Name='ViceCrash-v1.2.0-win64.zip'; Url='https://github.com/PEVsufferer/ViceCrash/releases/download/v1.2.0/ViceCrash-v1.2.0-win64.zip'; Hash='65CDF5E0C396DB177FBA241D058F922E73400C643BB80134884D17F1C7243826' }
)
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
foreach ($a in $baselineAssets) {
  $cacheFile = Join-Path 'cache' $a.Name
  if (!(Test-Path -LiteralPath $cacheFile) -or (Get-FileHash -LiteralPath $cacheFile -Algorithm SHA256).Hash -ne $a.Hash) {
    Invoke-WebRequest -Uri $a.Url -OutFile $cacheFile -UseBasicParsing
    if ((Get-FileHash -LiteralPath $cacheFile -Algorithm SHA256).Hash -ne $a.Hash) { throw "Unexpected baseline asset SHA-256: $($a.Name)" }
  }
  Copy-Item -LiteralPath $cacheFile -Destination "$stage/cache/$($a.Name)" -Force
}
if(Test-Path -LiteralPath 'cache/corote-win64.zip'){
  Copy-Item -LiteralPath 'cache/corote-win64.zip' -Destination "$stage/cache/corote-win64.zip" -Force
  if(Test-Path -LiteralPath 'cache/corote.version'){
    Copy-Item -LiteralPath 'cache/corote.version' -Destination "$stage/cache/corote.version" -Force
  }
}
foreach($file in 'app.js','language.js','appearance.js','keys.js','essentials.js','setup.js','start.js','ports.js','pt.js','trainer.js'){
 node .pack/node_modules/terser/bin/terser "web/$file" -c -m -o "$stage/web/$file"
 if($LASTEXITCODE){throw "Minification failed: $file"}
 node --check "$stage/web/$file"
 if($LASTEXITCODE){throw "JS syntax: $file"}
}
$Version.ToString() | Set-Content "$stage/haru.version" -Encoding ascii
"[Build]`nVersion=$Version" | Set-Content .pack/version.ini -Encoding ascii
& "$HOME\AppData\Local\Programs\Inno Setup 6\ISCC.exe" /Qp release/Haru.iss
if($LASTEXITCODE){throw 'Installer failed'}
Get-FileHash SixApplesLauncherSetup.exe


