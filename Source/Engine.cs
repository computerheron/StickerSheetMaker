using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Collections.Generic;

namespace StickerSheet {
    // 1.3 stored color words in its files. Keep these stable as role IDs
    // so a locked or adjusted contour remains on the same physical edge.
    internal static class Role {
        public const string Inner="blue", Outer="red", Both="both";
    }
    internal sealed class PaintStroke {
        public string mode {get;set;}
        public double r {get;set;}
        public double[] xy {get;set;}
    }
    internal sealed class MoveEdit {
        internal MoveEdit Copy() {return (MoveEdit)MemberwiseClone();}
        public PaintStroke[] paint {get;set;}
        public PaintStroke brush {get;set;}
        public bool local {get;set;}
        public bool smooth {get;set;}
        public int? strength {get;set;}
        public bool follow {get;set;}
        public string line {get;set;}
        public bool redraw {get;set;}
        public bool guard {get;set;}
        public double x {get;set;}
        public double y {get;set;}
        public double dx {get;set;}
        public double dy {get;set;}
        public double r {get;set;}
    }
    internal sealed class Contour {
        public string line {get;set;}
        public string xy {get;set;}
    }
    internal sealed class Job {
        internal static readonly string[] EdgeModes={"none","background","shadow","shadow_border"};
        internal static readonly string[] EdgeLabels={"None","Remove background","Remove drop shadow","Remove drop shadow+border"};
        internal const string AggressionHelp="Increase to remove more background or denser shadows. Reduce to keep soft edges and fine details.";
        public string source { get; set; }
        public decimal size { get; set; }
        public int inner { get; set; }
        public int outer { get; set; }
        public int trim {get;set;}
        public int count {get;set;}
        public Job[] stickers {get;set;}
        public double[][] previous {get;set;}
        public bool manual {get;set;}
        public bool shapes {get;set;}
        public bool hard {get;set;}
        // A request for an additional search, not a different set of
        // geometry. The resulting sheet remains usable for an exact Save.
        public bool balance {get;set;}
        public int[] minimum_counts {get;set;}
        internal int? beforeFill;
        public int? fill_index {get;set;}
        public int? fill_limit {get;set;}
        public int gap { get; set; }
        public decimal join { get; set; }
        public string border { get; set; }
        public int aggression {get;set;}
        public string paper {get;set;}
        public string registration {get;set;}
        public static string PageLabel(string page) {
            return page=="letter"?"8.5 \u00d7 11 in":"12 \u00d7 12 in";
        }

        public int[] blue { get; set; }
        public int[] red { get; set; }
        public bool red_kiss {get;set;}
        public bool draw_blue {get;set;}
        public bool draw_red {get;set;}
        public bool draw_perimeter {get;set;}
        public bool draw_dot {get;set;}
        public int smoothness {get;set;}
        public MoveEdit[] edits {get;set;}
        public Job() {count=1;trim=25;paper="12x12";registration="5a";red_kiss=draw_blue=draw_red=draw_perimeter=draw_dot=true;border="none";aggression=50;smoothness=100;edits=new MoveEdit[0];blue=new[]{16,8,1};red=new[]{38,8,1};}

        public Job Copy() { return (Job)MemberwiseClone(); }
        public static JavaScriptSerializer Serializer() {return new JavaScriptSerializer {MaxJsonLength=16*1024*1024};}
        public string Json() { return Serializer().Serialize(this); }
        public string Key(bool stickerOnly=false) {
            if(!stickerOnly && stickers!=null) {
                // The layout belongs to the sheet, regardless of the active design.
                var members=stickers.Select(item=>new object[]{item.Key(true),item.count}).ToArray();
                return Serializer().Serialize(new object[]{"mix",members,gap,blue,red,
                    draw_perimeter,draw_dot,paper,registration,previous,hard,fill_index,fill_limit,manual});
            }
            var f = new FileInfo(source);
            if(!f.Exists) throw new FileNotFoundException("Cannot find " + source);
            // On .NET Framework, reflection can list properties in different
            // orders after a legacy edit is deserialized or the GC runs.
            // Give the cache a fixed field order independent of the file format.
            var changes=edits==null?null:edits.Select(e=>new object[]{
                e.line,e.x,e.y,e.dx,e.dy,e.r,e.follow,e.guard,e.redraw,e.local,e.smooth,e.strength,
                e.paint==null?null:e.paint.Select(p=>new object[]{p.mode,p.r,p.xy}).ToArray(),
                e.brush==null?null:new object[]{e.brush.mode,e.brush.r,e.brush.xy}
            }).ToArray();
            var sheet=stickerOnly?null:new object[]{gap,blue,red,draw_perimeter,draw_dot,paper,registration,manual?previous:null};
            string spec=Serializer().Serialize(new object[]{source,size,inner,outer,join,border,aggression,trim,
                smoothness,red_kiss,draw_blue,draw_red,changes,sheet});
            return spec + "\n" + f.Length + "-" + f.LastWriteTimeUtc.Ticks;
        }
    }
    internal sealed class Refit {
        public int index {get;set;}
        public Contour[] contours {get;set;}
        public double[] art_mm {get;set;}
        public double[][] links {get;set;}
        public string error {get;set;}
    }
    internal sealed class SheetShape {
        public double width {get;set;}
        public double height {get;set;}
        public double[] outer {get;set;}
        public double[][] inner_paths {get;set;}
        public double[][] outer_paths {get;set;}
        public bool draw_inner {get;set;}
        public bool draw_outer {get;set;}
        public string png {get;set;}
    }
    internal sealed class Report {
        public int[] crop_px {get;set;}
        public SheetShape[] shapes {get;set;}
        public double[][] design_mm {get;set;}
        public double[] sheet_edge {get;set;}
        public double[] dot_path {get;set;}
        public double[][] marks {get;set;}
        public double[] safe_area {get;set;}
        public string pair_id {get;set;}
        public int[] interior_cuts {get;set;}
        public int missing_insets {get;set;}
        public string SpacingHint() {
            return missing_insets>0?"A hole is too small for a blue cut. Enlarge it or reduce Outer outline.":null;
        }
        public Refit[] refits {get;set;}
        public Contour[] contours {get;set;}
        public double[] art_mm {get;set;}
        public double[][] links {get;set;}
        public int[] counts {get;set;}
        public bool balanced {get;set;}
        public double[][] placements {get;set;}
        public int copies { get; set; }
        public int connections { get; set; }
        public double[] outer_size_in { get; set; }
        public int ppi { get; set; }
        public int removed_white_pixels { get; set; }
        public double[][] join_widths_mm { get; set; }
        public Dictionary<string,double?> clearance_mm { get; set; }
        public string SizeLabel {
            get { return String.Format("{0:0.000} × {1:0.000} in",outer_size_in[0],outer_size_in[1]); }
        }
        public string Summary() {
            string msg = copies + (copies == 1 ? " sticker" : " stickers") + "   •   " + SizeLabel +
                "   •   " + ppi + " ppi";
            if(connections>0 && join_widths_mm!=null && join_widths_mm.Length>0 && join_widths_mm[0].Length>0) msg += String.Format("   •   {0} {1}, {2:0.00} mm minimum", connections,
                connections==1?"join":"joins",join_widths_mm[0].Min());
            if(interior_cuts!=null && interior_cuts.Length==2 && interior_cuts[0]+interior_cuts[1]>0)
                msg+=String.Format("   •   Interior cuts per sticker   {0} red, {1} blue",interior_cuts[0],interior_cuts[1]);
            return msg;
        }
    }
    internal sealed class Result {
        public Job design;
        public string key;
        public Report info;
        public byte[] sheet, detail, project;
        public bool Matches(string fingerprint,bool requireFull) {
            return key==fingerprint && (!requireFull || design.balance);
        }
        public static Bitmap GetImage(byte[] data) {
            using(var stream = new MemoryStream(data))
            using(var img = Image.FromStream(stream)) return new Bitmap(img);
        }
    }

    internal static class Engine {
        public static string Root = AppDomain.CurrentDomain.BaseDirectory;
        public const string ArtworkFilter="Sticker artwork (*.png, *.webp, *.jpg, *.jpeg)|*.png;*.webp;*.jpg;*.jpeg";
        public static bool IsInput(string name) {
            string ext = Path.GetExtension(name);
            return String.Equals(ext,".png",StringComparison.OrdinalIgnoreCase) ||
                String.Equals(ext,".jpg",StringComparison.OrdinalIgnoreCase) ||
                String.Equals(ext,".jpeg",StringComparison.OrdinalIgnoreCase) ||
                String.Equals(ext,".webp",StringComparison.OrdinalIgnoreCase);
        }
        public static string[] Scan(string path) {
            if (!Directory.Exists(path)) {
                if(!File.Exists(path) || !IsInput(path)) throw new IOException("Choose a PNG, WebP or JPEG file, or a folder of images.");
                return new [] { Path.GetFullPath(path) };
            }
            var all = Directory.GetFiles(Path.GetFullPath(path)).Where(p => IsInput(p) &&
                !p.EndsWith("-Preview.png",StringComparison.OrdinalIgnoreCase)).OrderBy(p=>p).ToArray();
            if (all.Length == 0) throw new IOException("No PNG, WebP or JPEG artwork found in this folder.");
            return all;
        }
        public static string Suggested(string source, string dir) {
            return Path.Combine(dir, Path.GetFileNameWithoutExtension(source) + "-Sheet.studio3");
        }
        public static string Proof(string path) {
            return Path.Combine(Path.GetDirectoryName(path),Path.GetFileNameWithoutExtension(path)+"-Preview.png");
        }
        public static string FreeName(string desired, bool preview) {
            string path=desired;
            for(int i=2;File.Exists(path)||Directory.Exists(path)||
                File.Exists(RearPath(path))||Directory.Exists(RearPath(path))||
                (preview && (File.Exists(Proof(path))||Directory.Exists(Proof(path))));i++) {
                path=Path.Combine(Path.GetDirectoryName(desired),
                    Path.GetFileNameWithoutExtension(desired) + "-" + i + ".studio3");
            }
            return path;
        }
        internal static string RearPath(string path) {
            return Path.Combine(Path.GetDirectoryName(path),Path.GetFileNameWithoutExtension(path)+"_rear.studio3");
        }
        static void Publish(string path, byte[] bytes) {
            // Stage on the destination volume. Move never replaces someone else's file.
            string part=Path.Combine(Path.GetDirectoryName(path), ".sheet-"+Guid.NewGuid().ToString("N")+".tmp");
            using (var stream=new FileStream(part,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                try { stream.Write(bytes,0,bytes.Length); stream.Flush(true); }
                catch { stream.Dispose(); try { File.Delete(part); } catch {} throw; }
            }
            try { File.Move(part,path); }
            finally { if(File.Exists(part)) File.Delete(part); }
        }
        public static string Save(Result r, string requested, bool preview, out string warning) {
            if(r==null || r.project==null || r.sheet==null)
                throw new InvalidOperationException("Generate a full sheet before saving.");
            warning=null;
            string file=Path.GetFullPath(requested);
            if (!String.Equals(Path.GetExtension(file),".studio3",StringComparison.OrdinalIgnoreCase))
                throw new IOException("Use .studio3 as the output extension.");
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            file=FreeName(file,preview);
            Publish(file,r.project);
            if(preview) {
                try { Publish(Proof(file),r.sheet); }
                catch(Exception ex) { warning="The project was saved. Could not write the PNG preview. " + ex.Message; }
            }
            return file;
        }

        // Keep the imports, decoded artwork and contour cache warm between clicks.
        // A canceled job ends just its own worker. The following request starts a new one.
        static readonly object sync = new object();
        static Process worker;
        static Task<string> diagnostics;

        static Process GetWorker() {
            if(worker!=null && !worker.HasExited) return worker;
            ShutdownCore();
            string engine=Path.Combine(Root,"engine");
            string runtime=Path.Combine(Root,"runtime","python.exe");
            if(!File.Exists(runtime) || !File.Exists(Path.Combine(engine,"worker.py")))
                throw new IOException("Extract the complete StickerSheetMaker folder before opening the program.");
            var start = new ProcessStartInfo(runtime,"-B -s -u -X utf8 worker.py") {
                WorkingDirectory=engine, UseShellExecute=false, CreateNoWindow=true,
                RedirectStandardInput=true, RedirectStandardOutput=true, RedirectStandardError=true,
                StandardOutputEncoding=Encoding.UTF8, StandardErrorEncoding=Encoding.UTF8
            };
            start.EnvironmentVariables["OPENBLAS_NUM_THREADS"]="1";
            var p=Process.Start(start);
            diagnostics=p.StandardError.ReadToEndAsync();
            worker=p;
            return p;
        }

        static void Terminate(Process p) {
            try { if(!p.HasExited) p.Kill(); }
            catch(InvalidOperationException) {} catch(System.ComponentModel.Win32Exception) {}
        }
        static void ShutdownCore() {
            var p=worker;worker=null;diagnostics=null;
            if(p==null)return;
            try {
                try { p.StandardInput.Close(); } catch(IOException) {}
                if(!p.HasExited && !p.WaitForExit(400)) { Terminate(p); p.WaitForExit(1000); }
            } finally { p.Dispose(); }
        }
        public static void Shutdown() { lock(sync) { ShutdownCore(); } }
        public static void Warm() {
            try { lock(sync) { GetWorker(); } }
            catch(Exception) { /* Report a missing runtime when the user requests work. */ }
        }
        static string Line(Process p, CancellationToken token) {
            string line=p.StandardOutput.ReadLine();
            token.ThrowIfCancellationRequested();
            if(line!=null)return line;
            string text=diagnostics.Result.Trim();
            throw new IOException(text.Length>0 ? text : "The image worker stopped unexpectedly. Try again.");
        }

        public static Result Run(Job job, string fingerprint, CancellationToken cancel, Action<string> step,
                                 bool stickerOnly=false, string operation=null, double[][] outlines=null) {
            string mode=operation??(stickerOnly?"sticker":"sheet");
            bool needsImage=mode=="sticker" || mode=="editor";
            string tmp=null;
            if(mode=="sheet") {
                tmp=Path.Combine(Path.GetTempPath(),"StickerSheet-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tmp);
            }
            try {
                var json=new JavaScriptSerializer {MaxJsonLength=128*1024*1024};
                if(mode=="sheet")job.shapes=true;
                var request=new {job=job,mode=mode,directory=tmp,outlines=outlines};
                byte[] bytes=Encoding.UTF8.GetBytes(json.Serialize(request)+"\n");
                Result result=new Result {key=fingerprint,design=job};
                lock(sync) {
                    cancel.ThrowIfCancellationRequested();
                    Process p=GetWorker();
                    try {
                        using(cancel.Register(delegate{Terminate(p);})) {
                            p.StandardInput.BaseStream.Write(bytes,0,bytes.Length);
                            p.StandardInput.BaseStream.Flush();
                            string line;
                            while((line=Line(p,cancel)).StartsWith("+"))step(line.Substring(1));
                            if(line.StartsWith("!"))
                                throw new JobException(json.Deserialize<string>(line.Substring(1)));
                            if(!line.StartsWith("="))throw new IOException("Unexpected image worker response.");
                            result.info=json.Deserialize<Report>(line.Substring(1));
                            if(needsImage) result.detail=Convert.FromBase64String(Line(p,cancel));
                            else if(mode=="live") result.sheet=Convert.FromBase64String(Line(p,cancel));
                        }
                    } catch(JobException) {throw;}
                      catch(Exception) { ShutdownCore();cancel.ThrowIfCancellationRequested();throw; }
                }
                cancel.ThrowIfCancellationRequested();
                if(job.Key(stickerOnly)!=fingerprint) throw new IOException("The input image changed during processing. Run it again.");
                if(mode=="sheet") {
                    result.sheet=File.ReadAllBytes(Path.Combine(tmp,"sheet.png"));
                    result.project=File.ReadAllBytes(Path.Combine(tmp,"project.studio3"));
                }
                return result;
            } finally {
                if(tmp!=null) {
                    try {
                        foreach(string f in new []{"sheet.png","project.studio3"})File.Delete(Path.Combine(tmp,f));
                        Directory.Delete(tmp);
                    } catch(IOException) {} catch(UnauthorizedAccessException) {}
                }
            }
        }
        private sealed class JobException : IOException { public JobException(string text):base(text) {} }
    }
}
