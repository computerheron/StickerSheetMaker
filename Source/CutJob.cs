using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace StickerSheet {
    internal sealed class CutPaths {
        public CutPaths() {
            width_in=height_in=12;registration="5a";arm_steps=163;stroke_steps=10;
        }
        public string registration {get;set;}
        public double width_in {get;set;}
        public double height_in {get;set;}
        public int arm_steps {get;set;}
        public int stroke_steps {get;set;}
        public int cross_arm {get;set;}
        public string error {get;set;}
        public string sha256 {get;set;}
        public string side {get;set;}
        public string tool {get;set;}
        public bool red_inner {get;set;}
        public bool dot {get;set;}
        public bool registration_crosses {get;set;}
        public bool studio_lines {get;set;}
        public bool sheet_edits {get;set;}
        public int blade_depth {get;set;}
        public int[][] marks {get;set;}
        public int[][][] red {get;set;}
        public int[][][] blue {get;set;}
        public int[][][] perimeter {get;set;}
        internal static string Fingerprint(string file) {
            using(var stream=File.Open(file,FileMode.Open,FileAccess.Read,FileShare.Read))
            using(var hash=SHA256.Create()) {
                if(stream.Length>96L*1024*1024)throw new IOException("The project exceeds the supported file size.");
                return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","");
            }
        }
        internal static void CheckFile(string file,string preview) {
            if(String.IsNullOrEmpty(preview) || preview.Length!=64)throw new IOException("Reload this sheet before cutting.");
            if(!String.Equals(Fingerprint(file),preview,StringComparison.OrdinalIgnoreCase))
                throw new IOException("The project changed since preview. Reload the tab and check the sheet again.");
        }
        internal static CutPaths Load(string file,string preview,CancellationToken token,string choices=null,bool sheetEdits=false,string style=null) {
            if(choices!=null && (choices.Length==0 || choices.Length>4096 || choices.Any(c=>c!='r' && c!='b' && c!='-')))
                throw new IOException("Invalid Studio line selection.");
            string selection=choices==null?"":(sheetEdits?"--sheet-lines ":"--studio-lines ")+choices+" ";
            if(style!=null) {
                if(style!="classic" && style!="5a")throw new IOException("Unexpected registration style.");
                selection="--registration "+style+" "+selection;
            }
            token.ThrowIfCancellationRequested();
            CheckFile(file,preview);
            var root=AppDomain.CurrentDomain.BaseDirectory;
            var psi=new ProcessStartInfo(Path.Combine(root,"runtime","python.exe"),
                "-B -s -X utf8 cut_paths.py "+selection+"\""+Path.GetFullPath(file)+"\"") {
                WorkingDirectory=Path.Combine(root,"engine"),UseShellExecute=false,CreateNoWindow=true,
                RedirectStandardOutput=true,RedirectStandardError=true,
                StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
            };
            psi.EnvironmentVariables["OPENBLAS_NUM_THREADS"]="1";
            using(var child=Process.Start(psi)) {
                Action stop=delegate {
                    try {if(!child.HasExited)child.Kill();}
                    catch(InvalidOperationException) {} catch(System.ComponentModel.Win32Exception) {}
                };
                using(token.Register(stop)) {
                    var output=child.StandardOutput.ReadToEndAsync();
                    var errors=child.StandardError.ReadToEndAsync();
                    if(!child.WaitForExit(90000)) {stop();throw new IOException("Cut path validation timed out.");}
                    token.ThrowIfCancellationRequested();
                    Task.WaitAll(output,errors);
                    if(child.ExitCode!=0 || output.Result.Length>8*1024*1024 || String.IsNullOrWhiteSpace(output.Result))
                        throw new IOException("Cannot prepare cut paths. Check the engine and runtime folders.");
                    var paths=new JavaScriptSerializer{MaxJsonLength=8*1024*1024}.Deserialize<CutPaths>(output.Result);
                    if(paths==null)throw new IOException("No cut data returned.");
                    if(!String.IsNullOrEmpty(paths.error))throw new IOException(paths.error);
                    if(paths.studio_lines!=(choices!=null && !sheetEdits) || paths.sheet_edits!=sheetEdits)throw new IOException("The source type changed. Reload the sheet.");
                    if(!String.Equals(paths.sha256,preview,StringComparison.OrdinalIgnoreCase))
                        throw new IOException("The file has changed. Reload the tab before cutting.");
                    if(style!=null && style!=paths.registration)
                        throw new IOException("The registration style has changed. Refresh the cutter and reload this tab.");
                    return paths;
                }
            }
        }
    }

    internal sealed class CutJob {
        internal const int Origin=200, Span=5696;
        // All page and registration coordinates use 508 units per inch.
        // Each job owns its coordinate frame so two open tabs cannot share a cut origin.
        internal int WidthSteps {get;private set;}
        internal int HeightSteps {get;private set;}
        internal int OriginX {get;private set;}
        internal int OriginY {get;private set;}
        internal int SpanX {get;private set;}
        internal int SpanY {get;private set;}
        internal int ArmSteps {get;private set;}
        internal int StrokeSteps {get;private set;}
        internal int MarkCount {get;private set;}
        internal static int PageSteps(double inches) {
            foreach(int steps in new[]{6096,4318,5588})
                if(Math.Abs(inches-steps/508d)<.002)return steps;
            return 0;
        }
        internal static bool Supported(double width,double height) {
            int x=PageSteps(width),y=PageSteps(height);
            return (x==6096 && y==6096) || (x==4318 && y==5588) || (x==5588 && y==4318);
        }
        internal static CutJob Page(double width,double height,string style,int[][] marks,
                int arm,int stroke,bool imported) {
            const string invalid="The registration marks do not match the selected page and cutter.";
            Require(Supported(width,height),"Use a Letter or 12 \u00d7 12 inch project.");
            Require(style=="5a" || style=="classic",invalid);
            int count=style=="classic"?3:4;
            Require(marks!=null && marks.Length==count && marks.All(m=>m!=null && m.Length==2),invalid);
            int w=PageSteps(width),h=PageSteps(height);
            int x=marks[0][0],y=marks[0][1],right=marks[1][0],bottom=marks[2][1];
            Require(x>=100 && y>=100 && right<=w-100 && bottom<=h-100 && x<right && y<bottom &&
                marks[1][1]==y && marks[2][0]==x && (count==3 || (marks[3][0]==right && marks[3][1]==bottom)),invalid);
            Require(arm>=100 && arm<=500 && stroke>=2 && stroke<=20 &&
                right-x>arm*2 && bottom-y>arm*2,invalid);
            if(!imported)Require(x==Origin && y==Origin && right==w-Origin && bottom==h-Origin &&
                arm==163 && stroke==10,invalid);
            return new CutJob{WidthSteps=w,HeightSteps=h,MarkCount=count,OriginX=x,OriginY=y,
                SpanX=right-x,SpanY=bottom-y,ArmSteps=arm,StrokeSteps=stroke};
        }
        bool Contains(int x,int y) {
            return x>=OriginX && x<=OriginX+SpanX && y>=OriginY && y<=OriginY+SpanY;
        }
        internal sealed class Layer {
            internal readonly string Name;
            internal readonly int Force,Speed,Passes;
            internal readonly int[][][] Paths;
            internal readonly Stroke[] Strokes;
            internal readonly int Left,Top;
            internal Layer(string name,int[] profile,int[][][] paths,int left,int top) {
                Left=left;Top=top;
                Name=name;Force=profile[0];Speed=profile[1];Passes=profile[2];Paths=paths;
                Strokes=paths.Select(ring=>new Stroke(ring,Passes,Left,Top)).ToArray();
            }
        }
        internal readonly List<Layer> Layers=new List<Layer>();
        internal int Commands {get;private set;}
        internal int Depth {get;private set;}
        internal int PerimeterX {get;private set;}
        internal int PerimeterY {get;private set;}
        internal bool PerimeterLimited {get;private set;}
        static void Require(bool pass,string why) {if(!pass)throw new InvalidDataException(why);}
        static void ValidateProfile(int[] profile) {
            Require(profile!=null && profile.Length==3 && profile[0]>=1 && profile[0]<=40 &&
                profile[1]>=1 && profile[1]<=30 && profile[2]>=1 && profile[2]<=10,"Invalid force, speed or pass count.");
        }
        void ValidatePaths(int[][][] paths,ref int budget,bool allowOpen=false) {
            Require(paths!=null,"Missing cut geometry.");
            foreach(var ring in paths) {
                Require(ring!=null && ring.Length>=(allowOpen?2:4) && ring.Length<=budget,"Invalid contour length.");
                budget-=ring.Length;
                long area=0;
                for(int i=0;i<ring.Length;i++) {
                    var xy=ring[i];
                    Require(xy!=null && xy.Length==2 && Contains(xy[0],xy[1]),
                        "A cut extends outside the registered area. Rebuild this sheet.");
                    if(i==0)continue;
                    var last=ring[i-1];
                    Require(xy[0]!=last[0] || xy[1]!=last[1],"Zero-length segment.");
                    area+=(long)last[0]*xy[1]-(long)last[1]*xy[0];
                }
                bool closed=ring[0].SequenceEqual(ring[ring.Length-1]);
                Require(closed ? ring.Length>=4 && area!=0 : allowOpen,"An outline is open or has no area.");
            }
        }
        // Calibration is a distinct class of job. Verify its full geometry
        // before selecting one cross and applying the current correction.
        void ValidateCrosses(CutPaths p) {
            const string error="The registration crosses differ from the built-in test sheet.";
            Require(p.red_inner && p.dot && p.red!=null && p.red.Length==0 &&
                p.perimeter!=null && p.perimeter.Length==0 && p.blue!=null && p.blue.Length==10,error);
            // Absolute page coordinates at 508 steps per inch.
            Require(p.blue[0]!=null && p.blue[0].Length==2 && p.blue[0][0]!=null && p.blue[0][0].Length==2,error);
            // Select one layout for the entire file. Old, already printed
            // sheets keep their original centers and 2.5-inch strokes.
            bool letter=WidthSteps==4318 && HeightSteps==5588;
            Require(letter || (WidthSteps==6096 && HeightSteps==6096),error);
            bool large=p.blue[0][0][0]==227;
            int left=letter?1170:large?1615:1270,top=letter?1480:left;
            int right=WidthSteps-left,bottom=HeightSteps-top,arm=letter?943:large?1388:635;
            Require(p.cross_arm==0 || p.cross_arm==arm,error);
            int[,] centers={{left,top},{right,top},{WidthSteps/2,HeightSteps/2},{left,bottom},{right,bottom}};
            for(int i=0;i<p.blue.Length;i++) {
                var line=p.blue[i];
                int x=centers[i/2,0],y=centers[i/2,1];
                int dx=i%2==0?arm:0,dy=i%2==0?0:arm;
                Require(line!=null && line.Length==2 && line[0]!=null && line[1]!=null &&
                    line[0].SequenceEqual(new[]{x-dx,y-dy}) && line[1].SequenceEqual(new[]{x+dx,y+dy}),error);
            }
        }
        // Page coordinates are X right, Y down in 0.05 mm steps. Translate
        // complete paths before GP-GL axis conversion, never the source data.
        int[][][] Shift(int[][][] paths,int x,int y) {
            return paths.Select(ring=>ring.Select(point=>{
                int a=point[0]+x,b=point[1]+y;
                Require(Contains(a,b),
                    "Calibration moves a cut outside the registered area. Reduce the offset or increase the sheet gap.");
                return new[]{a,b};
            }).ToArray()).ToArray();
        }
        int TrimShift(int[][] edge,int axis,int requested) {
            int start=axis==0?OriginX:OriginY,span=axis==0?SpanX:SpanY;
            int low=start-edge.Min(p=>p[axis]),high=start+span-edge.Max(p=>p[axis]);
            return Math.Max(low,Math.Min(requested,high));
        }
        static int Side(int[] a,int[] b,int[] p) {
            // Coordinates have been checked against the registered page.
            return Math.Sign((b[0]-a[0])*(p[1]-a[1])-(b[1]-a[1])*(p[0]-a[0]));
        }
        static bool Touch(int[] a,int[] b,int[] c,int[] d) {
            for(int k=0;k<2;k++)
                if(Math.Max(a[k],b[k])<Math.Min(c[k],d[k]) || Math.Max(c[k],d[k])<Math.Min(a[k],b[k]))return false;
            return Side(a,b,c)*Side(a,b,d)<=0 && Side(c,d,a)*Side(c,d,b)<=0;
        }
        static bool Inside(int[][] ring,int[][] edge) {
            // One interior point and no crossings suffice for a connected
            // ring. Check segments because the registration corners step in.
            bool inside=false;
            var p=ring[0];
            for(int i=1;i<edge.Length;i++) {
                var a=edge[i-1];var b=edge[i];
                if((a[1]>p[1])!=(b[1]>p[1]) && (Side(a,b,p)>0)==(b[1]>a[1]))inside=!inside;
                for(int j=1;j<ring.Length;j++)
                    if(Touch(a,b,ring[j-1],ring[j]))return false;
            }
            return inside;
        }
        internal static CutJob Create(CutPaths p,bool useRed,bool useBlue,int[] red,int[] blue,int shiftX=0,int shiftY=0,int targetIndex=-1,bool studio=false,string crossColors=null) {
            Require(p!=null && String.IsNullOrEmpty(p.error) && p.tool=="deepcut" && p.blade_depth==3,
                "Unsupported material profile. Rebuild this sheet with Sheet Maker.");
            Require(p.studio_lines==studio && !(studio && p.registration_crosses),"Unexpected Studio job type.");
            // A generated rear project has only two-point, open blue strokes.
            // Never relax contour validation for the ordinary front workflow.
            bool rear=p.side=="rear";
            if(rear)Require(!studio && !p.registration_crosses && !p.sheet_edits && p.red_inner &&
                !useRed && useBlue && p.red!=null && p.red.Length==0 && p.perimeter!=null &&
                p.perimeter.Length==0 && p.blue!=null && p.blue.Length>0 &&
                p.blue.All(line=>line!=null && line.Length==2),"Invalid back cut geometry.");
            var job=Page(p.width_in,p.height_in,p.registration,p.marks,p.arm_steps,p.stroke_steps,studio);
            job.Depth=p.blade_depth;
            Require(!p.sheet_edits || (!studio && !p.registration_crosses),"Invalid sheet assignment mode.");
            Require(crossColors==null || (p.registration_crosses && crossColors.Length==10 &&
                crossColors.All(c=>c=='r' || c=='b' || c=='-')),"Invalid cross color selection.");
            var redPaths=p.red;var bluePaths=p.blue;var perimeter=p.perimeter;
            if(p.registration_crosses) {
                job.ValidateCrosses(p);
                Require(targetIndex>=0 && targetIndex<5,"Select a single registration target before cutting.");
                var axes=new[]{2*targetIndex,2*targetIndex+1};
                var colors=crossColors??"bbbbbbbbbb";
                redPaths=axes.Where(i=>colors[i]=='r').Select(i=>p.blue[i]).ToArray();
                bluePaths=axes.Where(i=>colors[i]=='b').Select(i=>p.blue[i]).ToArray();
            } else {
                Require(targetIndex==-1,"Only a registration test sheet accepts a target selection.");
                int budget=200000;
                job.ValidatePaths(p.red,ref budget,studio);
                job.ValidatePaths(p.blue,ref budget,studio || rear);
                job.ValidatePaths(p.perimeter,ref budget);
            }
            Require(p.perimeter.Length<=1,"Unexpected perimeter geometry.");
            Require(useRed || useBlue,"Select a cut color.");
            bool edge=p.perimeter.Length==1;
            if(useRed) {
                ValidateProfile(red);
                Require(redPaths.Length>0 || (p.red_inner && edge),"No red paths in this project.");
            }
            if(useBlue) {
                ValidateProfile(blue);
                Require(bluePaths.Length>0 || (!p.red_inner && edge),"No blue paths in this project.");
            }
            Require(shiftX>=-20 && shiftX<=20 && shiftY>=-20 && shiftY<=20,
                "Calibration must be within 20 steps of zero on each axis.");
            bool cutEdge=edge && (p.red_inner?useRed:useBlue);
            if(shiftX!=0 || shiftY!=0) {
                redPaths=job.Shift(redPaths,shiftX,shiftY);
                bluePaths=job.Shift(bluePaths,shiftX,shiftY);
                if(edge) {
                    // Only the sheet trim can take a smaller rigid shift.
                    // Check both inks even if the user sends them separately.
                    var outline=p.perimeter[0];
                    Require(outline.Length<=13,"Unexpected sheet perimeter for calibration.");
                    int x=job.TrimShift(outline,0,shiftX),y=job.TrimShift(outline,1,shiftY);
                    perimeter=job.Shift(p.perimeter,x,y);
                    foreach(var ring in redPaths.Concat(bluePaths))
                        Require(Inside(ring,perimeter[0]),"Calibration would touch or cross the sheet perimeter. Reduce the offset or increase the sheet gap.");
                    if(cutEdge) {
                        job.PerimeterX=x;job.PerimeterY=y;
                        job.PerimeterLimited=x!=shiftX || y!=shiftY;
                    }
                }
            }
            // The saved inner color can differ on early Sheet Maker projects.
            // Keep the backing stable until all sticker contours are complete.
            foreach(bool r in (studio || p.sheet_edits?new[]{true,false}:new[]{p.red_inner,!p.red_inner})) {
                if(!(r?useRed:useBlue))continue;
                var paths=r?redPaths:bluePaths;
                var name=rear?"Blue \u00b7 Back cut":studio || p.sheet_edits?(r?"Red":"Blue"):p.registration_crosses?(r?"Red cross":"Blue cross"):(r?"Red \u00b7 Cut 1":"Blue \u00b7 Cut 2");
                if(paths.Length!=0)job.Layers.Add(new Layer(name,r?red:blue,paths,job.OriginX,job.OriginY));
            }
            if(cutEdge)
                job.Layers.Add(new Layer(p.red_inner?"Red perimeter":"Blue perimeter",p.red_inner?red:blue,perimeter,job.OriginX,job.OriginY));
            job.Commands=job.Layers.Sum(layer=>layer.Strokes.Sum(s=>s.Count));
            Require(job.Commands>0,"No paths to cut.");
            if(p.registration_crosses)job.CheckCrossPackets(p,targetIndex,shiftX,shiftY);
            return job;
        }
        // Compare the actual outgoing Y,X commands to the original printed
        // target. Check every pass and lift before registration can begin.
        void CheckCrossPackets(CutPaths source,int target,int x,int y) {
            const string error="The test cross does not match the saved correction. No cut was sent.";
            foreach(var layer in Layers)for(int k=0;k<layer.Strokes.Length;k++) {
                var points=layer.Paths[k];
                int axis=points[0][1]==points[1][1]?0:1;
                var original=source.blue[2*target+axis];
                var commands=layer.Strokes[k].Packets.SelectMany(packet=>
                    Encoding.ASCII.GetString(packet).Split(new[]{(char)3},StringSplitOptions.RemoveEmptyEntries)).ToArray();
                Require(commands.Length==layer.Passes+2,error);
                for(int j=0;j<commands.Length;j++) {
                    bool lift=j==commands.Length-1;
                    int[] point=original[(lift?layer.Passes:j)%2];
                    string expected=String.Format(CultureInfo.InvariantCulture,"{0}{1},{2}",
                        j==0 || lift?'M':'D',point[1]-OriginY+y,point[0]-OriginX+x);
                    Require(commands[j]==expected,error);
                }
            }
        }
        internal static string Point(char verb,int[] xy,int left,int top) {
            return String.Format(CultureInfo.InvariantCulture,"{0}{1},{2}",verb,xy[1]-top,xy[0]-left);
        }
        // A physical stroke has one approach, uninterrupted draws and one
        // lift at its last endpoint. A different stroke, including a hole
        // or the second line of a cross, needs a pen-up travel move.
        internal sealed class Stroke {
            internal const int PacketBytes=500;
            internal readonly byte[][] Packets;
            internal readonly int Count,ReadyTimeout;
            internal Stroke(int[][] ring,int passes,int left,int top) {
                if(passes>1 && !ring[0].SequenceEqual(ring[ring.Length-1])) {
                    // Repeat open drawings in reverse so no pass closes the
                    // path or cuts a chord back to the first point.
                    var line=ring;
                    int n=line.Length-1;
                    ring=Enumerable.Range(0,passes*n+1)
                        .Select(i=>line[(i/n)%2==0?i%n:n-i%n]).ToArray();
                    passes=1;
                }
                Count=2+(ring.Length-1)*passes;
                var packets=new List<byte[]>();
                var chunk=new StringBuilder(PacketBytes);
                string lift=Point('M',ring[ring.Length-1],left,top)+"\x03";
                chunk.Append(Point('M',ring[0],left,top)+"\x03");
                var draws=new string[ring.Length-1];
                long travel=0;
                for(int i=1;i<ring.Length;i++) {
                    draws[i-1]=Point('D',ring[i],left,top)+"\x03";
                    travel+=Math.Abs(ring[i][0]-ring[i-1][0])+Math.Abs(ring[i][1]-ring[i-1][1]);
                }
                for(int pass=0;pass<passes;pass++) {
                    for(int i=0;i<draws.Length;i++) {
                        // Never split a command. Send the last draw and
                        // final lift together even at a packet boundary.
                        int reserve=(pass+1==passes && i+1==draws.Length)?lift.Length:0;
                        if(chunk.Length+draws[i].Length+reserve>PacketBytes) {
                            packets.Add(Encoding.ASCII.GetBytes(chunk.ToString()));
                            chunk.Clear();
                        }
                        chunk.Append(draws[i]);
                    }
                }
                chunk.Append(lift);
                packets.Add(Encoding.ASCII.GetBytes(chunk.ToString()));
                Packets=packets.ToArray();
                // Scale the idle deadline for long, slow contours instead
                // of stopping the cutter every 600 mm to reset the timer.
                long units=travel*passes;
                ReadyTimeout=(int)Math.Min(3600000L,120000L*Math.Max(1L,(units+11999)/12000));
            }
        }
        internal static IEnumerable<string> Moves(Layer layer) {
            // Logical trajectory, independent of USB packetization.
            foreach(var ring in layer.Paths) {
                yield return Point('M',ring[0],layer.Left,layer.Top);
                for(int pass=0;pass<layer.Passes;pass++) {
                    if(!ring[0].SequenceEqual(ring[ring.Length-1]) && pass%2!=0)
                        for(int i=ring.Length-2;i>=0;i--)yield return Point('D',ring[i],layer.Left,layer.Top);
                    else for(int i=1;i<ring.Length;i++)yield return Point('D',ring[i],layer.Left,layer.Top);
                }
                yield return Point('M',ring[layer.Passes%2==0?0:ring.Length-1],layer.Left,layer.Top);
            }
        }
    }
}
