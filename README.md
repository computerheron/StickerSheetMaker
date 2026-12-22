# Sticker Sheet Maker

**[Download for Windows 10 and 11 (64-bit ZIP)](https://github.com/computerheron/StickerSheetMaker/releases/download/v0.9.17/StickerSheetMaker.zip)** · [Prerelease notes](https://github.com/computerheron/StickerSheetMaker/releases/tag/v0.9.17)

Build sticker sheets from PNG, WebP or JPEG artwork on Windows x64. Arrange copies, edit contour cuts, and place readable logos on the reverse. The companion app opens the resulting Silhouette Studio projects for print preview and USB cutting.

**Prerelease** · Sheet Maker 0.9.17 · Print and Cut 0.8.4

[Screenshots](#screenshots) · [GNU GPL v3.0 or later](#license)

## Use the Windows package

Extract the entire Windows ZIP into a writable folder. Run **StickerSheetMaker.exe** and drop in your artwork. To follow the screenshots, save [birdsatthepark.webp](Examples/birdsatthepark.webp?raw=true) and open it in Sheet Maker.

Both applications run offline. Keep the two executables and the `engine`, `runtime` and `Examples` folders together.

- [Quick start](QuickStart.txt) covers a first sheet.
- [User guide](Readme.txt) covers registration, calibration, paper size, back artwork and device settings.

Choose **Edge Detection** before importing artwork or open **Edit → Sticker** to adjust a loaded design. Increase **Aggression** to remove more background or shadow. Lower it to protect fine details. The preview updates automatically, including detached pieces and interior gaps. Each detection pass smooths the cut lines using **Smoothness**, which defaults to 100. Choose **Apply** to keep the result for every copy of that design.

The first sheet uses one copy per file. Use **+**, **Max** or **Equal Fill** for more. **Include** and **Exclude** update the cuts when you release the brush. **Erase** removes artwork from the print and leaves the cut lines in place. **Smooth** softens the unlocked lines under the brush. In **Rear Logos**, choose **Add Text** to make a text logo or add a caption below an image. The group fits each sticker automatically.

In **Edit → Sheet**, click a name to select matching stickers. Use the quantity buttons to add or remove copies. Drag a corner of the dotted selection box to resize the group. Delete removes selected copies with their backs.

In **Edit → Back**, Delete clears the highlighted logos or blue cut pairs while keeping the front artwork. Ctrl+Z restores the change. Choose **Apply** to keep it or **Cancel** to discard the draft.

## Screenshots

These screenshots show version 0.9.14 with the original generated cut paths. To try the same layout in 0.9.17, open the bird image, set **Overall size** to **2.5 inches** and **Smoothness** to **100**, then choose **Max** on a 12 × 12 inch sheet.

![Sticker Sheet Maker showing the bird sticker with red inner and blue outer cut lines beside the size and spacing controls](docs/screenshots/sheet-maker.webp)

| Sticker · Check the outlines | Sheet · Arrange copies |
| --- | --- |
| ![Red and blue outlines around the bird’s feathers, beak and microphone at Smoothness 100](docs/screenshots/sticker.webp) | ![18 bird stickers arranged at different angles with one copy selected](docs/screenshots/sheet.webp) |

| Back · Position a logo | Print and Cut · Check the sheet and cut settings |
| --- | --- |
| ![Back view showing a blue heron next to the words “sample logo” inside the sticker outline](docs/screenshots/back.webp) | ![Sheet preview with four registration marks and separate force, speed and pass settings for each cut](docs/screenshots/print-and-cut.webp) |

The printer and cutter shown in Print and Cut are simulated.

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

The software license excludes the sample artwork in `Examples/Log_off2.png` and `Examples/birdsatthepark.webp`, including its appearance in the screenshots. Rights remain with the respective creators or rights holders.

### Third-party software

Python, NumPy and Pillow notices accompany the runtime. Rust and toolchain notices are in [Source/Packing/licenses](Source/Packing/licenses) and ship with the Windows package. These notices apply to the bundled components.
