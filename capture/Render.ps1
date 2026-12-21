$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
$bin=Join-Path $root 'release\StickerSheetMaker'
$src=Join-Path $root 'Source'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$refs='/nologo','/optimize+','/codepage:65001','/platform:x64','/r:System.Drawing.dll','/r:System.Core.dll','/r:System.Windows.Forms.dll','/r:System.Web.Extensions.dll'
$cmd=(Select-String -LiteralPath (Join-Path $src 'Build.ps1') -SimpleMatch ' Main.cs ').Line
$files=$cmd.Split('"')[-1].Trim().Split(' ') | Where-Object {$_ -ne 'Settings.cs'}
$settings=Join-Path $bin 'Settings.cs'
[IO.File]::WriteAllText($settings,[IO.File]::ReadAllText("$src\Settings.cs").Replace('Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)','AppDomain.CurrentDomain.BaseDirectory'))
Copy-Item -LiteralPath "$bin\engine\sticker_native.dll" -Destination "$bin\sticker_native.dll"
Copy-Item -LiteralPath "$PSScriptRoot\birdsatthepark.webp" -Destination "$bin\Examples\birdsatthepark.webp"
Copy-Item -LiteralPath "$PSScriptRoot\sample-logo.png" -Destination "$bin\sample-logo.png"
New-Item -Path "$bin\gallery" -ItemType Directory | Out-Null
Set-Location -LiteralPath $src
& $compiler @refs /main:StickerSheet.Gallery /target:exe /win32icon:Sticker.ico /win32manifest:app.manifest "/out:$bin\Render.exe" @files $settings "$PSScriptRoot\Render.cs"
if ($LASTEXITCODE) {throw 'Build failed'}
Set-Location -LiteralPath $bin
& .\Render.exe
if ($LASTEXITCODE) {throw 'Capture failed'}
Set-Location -LiteralPath $root
Copy-Item -LiteralPath "$bin\gallery" -Destination "$root\gallery" -Recurse
& "$PSScriptRoot\BuildPrintScreenshot.ps1" -Source $src -App $bin -Sheet "$bin\birdsatthepark.studio3" -Output "$root\gallery\print-and-cut.png"
