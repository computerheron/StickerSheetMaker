# Point Source at the folder containing Build.ps1, App at the isolated app
# directory containing the engine and runtime folders, and Sheet at a generated
# front .studio3 sheet. All runtime files and output stay in scratch.
param(
    [Parameter(Mandatory=$true)][string]$Source,
    [Parameter(Mandatory=$true)][string]$App,
    [string]$Sheet='birdsatthepark.studio3',
    [string]$Output='print-and-cut.png'
)
$ErrorActionPreference='Stop'
$src=(Resolve-Path -LiteralPath $Source).Path
$appRoot=(Resolve-Path -LiteralPath $App).Path
$inputFile=(Resolve-Path -LiteralPath $Sheet).Path
$outputFile=[System.IO.Path]::GetFullPath($Output)
$docs=Join-Path $appRoot 'screenshot-support'
[void][IO.Directory]::CreateDirectory($docs)
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$line=@(Get-Content -LiteralPath (Join-Path $src 'Build.ps1') | Where-Object {$_.Contains(' WindowsPrintSettings.cs ')})
if($line.Count -ne 1){throw 'Unable to identify Print and Cut sources in Build.ps1.'}
$files=$line[0].Substring($line[0].IndexOf('WindowsPrintSettings.cs')).Trim().Split(' ')
if ($files -notcontains 'CameoUsb.cs' -or $files -notcontains 'PreviewDevices.cs'){throw 'Unexpected device sources.'}
$sources=foreach ($file in $files) {
    if ($file -in 'CameoUsb.cs','PreviewDevices.cs'){continue}
    if ($file -notmatch '^\w+\.cs$'){throw "Unexpected item $file"}
    $path=Join-Path $src $file
    if ($file -in 'Registration.cs','WindowsPrintSettings.cs') {
        $body=[System.IO.File]::ReadAllText($path)
        $path=Join-Path $docs $file
        $target='Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)'
        if(!$body.Contains($target)){throw "Update profile isolation for $file"}
        [System.IO.File]::WriteAllText($path,$body.Replace($target,'AppDomain.CurrentDomain.BaseDirectory'))
    }
    $path
}
$exe=Join-Path $appRoot 'PrintScreenshot.exe'
$harness=Join-Path $PSScriptRoot 'PrintScreenshot.cs'
Push-Location -LiteralPath $src
try {
    & $compiler /nologo /codepage:65001 /target:exe /main:StickerSheet.ProofWindow /platform:x64 /win32manifest:print.manifest /win32icon:PrintCut.ico /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll /r:System.Web.Extensions.dll /r:System.Management.dll /r:System.Security.dll "/out:$exe" @sources $harness
    if($LASTEXITCODE){throw "Screenshot compilation failed"}
    Set-Location -LiteralPath $appRoot
    & $exe $inputFile $outputFile
    if($LASTEXITCODE -or !(Test-Path -LiteralPath $outputFile)){throw "Print and Cut preview failed ($LASTEXITCODE)"}
} finally { Pop-Location }
