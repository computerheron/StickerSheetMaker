"""Create a portable Windows release from compiled binaries and a fresh runtime."""
import argparse
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import zipfile


ROOT = Path(__file__).resolve().parents[1]
APP = "StickerSheetMaker"
FILES = (
    "StickerSheetMaker.exe", "StickerPrintAndCut.exe", "LICENSE", "Readme.txt", "QuickStart.txt",
    "Examples/Log_off2.png", "Examples/Registration-Check-Letter.studio3",
    "Examples/Registration-Check.studio3", "engine/sticker_native.dll",
)


def stage(folder):
    def copy(rel, target=None):
        source = ROOT / rel
        if not source.is_file() or not source.resolve().is_relative_to(ROOT):
            raise SystemExit(f"Missing or external release input: {rel}")
        dest = folder / (target or rel)
        dest.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(source, dest)

    for rel in FILES:
        copy(rel)
    for path in (ROOT / "engine").glob("*.py"):
        copy(path.relative_to(ROOT))
    notices = ROOT / "Source" / "Packing" / "licenses"
    for name in ("Apache-2.0.txt", "COPYRIGHT-library.html", "GCC-exception-3.1.txt",
                 "GPL-3.0-or-later.txt", "MIT.txt"):
        copy(notices / name, Path("licenses/Rust") / name)
    subprocess.run([sys.executable, "-B", str(ROOT / "Source/build_runtime.py"),
                    "--release", "--destination", str(folder / "runtime")], check=True)


def package(output, seven_zip):
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="build-", dir=output.parent) as temp:
        folder = Path(temp) / APP
        stage(folder)
        archive = Path(temp) / output.name
        files = {p.relative_to(temp).as_posix(): p for p in folder.rglob("*") if p.is_file()}
        if seven_zip:
            # Keep the standard Deflate format supported by Windows Explorer.
            subprocess.run([seven_zip, "a", "-tzip", "-mm=Deflate", "-mx=9", "-mfb=258",
                            "-mpass=12", "-mtc=off", "-mta=off", str(archive), APP],
                           cwd=temp, check=True)
        else:
            with zipfile.ZipFile(archive, "x", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
                for name in sorted(files):
                    z.write(files[name], name)
        with zipfile.ZipFile(archive) as z:
            names = [x.filename for x in z.infolist() if not x.is_dir()]
            if len(names) != len(files) or set(names) != set(files):
                raise RuntimeError("Archive manifest differs from the prepared files")
            for name, path in files.items():
                if z.read(name) != path.read_bytes():
                    raise RuntimeError(f"Archive verification failed: {name}")
        archive.replace(output)
    print(f"{output.name}: {len(files)} files, {output.stat().st_size:,} bytes")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=ROOT / "dist" / (APP + ".zip"))
    parser.add_argument("--seven-zip", type=Path, help="Optional local 7z.exe for maximum Deflate compression")
    args = parser.parse_args()
    if args.output.suffix.lower() != ".zip":
        parser.error("--output must name a ZIP file")
    package(args.output.resolve(), args.seven_zip.resolve() if args.seven_zip else None)
