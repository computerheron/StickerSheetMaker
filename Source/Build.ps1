param([string]$Destination = (Split-Path -Parent $PSScriptRoot),
      [string]$RustCompiler = 'rustc', [switch]$UseBundledPacking)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
Push-Location -LiteralPath $PSScriptRoot
try {
    $engine = Join-Path $Destination 'engine'
    [void][System.IO.Directory]::CreateDirectory($engine)
    $dll = Join-Path $engine 'sticker_native.dll'
    if ($UseBundledPacking) {
        $bundled = (Resolve-Path -LiteralPath '..\engine\sticker_native.dll').Path
        if ([System.IO.Path]::GetFullPath($dll) -ne $bundled) {
            Copy-Item -LiteralPath $bundled -Destination $dll
        }
    } else {
        & $RustCompiler --edition=2021 -C opt-level=3 -C codegen-units=1 -C lto=fat -C strip=symbols --remap-path-prefix "$PSScriptRoot=Source" --crate-name sticker_native --crate-type=cdylib -o $dll Native.rs
        if ($LASTEXITCODE -ne 0) {throw 'Rust native library compilation failed'}
    }
    if (!(Test-Path -LiteralPath 'Sticker.ico')) {
        & $compiler /nologo /r:System.Drawing.dll /out:IconMaker.exe IconMaker.cs
        if ($LASTEXITCODE -ne 0) {throw "Icon compiler failed"}
        & .\IconMaker.exe Sticker.ico
        if ($LASTEXITCODE -ne 0) {throw "Icon creation failed"}
    }
    $target = Join-Path $Destination 'StickerSheetMaker.exe'
    & $compiler /nologo /codepage:65001 /platform:x64 /optimize+ /target:winexe /win32manifest:app.manifest /win32icon:Sticker.ico /r:System.Drawing.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll "/out:$target" Main.cs MixControls.cs QuantityQueue.cs Actions.cs AutoPreview.cs Engine.cs Preview.cs PreviewFrame.cs WindowMotion.cs EditDialog.cs EditEdges.cs EditView.cs EditPainting.cs LiveOffset.cs DragGuard.cs EditorValues.cs EditStore.cs Presets.cs StudioLauncher.cs SheetDelivery.cs CameoUsb.cs Settings.cs EditHost.cs RearLayout.cs LogoText.cs RearNative.cs RearActions.cs RearFiles.cs LayoutEditor.cs SheetList.cs
    if ($LASTEXITCODE -ne 0) {throw "Application compiler failed"}
    if (!(Test-Path -LiteralPath 'PrintCut.ico')) {
        & $compiler /nologo /codepage:65001 /r:System.Drawing.dll /r:System.Core.dll /out:PrintIconMaker.exe PrintIconMaker.cs
        if ($LASTEXITCODE -ne 0) {throw "Printer icon compiler failed"}
        & .\PrintIconMaker.exe PrintCut.ico
        if ($LASTEXITCODE -ne 0) {throw "Printer icon creation failed"}
    }
    $companion = Join-Path $Destination 'StickerPrintAndCut.exe'
    & $compiler /nologo /codepage:65001 /platform:x64 /optimize+ /target:winexe /win32manifest:print.manifest /win32icon:PrintCut.ico /r:System.Drawing.dll /r:System.Core.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:System.Management.dll /r:System.Security.dll "/out:$companion" WindowsPrintSettings.cs PrinterSetup.cs PrintWindow.cs PrintActions.cs PrintControls.cs PrintProject.cs StudioLines.cs StudioEditing.cs LineEditor.cs ProofCanvas.cs PreviewFrame.cs WindowMotion.cs PreviewDevices.cs StudioLauncher.cs SheetTabs.cs PreviewInstance.cs CameoUsb.cs CutJob.cs CameoProtocol.cs CutDialog.cs Registration.cs CalibrationDialog.cs RegistrationActions.cs SheetPrinter.cs PrintDialog.cs
    if ($LASTEXITCODE -ne 0) {throw "Print preview compiler failed"}
    Get-Item -LiteralPath $target,$companion | Select-Object Name, Length
} finally {
    Pop-Location
}
