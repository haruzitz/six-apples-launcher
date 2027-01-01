$ErrorActionPreference = "Stop"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) { throw "csc.exe nao encontrado em $csc" }

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src  = "$root\src"
$libs = "$root\libs"

$sources = @(
  "$src\Util.cs",
  "$src\Hardware.cs",
  "$src\Catalog.cs",
  "$src\Downloads.cs",
  "$src\Mods.cs",
  "$src\SixMods.cs",
  "$src\ViexMods.cs",
  "$src\Saves.cs",
  "$src\Settings.cs",
  "$src\Optimizer.cs",
  "$src\PipelineProcess.cs",
  "$src\Workspace.cs",
  "$src\Migration.cs",
  "$src\LocalMods.cs",
  "$src\Achievements.cs",
  "$src\Trainer.cs",
  "$src\Kelvaroq.cs",
  "$src\Builds.cs",
  "$src\Cnf.cs",
  "$src\GameRoot.cs",
  "$src\Kziox.cs",
  "$src\Benchmark.cs",
  "$src\Updates.cs",
  "$src\Essentials.cs",
  "$src\TrueKeys.cs",
  "$src\LiveSync.cs",
  "$src\Server.cs",
  "$src\GameSetup.cs",
  "$src\AppUpdate.cs",
  "$src\Diagnostics.cs",
  "$src\Program.cs"
)

$refs = @(
  "/r:System.Core.dll",
  "/r:System.Drawing.dll",
  "/r:System.Management.dll",
  "/r:System.Web.Extensions.dll",
  "/r:System.IO.Compression.dll",
  "/r:System.IO.Compression.FileSystem.dll",
  "/r:System.Windows.Forms.dll",
  "/r:$libs\Microsoft.Web.WebView2.Core.dll",
  "/r:$libs\Microsoft.Web.WebView2.WinForms.dll"
)

$output = Join-Path $root "Haru Launcher.exe"
Write-Host "Encerrando instancias deste launcher..."
foreach ($name in "Haru Launcher", "HaruLauncher", "HaruLauncher-Atualizado", "HaruLauncher-Console") {
  $path = Join-Path $root "$name.exe"
  foreach ($process in (Get-Process -Name $name -ErrorAction SilentlyContinue)) {
    if ($process.Path -eq $path) {
      Stop-Process -InputObject $process -Force
      if (!$process.WaitForExit(5000)) { throw "O launcher ainda está aberto." }
    }
  }
}

Write-Host "Compilando HARU LAUNCHER..."
& $csc /nologo /target:winexe /optimize+ /debug- /platform:anycpu /win32icon:"$root\web\assets\haru.ico" "/resource:$root\web\assets\haru.ico,Haru.AppIcon" "/resource:$root\release\public.xml,Haru.PublicKey" /out:"$output" $refs $sources
if ($LASTEXITCODE -ne 0) { throw "Falha ao compilar HaruLauncher.exe" }

Write-Host "Copiando runtime WebView2..."
foreach ($dll in "Microsoft.Web.WebView2.Core.dll", "Microsoft.Web.WebView2.WinForms.dll") {
  $source = Join-Path $libs $dll
  $destination = Join-Path $root $dll
  if (!(Test-Path -LiteralPath $destination) -or
      (Get-FileHash -LiteralPath $source).Hash -ne (Get-FileHash -LiteralPath $destination).Hash) {
    Copy-Item -LiteralPath $source -Destination $destination -Force
  }
}
if (Test-Path "$root\WebView2Loader.dll") { Write-Host "WebView2Loader.dll ja presente." }

if (-not ('HaruIconRefresh' -as [type])) {
  Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class HaruIconRefresh {
  [DllImport("shell32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
  public static extern void SHChangeNotify(int evt, uint flags, string path, IntPtr unused);
}
'@
}
# SHCNE_UPDATEITEM with SHCNF_PATHW | SHCNF_FLUSH
[HaruIconRefresh]::SHChangeNotify(0x2000, 0x1005, $output, [IntPtr]::Zero)
Write-Host "Compilacao concluida."
Get-Item $output | Select-Object Name, Length, LastWriteTime | Format-Table -AutoSize

