using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace StickerSheet {
    internal sealed class SheetPrinter {
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct DocInfo {
            internal int Size;
            [MarshalAs(UnmanagedType.LPWStr)]internal string Title;
            internal IntPtr Output,DataType;
            internal uint Type;
        }
        [StructLayout(LayoutKind.Sequential)]
        internal struct Header {
            internal int Size,Width,Height;
            internal ushort Planes,Bits;
            internal int Compression,Length,X,Y,Used,Important;
        }
        [DllImport("gdi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern IntPtr CreateDCW(string driver,string device,string port,byte[] mode);
        [DllImport("gdi32.dll")]static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")]static extern int GetDeviceCaps(IntPtr dc,int index);
        [DllImport("gdi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern int StartDocW(IntPtr dc,ref DocInfo doc);
        [DllImport("gdi32.dll",SetLastError=true)]static extern int StartPage(IntPtr dc);
        [DllImport("gdi32.dll",SetLastError=true)]static extern int EndPage(IntPtr dc);
        [DllImport("gdi32.dll",SetLastError=true)]static extern int EndDoc(IntPtr dc);
        [DllImport("gdi32.dll")]static extern int AbortDoc(IntPtr dc);
        [DllImport("gdi32.dll",SetLastError=true)]
        static extern int StretchDIBits(IntPtr dc,int x,int y,int width,int height,int sx,int sy,
            int sw,int sh,byte[] pixels,ref Header info,uint usage,uint rop);

        internal sealed class Ink {
            public string error {get;set;}
            public int left {get;set;}
            public int top {get;set;}
            public int right {get;set;}
            public int bottom {get;set;}
            public int width {get;set;}
            public int height {get;set;}
        }
        // Round only format metadata. Never stretch a page to fit the driver.
        static void CanonicalSize(ref double width,ref double height) {
            if(!CutJob.Supported(width,height))
                throw new IOException(String.Format("Unsupported sheet dimensions ({0:0.###} \u00d7 {1:0.###} in).",width,height));
            width=CutJob.PageSteps(width)/508d;
            height=CutJob.PageSteps(height)/508d;
        }
        internal static string StockName(double width,double height) {
            return String.Format("{0}{1:0.##} \u00d7 {2:0.##} in",width==12?"":"Letter ",width,height);
        }
        // All positions use the physical sheet's top left as the origin. Driver
        // margins move the drawing origin, never the image scale.
        internal sealed class Layout {
            internal readonly int X,Y,Left,Top,Width,Height,Resolution,PixelWidth,PixelHeight;
            internal Layout(int x,int y,int paperX,int paperY,int left,int top,int width,int height,
                            double sheetWidth=12,double sheetHeight=12) {
                if(x<300 || y<300 || x>9600 || y>9600 || width<=0 || height<=0 || left<0 || top<0)
                    throw new IOException("Unsupported printer resolution or printable area. Review Print settings.");
                CanonicalSize(ref sheetWidth,ref sheetHeight);
                if(Math.Abs(paperX/(double)x-sheetWidth)>.025 || Math.Abs(paperY/(double)y-sheetHeight)>.025)
                    throw new IOException(String.Format("Printer reports {0:0.###} \u00d7 {1:0.###} in. Choose {2} at actual size in Print settings.",
                        paperX/(double)x,paperY/(double)y,StockName(sheetWidth,sheetHeight)));
                X=x;Y=y;Left=left;Top=top;Width=width;Height=height;
                for(int r=Math.Min(720,Math.Min(x,y));r>=300;r--)
                    if(x%r==0 && y%r==0 && sheetWidth*r%1==0 && sheetHeight*r%1==0){Resolution=r;break;}
                if(Resolution==0)throw new IOException("Unsupported driver resolution. Choose a standard print quality.");
                PixelWidth=(int)(sheetWidth*Resolution);PixelHeight=(int)(sheetHeight*Resolution);
            }
            internal int Sx {get{return X/Resolution;}}
            internal int Sy {get{return Y/Resolution;}}
            internal void ValidateImage(Ink area) {
                if(area==null || area.width!=PixelWidth || area.height!=PixelHeight)
                    throw new IOException("The rendered dimensions differ from the loaded sheet. Reload the preview.");
                Validate(area);
            }
            internal void Validate(Ink area) {
                if(area==null || area.left<0 || area.top<0 || area.right>PixelWidth || area.bottom>PixelHeight ||
                   area.left>=area.right || area.top>=area.bottom)
                    throw new IOException("Missing or invalid print bounds.");
                if(area.left*Sx<Left || area.top*Sy<Top || area.right*Sx>Left+Width || area.bottom*Sy>Top+Height)
                    throw new IOException("The printer margins would clip this sheet. Check the paper and margins in Print settings. The sheet has not been scaled.");
            }
        }
        static IOException Error(string action) {
            int code=Marshal.GetLastWin32Error();
            return new IOException(action+(code!=0?" "+new Win32Exception(code).Message:""));
        }
        internal readonly string Name,File,Stock;
        internal readonly double WidthIn,HeightIn;
        internal readonly string Registration;
        internal readonly int Copies,Guides,Colors;
        internal readonly string Digest;
        byte[] mode;
        internal Layout Page;
        internal bool Saved;
        internal int JobId;
        readonly string assignments;
        internal SheetPrinter(string name,string file,string digest,int copies,int guides,int colors,string choices=null,
                              double widthIn=12,double heightIn=12,string registration="5a") {
            CanonicalSize(ref widthIn,ref heightIn);
            WidthIn=widthIn;HeightIn=heightIn;Stock=StockName(widthIn,heightIn);
            if(registration!="5a" && registration!="classic" && registration!="none")
                throw new IOException("Check the registration style and reload the preview.");
            Registration=registration;
            Name=name;File=file;Digest=digest;Copies=copies;Guides=guides&(registration=="none"?2:3);Colors=colors&12;
            assignments=choices;
        }
        IntPtr Open(out Layout page) {
            var dc=CreateDCW(null,Name,null,mode);
            if(dc==IntPtr.Zero)throw Error("Cannot open the selected printer.");
            try {
                page=new Layout(GetDeviceCaps(dc,88),GetDeviceCaps(dc,90),GetDeviceCaps(dc,110),GetDeviceCaps(dc,111),
                    GetDeviceCaps(dc,112),GetDeviceCaps(dc,113),GetDeviceCaps(dc,8),GetDeviceCaps(dc,10),WidthIn,HeightIn);
                return dc;
            } catch {DeleteDC(dc);throw;}
        }
        internal void Review(WindowsPrintSettings settings) {
            if(Copies<1 || Copies>WindowsPrintSettings.MaxCopies || String.IsNullOrEmpty(Digest) || Digest.Length!=64)
                throw new IOException("Check the copy count and reload the preview.");
            mode=settings.PrintMode(Name,out Saved);
            int fields=BitConverter.ToInt32(mode,72);
            if(BitConverter.ToInt16(mode,86)!=1 || (fields&0x100)==0)throw new IOException("Cannot confirm driver copy count.");
            if((fields&0x10)!=0 && BitConverter.ToInt16(mode,84)!=100)
                throw new IOException("Choose 100% scale in Print settings before printing.");
            if((fields&0x1000)!=0 && BitConverter.ToInt16(mode,94)>1 && Copies>1)
                throw new IOException("Select single-sided printing for multiple sheets.");
            var dc=Open(out Page);DeleteDC(dc);
        }
        Ink Render(string temp,bool test) {
            var root=AppDomain.CurrentDomain.BaseDirectory;
            int flags=Guides|(test?Colors:0);
            string args=String.Format(CultureInfo.InvariantCulture,"-B -s -X utf8 print_page.py --registration {5} \"{0}\" {1} {2} {3} \"{4}\"",
                Path.GetFullPath(File),Digest,Page.Resolution,flags,temp,Registration);
            if(test && Colors!=0 && assignments!=null) {
                if(assignments.Length<1 || assignments.Length>4096)
                    throw new IOException("Invalid test print line count. Review the cut lines again.");
                foreach(char value in assignments)
                    if(value!='r' && value!='b' && value!='-')
                        throw new IOException("Invalid test print colors. Review the cut lines again.");
                args+=" "+assignments;
            }
            var psi=new ProcessStartInfo(Path.Combine(root,"runtime","python.exe"),args){
                WorkingDirectory=Path.Combine(root,"engine"),CreateNoWindow=true,UseShellExecute=false,
                RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8
            };
            psi.EnvironmentVariables["OPENBLAS_NUM_THREADS"]="1";
            using(var p=Process.Start(psi)) {
                var data=p.StandardOutput.ReadToEndAsync();
                var errors=p.StandardError.ReadToEndAsync();
                if(!p.WaitForExit(120000)){try {p.Kill();}catch(InvalidOperationException){}throw new IOException("Timed out preparing print data.");}
                Task.WaitAll(data,errors);
                var ink=new JavaScriptSerializer().Deserialize<Ink>(data.Result);
                if(ink!=null && !String.IsNullOrEmpty(ink.error))throw new IOException(ink.error);
                if(p.ExitCode!=0 || ink==null)throw new IOException("Could not render the sheet. Check the engine and runtime folders.");
                Page.ValidateImage(ink);
                return ink;
            }
        }
        // Copy only ink-bearing rows. Keep strips small even at 720 dpi.
        // Positive DIB height uses bottom-up BGR with a DWORD-aligned stride.
        internal static void Draw(IntPtr dc,Layout page,Stream input,Ink box) {
            page.Validate(box);
            int width=box.right-box.left;
            int stride=(3*width+3)&~3;
            const int band=96;
            var buf=new byte[stride*band];
            // The renderer emits tightly packed BGR, even for Letter at
            // 300 dpi (2550 pixels). Only the cropped DIB needs padding.
            var line=new byte[3*page.PixelWidth];
            input.Position=(long)box.top*line.Length;
            for(int top=box.top;top<box.bottom;top+=band) {
                int rows=Math.Min(band,box.bottom-top);
                for(int row=rows-1;row>=0;row--) {
                    int read=0;
                    while(read<line.Length) {
                        int n=input.Read(line,read,line.Length-read);
                        if(n==0)throw new EndOfStreamException("Incomplete page image.");
                        read+=n;
                    }
                    Buffer.BlockCopy(line,3*box.left,buf,stride*row,width*3);
                }
                var hdr=new Header{Size=40,Width=width,Height=rows,Planes=1,Bits=24,Length=rows*stride};
                int result=StretchDIBits(dc,box.left*page.Sx-page.Left,top*page.Sy-page.Top,width*page.Sx,rows*page.Sy,
                    0,0,width,rows,buf,ref hdr,0,0x00CC0020);
                if(result<=0)throw Error("The printer rejected part of the page.");
            }
        }
        internal int Print(bool test,Action beforeStart=null) {
            if(Page==null || JobId!=0)throw new InvalidOperationException("Review the printer and sheet first.");
            string temp=Path.GetTempFileName();
            try {
                var box=Render(temp,test);
                using(var input=new FileStream(temp,FileMode.Open,FileAccess.Read,FileShare.Read,1024*256,FileOptions.SequentialScan)) {
                    if(input.Length!=3L*Page.PixelWidth*Page.PixelHeight)throw new IOException("Incomplete page image.");
                    CutPaths.CheckFile(File,Digest);
                    Layout actual;
                    var dc=Open(out actual);
                    bool started=false;
                    try {
                        if(actual.X!=Page.X || actual.Y!=Page.Y || actual.Left!=Page.Left || actual.Top!=Page.Top ||
                            actual.Width!=Page.Width || actual.Height!=Page.Height)
                            throw new IOException("Printer dimensions changed. Review the job again.");
                        actual.Validate(box);
                        // Recheck the UI snapshot after expensive rendering. No
                        // printer job exists until the following StartDoc call.
                        if(beforeStart!=null)beforeStart();
                        var doc=new DocInfo{Size=Marshal.SizeOf(typeof(DocInfo)),Title="Sticker Print and Cut · "+Path.GetFileNameWithoutExtension(File)+(test?" · Alignment test":"")};
                        int job=StartDocW(dc,ref doc);
                        if(job<=0)throw Error("Windows could not start the print job.");
                        JobId=job;started=true;
                        for(int copy=0;copy<Copies;copy++) {
                            if(StartPage(dc)<=0)throw Error("Cannot start the page.");
                            Draw(dc,actual,input,box);
                            if(EndPage(dc)<=0)throw Error("Cannot finish the page.");
                        }
                        if(EndDoc(dc)<=0)throw Error("Cannot confirm print submission.");
                        started=false;
                        return job;
                    } finally {
                        if(started)AbortDoc(dc);
                        DeleteDC(dc);
                    }
                }
            } finally {
                try {System.IO.File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
    }
}
