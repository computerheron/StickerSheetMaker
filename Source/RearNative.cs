using System;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace StickerSheet {
    // Inches, top-left origin, clockwise degrees. The caller supplies the
    // mirrored outer silhouette. The texture always has positive scale.
    internal static class RearNative {
        [StructLayout(LayoutKind.Sequential)]
        struct Surface {
            internal IntPtr pixels;
            internal int width,height,stride;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int VersionFn();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int FitFn([In] PointF[] points,int count,double aspect,double degree,double clearance,out RectangleF rect);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int CutsFn([In] PointF[] points,int count,double basis,double degree,double dx,double dy,double overrun,[Out] PointF[] cuts);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int SpaceFn([In] PointF[] a,int na,[In] PointF[] b,int nb,double gap);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int DrawFn(ref Surface dst,ref Surface src,[In] PointF[] points,int count,ref RectangleF rect,
                            double degree,int tiled,double dpi,double clearance);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int ReduceFn(ref Surface dst,ref Surface src);

        // Pin the exact app-local DLL for the lifetime of the delegates.
        // The current directory can change when using file dialogs.
        static class Api {
            [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
            static extern IntPtr LoadLibraryW(string path);
            [DllImport("kernel32.dll", CharSet=CharSet.Ansi, ExactSpelling=true)]
            static extern IntPtr GetProcAddress(IntPtr module,string name);

            static readonly IntPtr module;
            internal static readonly FitFn fit;
            internal static readonly CutsFn cuts;
            internal static readonly SpaceFn spaced;
            internal static readonly DrawFn draw;
            internal static readonly ReduceFn reduce;

            static T Bind<T>(string name) where T:class {
                IntPtr address=GetProcAddress(module,"ssm_rear_"+name);
                if(address==IntPtr.Zero)throw new EntryPointNotFoundException("Missing rear engine function: "+name);
                return Marshal.GetDelegateForFunctionPointer(address,typeof(T)) as T;
            }
            static Api() {
                const string file="sticker_native.dll";
                string root=AppDomain.CurrentDomain.BaseDirectory;
                string path=Path.Combine(root,"engine",file);
                if(!File.Exists(path))path=Path.Combine(root,file);
                module=LoadLibraryW(path);
                if(module==IntPtr.Zero)throw new DllNotFoundException("Cannot load "+path+" (Windows error "+Marshal.GetLastWin32Error()+")");
                if(Bind<VersionFn>("abi")()!=1)throw new InvalidDataException("Unsupported rear engine version.");
                fit=Bind<FitFn>("fit");
                cuts=Bind<CutsFn>("cuts");
                spaced=Bind<SpaceFn>("spaced");
                draw=Bind<DrawFn>("draw");
                reduce=Bind<ReduceFn>("reduce");
            }
        }

        static int Count(PointF[] p) {
            if(p==null || p.Length<3)throw new ArgumentException("A sticker needs an outer outline.");
            return p.Length;
        }
        static void Check(int result) {
            if(result!=1)throw new InvalidDataException("Cannot process the rear outline or bitmap. Check its size and geometry.");
        }
        internal static RectangleF Fit(PointF[] polygon,double aspect,double degrees,double clearance) {
            RectangleF rect;
            Check(Api.fit(polygon,Count(polygon),aspect,degrees,clearance,out rect));
            return rect;
        }
        internal static PointF[] Cuts(PointF[] polygon,double baseDegrees,double rotation,double shiftX,double shiftY,double overrun) {
            var cuts=new PointF[4];
            Check(Api.cuts(polygon,Count(polygon),baseDegrees,rotation,shiftX,shiftY,overrun,cuts));
            return cuts;
        }
        internal static bool Spaced(PointF[] a,PointF[] b,double gap) {
            int result=Api.spaced(a,Count(a),b,Count(b),gap);
            if(result<0)Check(result);
            return result==1;
        }
        internal static void Draw(Bitmap page,Bitmap logo,PointF[] polygon,RectangleF rect,double degrees,bool tile,
                                  double dpi,double tileClearance=0) {
            using(var painter=new Painter(page,dpi))painter.Draw(logo,polygon,rect,degrees,tile,tileClearance);
        }

        sealed class Locked : IDisposable {
            readonly Bitmap bitmap;
            readonly bool owned;
            BitmapData data;
            internal Surface image;
            internal Locked(Bitmap bitmap,bool write,bool owned) {
                this.bitmap=bitmap;
                this.owned=owned;
                try {
                    var bounds=new Rectangle(0,0,bitmap.Width,bitmap.Height);
                    data=bitmap.LockBits(bounds,write?ImageLockMode.ReadWrite:ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
                    image=new Surface {pixels=data.Scan0,width=data.Width,height=data.Height,stride=data.Stride};
                } catch {
                    if(owned)bitmap.Dispose();
                    throw;
                }
            }
            public void Dispose() {
                if(data==null)return;
                try { bitmap.UnlockBits(data); } finally {
                    data=null;
                    if(owned)bitmap.Dispose();
                }
            }
        }

        // One painter per frame. Lock the page and each source just once.
        // Keep a per-image mip chain to anti-alias large logos on tiny
        // stickers without resampling the full source on every copy.
        internal sealed class Painter : IDisposable {
            readonly double dpi;
            Locked page;
            readonly Dictionary<Bitmap,List<Locked>> sources=new Dictionary<Bitmap,List<Locked>>();
            internal Painter(Bitmap page,double dpi) {
                if(!(dpi>0 && dpi<=9600))throw new ArgumentOutOfRangeException("dpi");
                this.dpi=dpi;
                this.page=new Locked(page,true,false);
            }
            Locked Source(Bitmap logo,double w,double h) {
                List<Locked> levels;
                if(!sources.TryGetValue(logo,out levels)) {
                    levels=new List<Locked>{new Locked(logo,false,false)};
                    sources.Add(logo,levels);
                }
                for(int i=0;;i++) {
                    Locked src=levels[i];
                    int sw=src.image.width,sh=src.image.height;
                    if((sw<=w*2.0 || sw<=1) && (sh<=h*2.0 || sh<=1))return src;
                    if(i+1<levels.Count)continue;
                    var bitmap=new Bitmap((sw+1)/2,(sh+1)/2,PixelFormat.Format32bppPArgb);
                    var dst=new Locked(bitmap,true,true);
                    levels.Add(dst);
                    Check(Api.reduce(ref dst.image,ref src.image));
                }
            }
            internal void Draw(Bitmap logo,PointF[] polygon,RectangleF rect,double degrees,bool tile,double tileClearance=0) {
                if(page==null)throw new ObjectDisposedException("Painter");
                if(rect.Width==0 || rect.Height==0)return;
                int n=Count(polygon);
                var src=Source(logo,rect.Width*dpi,rect.Height*dpi);
                Check(Api.draw(ref page.image,ref src.image,polygon,n,ref rect,degrees,tile?1:0,dpi,tileClearance));
            }
            public void Dispose() {
                if(page==null)return;
                try {
                    foreach(var levels in sources.Values)foreach(var source in levels)source.Dispose();
                    sources.Clear();
                } finally {
                    page.Dispose();
                    page=null;
                }
            }
        }
    }
}
