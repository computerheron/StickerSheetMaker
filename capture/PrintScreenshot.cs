// Compile alongside Print and Cut's source list, excluding CameoUsb.cs and
// PreviewDevices.cs. /main:StickerSheet.ProofWindow /target:exe /platform:x64
// Use isolated Registration.cs and WindowsPrintSettings.cs, replacing
// Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
// with AppDomain.CurrentDomain.BaseDirectory in their scratch copies.
// Place the resulting .exe alongside the released runtime and engine folders.
// PrintScreenshot.exe [birdsatthepark.studio3] [print-and-cut.png]
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace StickerSheet {
    // Size only the off-screen preview. On hosted desktops Form.Size is
    // otherwise capped at the runner's 1024 x 768 display plus its borders.
    internal sealed class CaptureWindow : NativeWindow {
        [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError=true)]
        static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
        readonly Size target;
        CaptureWindow(Size size){target=size;}
        protected override void WndProc(ref Message m) {
            base.WndProc(ref m);
            if(m.Msg==0x24 && m.LParam!=IntPtr.Zero) {
                System.Runtime.InteropServices.Marshal.WriteInt32(m.LParam,32,Math.Max(1920,target.Width));
                System.Runtime.InteropServices.Marshal.WriteInt32(m.LParam,36,Math.Max(1080,target.Height));
            }
        }
        internal static void SizePreview(Form form,int width,int height) {
            form.MinimumSize=Size.Empty;
            form.AutoScrollMinSize=Size.Empty;
            form.AutoScroll=false;
            var target=new Size(width,height);
            var sizing=new CaptureWindow(target);
            sizing.AssignHandle(form.Handle);
            try {
                form.ClientSize=target;
                if (!SetWindowPos(form.Handle,IntPtr.Zero,0,0,width,height,0x0016))
                    throw new System.ComponentModel.Win32Exception();
                Application.DoEvents();
                form.PerformLayout();
                Console.WriteLine("Window: "+form.Size+" client: "+form.ClientSize);
            } finally {sizing.ReleaseHandle();}
        }
    }

    internal static class MessageBox {
        internal static DialogResult Show(params object[] items) {
            throw new Exception("Unexpected prompt. " + String.Join(" ", items.OfType<string>()));
        }
    }

    internal interface ICameoLink {
        void Write(byte[] bytes, CancellationToken token);
        string Read(int timeout, CancellationToken token);
    }

    internal sealed class CameoUsb : ICameoLink, IDisposable {
        internal static string Style(string name) { return "5a"; }
        internal static string AutoStyle() { return "5a"; }
        internal static string Model(string name) { return "5a"; }
        internal static int MaxForce(string name) { return 40; }
        internal static int MaxSpeed(string name) { return 30; }
        internal static Dictionary<string,string> Inventory() { return new Dictionary<string,string>(); }
        public CameoUsb(string name) { throw new NotSupportedException("No USB I/O in screenshot mode."); }
        public void Write(byte[] bytes, CancellationToken token) { throw new NotSupportedException(); }
        public string Read(int timeout, CancellationToken token) { throw new NotSupportedException(); }
        public void Dispose() {}
    }

    internal static class PreviewDevices {
        public static string[] Printers() { return new[]{"Microsoft Print to PDF"}; }
        public static string[] Cameos() { return new[]{"Silhouette CAMEO 5 Alpha"}; }
    }

    sealed class CallQueue : SynchronizationContext {
        readonly BlockingCollection<Action> callbacks = new BlockingCollection<Action>();
        int count;
        public override void OperationStarted() { count++; }
        public override void OperationCompleted() { count--; }
        public override void Post(SendOrPostCallback fn, object state) {
            callbacks.Add(() => fn(state));
        }
        internal static void Invoke(Action task) {
            var loop = new CallQueue();
            var prior = Current;
            SetSynchronizationContext(loop);
            try {
                task();
                while (loop.count > 0 || loop.callbacks.Count > 0) {
                    Action fn;
                    if (!loop.callbacks.TryTake(out fn, 90000)) throw new TimeoutException("Preview did not finish.");
                    fn();
                }
            } finally {
                SetSynchronizationContext(prior);
                loop.callbacks.Dispose();
            }
        }
    }

    internal sealed partial class ProofWindow {
        [STAThread] static int Main(string[] args) {
            try {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                WindowsFormsSynchronizationContext.AutoInstall=true;
                string input=Path.GetFullPath(args.Length>0?args[0]:"birdsatthepark.studio3");
                string output=Path.GetFullPath(args.Length>1?args[1]:"print-and-cut.png");
                if(!File.Exists(input))throw new FileNotFoundException("No sheet.", input);
                Environment.CurrentDirectory=AppDomain.CurrentDomain.BaseDirectory;
                var p=new ProofWindow(new string[0]);
                p.RenderSample(input,output);
                return 0;
            } catch(Exception ex) { Console.Error.WriteLine(ex);return 1; }
        }
        protected override bool ShowWithoutActivation {get{return true;}}
        void RenderSample(string sheetPath, string output) {
            // The sample device is simulated. Leave the hardware poller inactive.
            toolQueued=true;
            FormBorderStyle=FormBorderStyle.None;
            ClientSize=new Size(1136,800);
            typeof(Control).GetMethod("CreateControl",BindingFlags.Instance|BindingFlags.NonPublic,
                null,new[]{typeof(bool)},null).Invoke(this,new object[]{true});
            CallQueue.Invoke(()=>OpenFiles(new[]{sheetPath}));
            CallQueue.Invoke(()=>RefreshDevices());
            if(active==null || active.copies<1 || !active.hasBlue || !active.hasRed)
                throw new Exception("No preview or missing cut paths for the selected artwork.");
            loadedTool.Text="Carriage 1   \u00b7   AutoBlade";
            StartPosition=FormStartPosition.Manual;
            Location=new Point(-30000,-30000);
            ShowInTaskbar=false;
            Opacity=0;
            // Show offscreen so system combo boxes draw their selection text.
            CallQueue.Invoke(()=>Show());
            Application.DoEvents();
            PerformLayout();
            loadedTool.Text="Carriage 1   \u00b7   AutoBlade";
            CaptureWindow.SizePreview(this,1136,800);
            PerformLayout();
            toolTimer.Stop();
            deviceRefresh.Stop();
            if (readingTool!=null) throw new InvalidOperationException("Unexpected device poll");
            canvas.Fit();
            using(var b=new Bitmap(Width,Height,PixelFormat.Format24bppRgb)) {
                DrawToBitmap(b,new Rectangle(Point.Empty,b.Size));
                b.Save(output,ImageFormat.Png);
            }
            Console.WriteLine("Saved {0} at {1}x{2} with {3} stickers",output,Width,Height,active.copies);
            Close();
        }
    }
}
