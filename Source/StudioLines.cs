using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;

namespace StickerSheet {
    internal sealed class StudioLine {
        public string name {get;set;}
        public string design {get;set;}
        public string color {get;set;}
        public string automatic {get;set;}
        public int[][] points {get;set;}
        public bool closed {get;set;}
        public bool perimeter {get;set;}
        public bool artwork {get;set;}
        internal string original;
        internal PointF[] ScreenPath;
    }

    internal static class StudioDetection {
        internal static string[] Detect(PrintProject project,string[] pending) {
            // Use the geometry analysis cached at import. Preserve manual
            // assignments on paths which cannot be paired unambiguously.
            return project.lines.Select((l,i)=>l.automatic??pending[i]).ToArray();
        }
    }

    internal sealed partial class PrintProject {
        public string side {get;set;}
        public string front_sha256 {get;set;}
        internal bool IsRear {get{return side=="rear";}}
        public StudioLine[] lines {get;set;}
        public bool registered {get;set;}
        public string registration {get;set;}
        public bool studio_printable {get;set;}
        public int[][] marks {get;set;}
        public int arm_steps {get;set;}
        public int stroke_steps {get;set;}
        internal string SizeLabel {
            get {
                if(width_in<=0 || height_in<=0)return "Unknown size";
                bool letter=CutJob.Supported(width_in,height_in) && Math.Abs(width_in-12)>.01;
                return String.Format("{0}{1:0.##} \u00d7 {2:0.##} in",letter?"Letter  ":"",width_in,height_in);
            }
        }
        internal CutJob CheckedPage() {
            return CutJob.Page(width_in,height_in,registration,marks,arm_steps,stroke_steps,studioOnly);
        }
        internal void VerifyPage(CutPaths p) {
            if(p!=null && (p.side=="rear")!=IsRear)
                throw new InvalidDataException("The sheet side changed. Reload this tab before cutting.");
            if(p!=null && IsRear && (!hasBlue || p.blue==null || p.blue.Length>2*copies || p.dot!=dot))
                throw new InvalidDataException("The back cuts do not match this preview. Regenerate the rear sheet.");
            if(p==null || p.registration!=registration || p.marks==null || marks==null ||
                p.marks.Length!=marks.Length || p.arm_steps!=arm_steps || p.stroke_steps!=stroke_steps ||
                Math.Abs(p.width_in-width_in)>.0001 || Math.Abs(p.height_in-height_in)>.0001 ||
                !p.marks.Zip(marks,(a,b)=>a!=null && b!=null && a.SequenceEqual(b)).All(x=>x))
                throw new InvalidDataException("The marks or page size changed. Reload this tab before cutting.");
        }
        public bool page_art {get;set;}
        public string line_note {get;set;}
        internal bool ShowArt=true;
        public float[] studio_marks {get;set;}
        internal bool HasMarks {get{return registration!="none" &&
            (!studioOnly || (studio_marks!=null && studio_marks.Length==(registration=="classic"?20:32)));}}
        internal bool HasLines {get{return lines!=null && lines.Length>0;}}
        internal bool EditedLines {get;private set;}
        internal string AssignmentCodes {get{return new string(Array.ConvertAll(lines,
            l=>l.color=="red"?'r':l.color=="blue"?'b':'-'));}}
        internal bool TargetUses(int target,string color) {
            if(!registration_crosses)return true;
            if(target<0 || target>=5)return false;
            if(!HasLines)return color=="blue";
            return lines.Length==10 && (lines[2*target].color==color || lines[2*target+1].color==color);
        }
        internal void DrawMarks(Graphics g,RectangleF page) {
            if(!IncludeMarks || studio_marks==null || studio_marks.Length!=(registration=="classic"?20:32))return;
            var state=g.Save();
            try {
                g.SmoothingMode=SmoothingMode.AntiAlias;
                // Coordinates are fractions of the physical page. Thicken
                // hairlines to a single display pixel only at small zooms.
                using(var matrix=g.Transform) {
                    float dx=1/Math.Max(.0001f,Math.Abs(matrix.Elements[0]));
                    float dy=1/Math.Max(.0001f,Math.Abs(matrix.Elements[3]));
                    for(int i=0;i<studio_marks.Length;i+=4) {
                        float w=studio_marks[i+2]*page.Width,h=studio_marks[i+3]*page.Height;
                        float x=page.Left+studio_marks[i]*page.Width,y=page.Top+studio_marks[i+1]*page.Height;
                        float sw=Math.Max(dx,w),sh=Math.Max(dy,h);
                        g.FillRectangle(Brushes.Black,x+(w-sw)/2,y+(h-sh)/2,sw,sh);
                    }
                }
            } finally {g.Restore(state);}
        }
        internal bool StudioCut {get{return studioOnly && HasLines && HasMarks && registered && !String.IsNullOrEmpty(sha256)
            && sha256.Length==64 && CutJob.Supported(width_in,height_in);}}
        internal void PrepareLines() {
            if(!HasLines)return;
            if(width_in<=0 || height_in<=0 || lines.Length>4096 ||
               lines.Any(l=>l==null || l.points==null || l.points.Length<2) ||
               lines.Sum(l=>(long)l.points.Length)>200000) {lines=null;return;}
            foreach(var l in lines) {
                if(l.points.Any(p=>p==null || p.Length!=2)) {lines=null;return;}
                l.original=l.color;
                l.ScreenPath=Array.ConvertAll(l.points,p=>new PointF(p[0],p[1]));
            }
            ApplyColors(lines.Select(l=>l.original).ToArray());
        }
        internal void ApplyColors(string[] colors) {
            if(!HasLines || colors==null || colors.Length!=lines.Length ||
               colors.Any(c=>c!="red" && c!="blue" && c!="none"))
                throw new InvalidDataException("Invalid Studio line assignments. Reload this tab.");
            for(int i=0;i<lines.Length;i++)lines[i].color=colors[i];
            hasRed=colors.Contains("red");hasBlue=colors.Contains("blue");
            EditedLines=lines.Any(l=>l.color!=l.original);
        }
        internal string LineCount(bool redLayer) {
            var n=lines.Count(l=>l.color==(redLayer?"red":"blue"));
            return n+(n==1?" line":" lines");
        }
        internal StudioLine[] CrossPair(int target) {
            // Both calibration formats store the horizontal stroke first.
            if(lines!=null && lines.Length==10)return new[]{lines[target*2],lines[target*2+1]};
            // A preview can have a verified calibration template but no editable
            // vector data. Reconstruct only the selected pair for display.
            bool letter=cross_arm==943,large=cross_arm==1388;
            int left=letter?1170:large?1615:1270,top=letter?1480:left;
            int arm=letter?943:large?1388:635;
            int width=letter?4318:6096,height=letter?5588:6096;
            int x=target==2?width/2:target==0 || target==3?left:width-left;
            int y=target==2?height/2:target<2?top:height-top;
            return new[]{
                new StudioLine{color="blue",ScreenPath=new[]{new PointF(x-arm,y),new PointF(x+arm,y)}},
                new StudioLine{color="blue",ScreenPath=new[]{new PointF(x,y-arm),new PointF(x,y+arm)}}
            };
        }
        internal void DrawStudioLines(Graphics g,Rectangle rect,bool showRed,bool showBlue,
                StudioLine[] cross=null,int shiftX=0,int shiftY=0) {
            if((cross==null && !HasLines) || (!showRed && !showBlue))return;
            var state=g.Save();
            try {
                g.SetClip(rect,CombineMode.Intersect);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                float sx=(float)(rect.Width/(508*width_in));
                float sy=(float)(rect.Height/(508*height_in));
                g.TranslateTransform(rect.Left+sx*shiftX,rect.Top+sy*shiftY);g.ScaleTransform(sx,sy);
                // The original blue overlay uses a 0.24 mm stroke. Edited
                // assignments retain the standard red/blue vector styling.
                bool original=cross!=null && !EditedLines;
                float ink=original?4.8f:Math.Max(1.6f/Math.Min(sx,sy),2f);
                using(var r=new Pen(Color.FromArgb(223,31,52),ink))
                using(var b=new Pen(original?Color.Blue:Color.FromArgb(14,89,224),ink)) {
                    r.LineJoin=b.LineJoin=LineJoin.Round;
                    foreach(var l in cross??lines) {
                        if(showRed && l.color=="red")g.DrawLines(r,l.ScreenPath);
                        if(showBlue && l.color=="blue")g.DrawLines(b,l.ScreenPath);
                    }
                }
            } finally {g.Restore(state);}
        }
    }

    // Freeze the colors when opening the review. The worker independently
    // re-reads the project. Verify every returned point against this preview.
    internal sealed class StudioSelection {
        internal readonly string Choices;
        internal readonly bool External,Test;
        internal string WorkerCodes {get{return Test?null:Choices;}}
        readonly StudioLine[] source;
        internal StudioSelection(PrintProject sheet,int mode) {
            External=sheet.studioOnly;Test=sheet.registration_crosses;
            if((External?!sheet.StudioCut:!sheet.HasLines) || mode<1 || mode>3)
                throw new InvalidDataException("Check the registered page.");
            source=sheet.lines;
            Choices=!External?sheet.AssignmentCodes:new string(Array.ConvertAll(source,l=>
                l.color=="red" && (mode&1)!=0?'r':l.color=="blue" && (mode&2)!=0?'b':'-'));
        }
        static bool Match(int[][] a,int[][] b) {
            return b!=null && a.Length==b.Length && a.Zip(b,(p,q)=>q!=null && p.SequenceEqual(q)).All(ok=>ok);
        }
        internal void Verify(CutPaths paths) {
            const string error="The cut paths differ from the preview. Reload the tab and check the assignments.";
            if(Test) {
                if(paths==null || !paths.registration_crosses || paths.studio_lines || paths.sheet_edits ||
                   paths.blue==null || paths.blue.Length!=10 || source.Length!=10)throw new InvalidDataException(error);
                for(int i=0;i<10;i++)if(!Match(source[i].points,paths.blue[i]))throw new InvalidDataException(error);
                return;
            }
            if(paths==null || paths.studio_lines!=External || paths.sheet_edits==External || paths.registration_crosses || paths.red==null ||
               paths.blue==null || paths.perimeter==null)throw new InvalidDataException(error);
            int r=0,b=0,p=0;
            for(int i=0;i<source.Length;i++) {
                char c=Choices[i];
                if(c=='-')continue;
                var line=source[i];
                if(line.perimeter && (c=='r')!=paths.red_inner)throw new InvalidDataException(error);
                int index=line.perimeter?p++:c=='r'?r++:b++;
                var group=line.perimeter?paths.perimeter:c=='r'?paths.red:paths.blue;
                if(index>=group.Length || !Match(line.points,group[index]))throw new InvalidDataException(error);
            }
            if(r!=paths.red.Length || b!=paths.blue.Length || p!=paths.perimeter.Length || r+b+p==0)
                throw new InvalidDataException(error);
        }
    }
}
