using System;
using System.IO;
using System.Drawing.Imaging;
using System.Windows.Forms;
using System.Diagnostics;
using System.Text;
using System.Threading;

namespace StickerSheet {
    internal static class RearFiles {
        internal sealed class Response {public string path {get;set;} public string error {get;set;}}
        static void Invoke(string script,string file,object job,CancellationToken token) {
            token.ThrowIfCancellationRequested();
            File.WriteAllText(file,Job.Serializer().Serialize(job),new UTF8Encoding(false));
            var start=new ProcessStartInfo(Path.Combine(Engine.Root,"runtime","python.exe"),"-B -s -X utf8 "+script+" \""+file+"\"") {
                WorkingDirectory=Path.Combine(Engine.Root,"engine"),UseShellExecute=false,CreateNoWindow=true,
                RedirectStandardError=true,RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8,
                StandardErrorEncoding=Encoding.UTF8
            };
            using(var p=Process.Start(start))using(token.Register(delegate{try{if(!p.HasExited)p.Kill();}catch(Exception){}})) {
                var errors=p.StandardError.ReadToEndAsync();
                string line=p.StandardOutput.ReadToEnd();
                p.WaitForExit();token.ThrowIfCancellationRequested();
                if(String.IsNullOrEmpty(line))throw new IOException("Rear image worker stopped. "+errors.Result.Trim());
                var answer=Job.Serializer().Deserialize<Response>(line);
                if(answer.error!=null)throw new IOException(answer.error);
                if(p.ExitCode!=0 || String.IsNullOrEmpty(answer.path))throw new IOException("Could not prepare the rear image.");
            }
        }
        static string Scratch(){return Path.Combine(Path.GetTempPath(),"StickerRear-"+Guid.NewGuid().ToString("N"));}
        static void Cleanup(string stem) {
            foreach(string ext in new[]{".json",".png"})try{File.Delete(stem+ext);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
        internal static string Choose(IWin32Window owner) {
            using(var pick=new OpenFileDialog {CheckFileExists=true,Title="Choose rear logo",
                Filter="Logo image (*.png, *.webp, *.jpg, *.jpeg, *.bmp)|*.png;*.webp;*.jpg;*.jpeg;*.bmp"})
                return pick.ShowDialog(owner)==DialogResult.OK?pick.FileName:null;
        }
        internal static BackLogo Load(string source,CancellationToken token) {
            string stem=Scratch();
            try {
                Invoke("rear_logo.py",stem+".json",new {source=source,path=stem+".png"},token);
                return new BackLogo(Path.GetFileName(source),File.ReadAllBytes(stem+".png"));
            } finally {Cleanup(stem);}
        }
        internal static void Export(SheetScene scene,string path,string front,bool overwrite,CancellationToken token) {
            var p=scene.Plan;string stem=Scratch();
            try {
                var strokes=scene.Lines();
                if(p.HasArt)using(var layer=scene.ArtLayer(300,true,token))layer.Save(stem+".png",ImageFormat.Png);
                Invoke("rear_export.py",stem+".json",new {
                    path=path,front=front,overwrite=overwrite,art=p.HasArt?stem+".png":null,
                    pair_id=front==null?null:scene.Info.pair_id,
                    paper=scene.Job.paper,dot=p.Dot,dot_flip=p.FlipY?"y":"x",
                    registration=strokes.Length>0?scene.Job.registration:"none",
                    copies=scene.Count,blue=new[]{p.Force,p.Speed,p.Passes},lines=strokes
                },token);
            } finally {Cleanup(stem);}
        }
    }
}
