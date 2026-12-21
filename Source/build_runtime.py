"""Build the private offline worker runtime using an existing CPython installation on Windows."""
from pathlib import Path
from importlib.metadata import version
import argparse
import sys
import sysconfig
import shutil
import zipfile
import os
import platform

if sys.platform != 'win32' or sys.version_info[:2] != (3,12) or sys.maxsize < 2**32 or platform.machine() != 'AMD64':
    raise SystemExit('Use 64-bit CPython 3.12 on Windows.')
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--destination', type=Path, default=Path(__file__).resolve().parents[1] / 'runtime')
parser.add_argument('--release', action='store_true', help='Omit developer dependencies and optional extensions.')
args = parser.parse_args()
src = Path(sys.base_prefix)
dest = args.destination.resolve()
if src == dest or dest in src.parents or dest == Path(sys.prefix) or dest.is_relative_to(src/'Lib'):
    raise SystemExit('Build outside the source interpreter and its libraries.')
dest.mkdir(parents=True, exist_ok=True)
def copy(p,r=None):
    target = dest / (r if r is not None else p.relative_to(src))
    target.parent.mkdir(exist_ok=True,parents=True)
    shutil.copyfile(p, target)

for n in ('python.exe','python3.dll','python312.dll','vcruntime140.dll','vcruntime140_1.dll','LICENSE.txt'):
    copy(src/n)
for n in ('_overlapped.pyd','_asyncio.pyd','_bz2.pyd','_ctypes.pyd','libffi-8.dll','_decimal.pyd','_elementtree.pyd','_lzma.pyd','_multiprocessing.pyd','_queue.pyd','_socket.pyd','_uuid.pyd','_wmi.pyd','_zoneinfo.pyd','pyexpat.pyd','select.pyd','unicodedata.pyd'):
    if args.release and n in {'_overlapped.pyd','_asyncio.pyd','_multiprocessing.pyd','_zoneinfo.pyd'}:
        continue
    copy(src/'DLLs'/n)
(dest/'python312._pth').write_text('python312.zip\nDLLs\nLib\\site-packages\n.\n..\n',encoding='ascii')

omit = {'__pycache__','test','tests','idlelib','lib2to3','distutils','tkinter','ensurepip','turtledemo','venv','site-packages','sqlite3','pydoc_data','wsgiref','xmlrpc','dbm','curses','msilib','_pyrepl','__phello__'}
if args.release:
    omit.update({'asyncio','multiprocessing','zoneinfo','unittest','pydoc_data','idlelib'})
with zipfile.ZipFile(dest/'python312.zip','w',zipfile.ZIP_DEFLATED,compresslevel=9) as z:
    for folder,dirs,files in os.walk(src/'Lib'):
        dirs[:] = sorted(d for d in dirs if d not in omit)
        for f in sorted(files):
            if f.endswith('.py'):
                p=Path(folder)/f
                z.write(p,p.relative_to(src/'Lib'))

pkgs = Path(sysconfig.get_path('purelib'))
if dest.is_relative_to(pkgs):
    raise SystemExit('Do not copy packages inside the package directory.')
for package in ('PIL','numpy.libs','numpy'):
    if not (pkgs/package).is_dir():
        raise SystemExit(f'Missing {package}. Install requirements-build.txt first.')
    for folder,dirs,files in os.walk(pkgs/package):
        dirs[:] = sorted(d for d in dirs if d not in {'__pycache__','tests','testing_data','benchmarks','_examples','f2py','include'})
        if args.release and Path(folder) == pkgs/'numpy':
            dirs[:] = [d for d in dirs if d not in {'_pyinstaller','random','ma','fft','polynomial','testing','doc'}]
        for f in sorted(files):
            if not f.endswith(('.py','.pyd','.dll')): continue
            if args.release and f.split('.')[0] in {'_imagingft','_imagingmorph','conftest'}:
                continue
            if f.split('.')[0] in {'_avif','_imagingtk','_multiarray_tests','_operand_flag_tests','_rational_tests','_struct_ufunc_tests','_umath_tests','_simd'}:
                continue
            copy(Path(folder)/f, Path('Lib/site-packages') / (Path(folder)/f).relative_to(pkgs))
copy(pkgs/f'numpy-{version("numpy")}.dist-info'/'LICENSE.txt','numpy-LICENSE.txt')
copy(pkgs/f'pillow-{version("Pillow")}.dist-info'/'licenses'/'LICENSE','Pillow-LICENSE.txt')
(dest/'NOTICES.txt').write_text(f"""Private image processing runtime for Windows x64

This application uses the following software, including its bundled dependencies.
The complete license notices supplied by each package accompany this file.

CPython {platform.python_version()}    LICENSE.txt
NumPy {version("numpy")}    numpy-LICENSE.txt
Pillow {version("Pillow")}    Pillow-LICENSE.txt

The runtime uses an application-specific selection of files from these packages.
Python standard library modules are collected in python312.zip. The local search
path is set by python312._pth. The runtime omits development tools, documentation,
tests and optional modules unused by the application. Its included source and
binary files have not been changed. The worker requires no system installation.
""",encoding='utf-8')
files=[p for p in dest.rglob('*') if p.is_file()]
print('Runtime files',len(files),'total bytes',sum(p.stat().st_size for p in files))
