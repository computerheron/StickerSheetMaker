using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace StickerSheet {
    internal static class Gallery {
        [STAThread] static int Main() {
            try {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                Engine.Root = Directory.GetCurrentDirectory();
                using (var maker = new MainWindow(new string[0])) maker.CaptureExample();
                return 0;
            } catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally { Engine.Shutdown(); }
        }
        internal static void Ready(Func<bool> done) {
            var end = DateTime.UtcNow.AddSeconds(90);
            while (!done()) {
                if (DateTime.UtcNow > end) throw new TimeoutException("Waiting for preview.");
                Application.DoEvents();
                Thread.Sleep(8);
            }
        }
        internal static void Save(Control c, string name) {
            typeof(Control).GetMethod("CreateControl", BindingFlags.Instance|BindingFlags.NonPublic,
                null, new[]{typeof(bool)}, null).Invoke(c, new object[]{true});
            c.PerformLayout();
            using (var b = new Bitmap(c.Width,c.Height,PixelFormat.Format24bppRgb)) {
                c.DrawToBitmap(b,new Rectangle(Point.Empty,b.Size));
                b.Save(Path.Combine("gallery", name+".png"),ImageFormat.Png);
                Console.WriteLine(name+" "+b.Size);
            }
        }
    }

    internal sealed partial class MainWindow {
        protected override bool ShowWithoutActivation { get { return true; } }
        static void ValidateExample(Job job) {
            Console.WriteLine("Image {0}, smoothness {1}, path edits {2}, manual placement {3}",
                Path.GetFileName(job.source), job.smoothness, job.edits.Length, job.manual);
            if (job.smoothness!=100 || job.edits.Length!=0 || job.manual ||
                Path.GetFileName(job.source)!="birdsatthepark.webp") throw new Exception("Unexpected job settings.");
        }
        internal void CaptureExample() {
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.Manual;
            Location=new Point(-16000,-16000);
            Opacity=0; ShowInTaskbar=false;
            Show(); Application.DoEvents();
            AutoScroll=false;
            ClientSize=new Size(1320,816);
            string src=Path.Combine("Examples","birdsatthepark.webp");
            smooth.Value=smooth.Maximum;
            input.Text=src;
            output.Text=Path.ChangeExtension(src,".studio3");
            RefreshRegistration();
            PreviewTick(null,null);
            Gallery.Ready(()=>!previewing && !pending);
            if(current==null) throw new Exception(log.Text);
            ValidateExample(current.design);
            Console.WriteLine(log.Text);
            for(int i=0;i<60;i++){Application.DoEvents(); Thread.Sleep(15);}
            log.Select(log.TextLength,0); log.ScrollToCaret();
            ActiveControl=null;
            Application.DoEvents();
            Gallery.Save(this,"sheet-maker");
            Hide();
            var job=NewJob(Path.GetFullPath(src));
            ValidateExample(job);
            var token=CancellationToken.None;
            var frame=Engine.Run(job,job.Key(true),token,delegate{},true,"editor");
            var front=Engine.Run(job,job.Key(),token,delegate{});
            ValidateExample(frame.design);
            ValidateExample(front.design);
            Console.WriteLine("Generated copies: "+front.info.copies);
            File.WriteAllBytes("birdsatthepark.studio3",front.project);
            var logo=new BackLogo("sample-logo.png",File.ReadAllBytes("sample-logo.png"));
            using(var sample=new SheetScene(front,new BackPlan(new MakerSettings{BackCut=true}))) {
                foreach(var c in sample.Plan.Copies)c.Logo=logo;
                using(var d=new EditDialog(job,frame,null)) {
                    ConfigureEditor(d,token);
                    d.CaptureEditor(front,sample.Plan);
                    ValidateExample(job);
                }
            }
        }
    }
    internal sealed partial class LayoutEditor {
        internal void Highlight(int index) { SelectCopies(new[]{index}, Keys.None, false); }
    }
    internal sealed partial class EditDialog {
        internal void OpenPage(EditSide page) {
            var task=SwitchSide(page,DialogResult.No);
            Gallery.Ready(()=>task.IsCompleted && !Checking);
            task.GetAwaiter().GetResult();
            if(side!=page || problem!=null) throw new Exception("Failed opening "+page+" "+problem);
            PerformLayout(); layoutEditor.PerformLayout();
        }
        internal void CaptureEditor(Result front,BackPlan plan) {
            using(var host=new Form{ClientSize=new Size(1800,1100)})
            using(var panel=new Panel{Bounds=new Rectangle(30,25,1040,806)}) {
                host.Controls.Add(panel);
                var handle=host.Handle;
                var session=Present(host,panel,EditSide.Sticker,
                    ()=>new LayoutEditor(()=>Task.FromResult(new SheetScene(front,plan)),
                         s=>Task.FromResult(0),CancellationToken.None,new MakerSettings(),"birdsatthepark"),
                    r=>{},f=>{throw new Exception("Unexpected popup");});
                typeof(Control).GetMethod("CreateControl",BindingFlags.Instance|BindingFlags.NonPublic,
                    null,new[]{typeof(bool)},null).Invoke(this,new object[]{true});
                Gallery.Ready(()=>!Checking);
                PerformLayout();
                view.Fit();
                Gallery.Save(this,"sticker");
                OpenPage(EditSide.Sheet);
                layoutEditor.Highlight(Math.Min(plan.Copies.Length-1,5));
                Gallery.Save(this,"sheet");
                OpenPage(EditSide.Back);
                Gallery.Save(this,"back");
                Discard();
                Gallery.Ready(()=>session.IsCompleted);
            }
        }
    }
}
