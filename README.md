# Sticker Sheet Maker

Build sticker sheets from PNG or WebP artwork on Windows x64. Arrange copies, edit contour cuts, and place readable logos on the reverse. The companion app opens the resulting Silhouette Studio projects for print preview and USB cutting.

**Prerelease** · Sheet Maker 0.9.14 · Print and Cut 0.8.2

[Screenshots](#screenshots) · [GNU GPL v3.0 or later](#license)

## Use the Windows package

Extract the entire Windows ZIP into a writable folder. Run **StickerSheetMaker.exe** and drop in artwork or open **Examples/Log_off2.png**. Both applications run offline with the packaged runtime. Keep the two executables, engine, runtime and Examples together.

- [Quick start](QuickStart.txt) covers a first sheet.
- [User guide](Readme.txt) covers registration, calibration, paper size, back artwork and device settings.

In **Edit → Sheet**, Delete removes selected copies with their backs. In **Edit → Back**, Delete clears the highlighted logos or blue cut pairs while keeping the front artwork. Ctrl+Z restores the change. Choose **Apply** to keep it or **Cancel** to discard the draft.

## Screenshots

The bundled `Log_off2.png` example fits 16 stickers on a 12 × 12 inch sheet at the default 2.5-inch size.

![Sticker Sheet Maker showing the sample artwork with red inner and blue outer cut lines beside the size and spacing controls](docs/screenshots/sheet-maker.webp)

| Sticker · Refine the cut lines | Sheet · Arrange copies |
| --- | --- |
| ![Close-up of the two outlines with brush and smoothing controls](docs/screenshots/sticker.webp) | ![Four rows of four stickers with one copy selected and its rotation handle visible](docs/screenshots/sheet.webp) |

| Back · Position logos and rear cuts | Print and Cut · Check the sheet and cut settings |
| --- | --- |
| ![Reverse side of the sheet with a readable logo between two blue cut lines on each backing](docs/screenshots/back.webp) | ![Sheet preview with four registration marks and separate force, speed and pass settings for each cut](docs/screenshots/print-and-cut.webp) |

The back view uses a sample logo. The printer and cutter shown in Print and Cut are simulated.

## Build from source

Use Windows 10 or 11 x64, PowerShell 7, the .NET Framework 4.x x64 C# compiler, 64-bit CPython 3.12 and a Windows x64 Rust toolchain. The tested Rust target is `x86_64-pc-windows-gnu`. The native library has no external crate dependencies.

Run these commands from the repository root in PowerShell.

~~~powershell
py -3.12 -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r requirements-build.txt
.\.venv\Scripts\python.exe -B Source\build_runtime.py
.\Source\Build.ps1
~~~

The build creates two executables in the project root and one native DLL in the engine folder. For subsequent C# changes, run `.\Source\Build.ps1 -UseBundledPacking` to reuse the compiled DLL.

## Package the Windows release

Run this command from the project root after building both programs.

~~~powershell
.\.venv\Scripts\python.exe -B Source\package_release.py
~~~

The packaging script creates **dist/StickerSheetMaker.zip** with a fresh portable runtime. It verifies every archive entry against the files prepared for release. Supply **--seven-zip** followed by the path to 7z.exe for stronger Windows-compatible ZIP compression.

Keep Windows binaries and runtime files in the downloadable release. The source tree includes calibration targets and [technical notes](Source/Development.txt). Personal edits, local artwork and generated projects stay out of version control.

For a GitHub release, build from a clean checkout of the release commit. Run the following command from that same checkout after packaging. Attach both ZIPs to the same release so users can download the matching source and build scripts alongside the Windows package.

~~~powershell
git archive --format=zip --prefix=StickerSheetMaker/ --output=dist/StickerSheetMaker-Source.zip HEAD
~~~

## License

Copyright (C) 2026 Sticker Sheet Maker contributors

You may redistribute and modify Sticker Sheet Maker, Sticker Print and Cut, and the original code and build scripts in this repository under the [GNU General Public License](LICENSE) as published by the Free Software Foundation, version 3 or, at your option, any later version (`GPL-3.0-or-later`). Both programs come without warranty. See [LICENSE](LICENSE) for the full terms.

### Artwork

The software license excludes the sample artwork in `Examples/Log_off2.png`. Rights remain with the respective creators or rights holders. The software license grants no permission to reuse that image.

### Third-party software

Python, NumPy and Pillow notices accompany the runtime. Rust and toolchain notices are in [Source/Packing/licenses](Source/Packing/licenses) and ship with the Windows package. These notices apply to the bundled components.
