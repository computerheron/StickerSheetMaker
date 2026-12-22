using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Threading;

namespace StickerSheet {
    // Logo bytes are immutable and shared by all copies / undo states.
    internal sealed partial class BackLogo {
        internal readonly string Name, Id;
        internal readonly byte[] Bytes;
        internal readonly double Aspect;
        internal BackLogo(string name,byte[] bytes) {
            Name=name;Bytes=bytes;
            using(var sha=System.Security.Cryptography.SHA256.Create())Id=Convert.ToBase64String(sha.ComputeHash(bytes));
            using(var data=new MemoryStream(bytes))
            using(var img=Image.FromStream(data))Aspect=(double)img.Width/img.Height;
        }
        internal Bitmap ImageForDrawing() {
            using(var data=new MemoryStream(Bytes))
            using(var img=Image.FromStream(data)) {
                var b=new Bitmap(img.Width,img.Height,PixelFormat.Format32bppPArgb);
                using(var g=Graphics.FromImage(b))g.DrawImageUnscaled(img,0,0);
                return b;
            }
        }
    }

    internal sealed class BackCopy {
        internal string Source;
        internal PointF Anchor; // Last front center. Logo and cut offsets use local, readable rear axes.
        internal BackLogo Logo;
        internal decimal Clearance;
        internal bool Tile,OmitCut;
        internal decimal LogoScale=1m; // Multiplier on the clearance-fitted logo or tile.
        internal double LogoRotation,TileAngle,Rotation; // Clockwise angles relative to the sticker.
        internal PointF LogoOffset, CutOffset;
        internal void Place(BackLogo artwork) {
            Logo=artwork;
            LogoOffset=PointF.Empty;
            LogoScale=1m;
            LogoRotation=0;
        }
        internal BackCopy Copy(){return (BackCopy)MemberwiseClone();}
    }

    internal sealed class BackPlan {
        internal bool Dot, Cut, FlipY;
        internal int Force,Speed,Passes;
        internal BackCopy Default=new BackCopy();
        internal BackCopy[] Copies=new BackCopy[0];
        internal bool HasArt {get{return Copies.Any(x=>x.Logo!=null);}}
        internal int CutCount {get{return Cut?Copies.Count(c=>!c.OmitCut):0;}}
        internal bool HasOutput {get{return CutCount>0 || HasArt;}}
        internal BackPlan Copy() {
            var copy=(BackPlan)MemberwiseClone();
            copy.Default=Default.Copy();copy.Copies=Copies.Select(c=>c.Copy()).ToArray();
            return copy;
        }
        internal void Configure(MakerSettings p) {
            Dot=p.RearDot;Cut=p.BackCut;FlipY=p.FlipTopBottom;
            Force=p.RearForce;Speed=p.RearSpeed;Passes=p.RearPasses;
            Default.Clearance=p.RearClearance;Default.Tile=p.Tiling;Default.Rotation=p.RearRotation;
            Default.TileAngle=(double)p.TileAngle;
        }
        internal BackPlan(MakerSettings p){Configure(p);}

        // Pair the smaller set with distinct positions from the larger one.
        // Reserve all stationary copies first. For a sort that also adds extras,
        // move the old styles to nearby new rows before assigning the extras.
        // Coordinates break ties, so the packer's row order cannot affect styles.
        static int[] Pair(PointF[] from,PointF[] to) {
            var used=new bool[to.Length];
            var pairs=new int[from.Length];
            for(int i=0;i<from.Length;i++) {
                int k=from[i]==to[i] && !used[i]?i:Nearest(from[i],to,used,.00000001);
                pairs[i]=k;
                if(k>=0)used[k]=true;
            }
            foreach(int i in Enumerable.Range(0,from.Length).Where(j=>pairs[j]<0)
                    .OrderBy(j=>from[j].X).ThenBy(j=>from[j].Y)) {
                int k=Nearest(from[i],to,used,Double.PositiveInfinity);
                pairs[i]=k;used[k]=true;
            }
            return pairs;
        }
        static int Nearest(PointF point,PointF[] candidates,bool[] used,double limit) {
            int best=-1;
            for(int i=0;i<candidates.Length;i++) {
                if(used!=null && used[i])continue;
                var p=candidates[i];
                double dx=point.X-p.X,dy=point.Y-p.Y,d=dx*dx+dy*dy;
                if(d<limit || (best>=0 && d==limit && (p.X<candidates[best].X ||
                    (p.X==candidates[best].X && p.Y<candidates[best].Y)))) {
                    best=i;limit=d;
                    if(d==0)break;
                }
            }
            return best;
        }
        internal BackPlan Match(string[] sources,PointF[] centers) {
            var next=(BackPlan)MemberwiseClone();
            next.Default=Default.Copy();
            var result=next.Copies=new BackCopy[sources.Length];
            var bySource=Copies.ToLookup(c=>c.Source,StringComparer.OrdinalIgnoreCase);
            var uniform=Copies.FirstOrDefault(c=>c.Logo!=null);
            bool global=uniform!=null && Copies.All(c=>(c.Logo==null || c.Logo.Id==uniform.Logo.Id) &&
                c.Clearance==uniform.Clearance && c.Tile==uniform.Tile &&
                c.LogoScale==uniform.LogoScale && c.LogoRotation==uniform.LogoRotation &&
                c.TileAngle==uniform.TileAngle);
            foreach(var design in Enumerable.Range(0,sources.Length).GroupBy(i=>sources[i],StringComparer.OrdinalIgnoreCase)) {
                var old=bySource[design.Key].ToArray();
                var rows=design.ToArray();
                var prior=old.Select(c=>c.Anchor).ToArray();
                var current=rows.Select(i=>centers[i]).ToArray();
                bool growing=old.Length<=rows.Length;
                var pairs=growing?Pair(prior,current):Pair(current,prior);
                for(int j=0;j<pairs.Length;j++) {
                    int i=rows[growing?pairs[j]:j];
                    result[i]=old[growing?j:pairs[j]].Copy();
                }
                // Extras can inherit only from the nearest surviving copy in
                // its NEW position, never from another newly added copy.
                var donors=old.Length<rows.Length?pairs.Select(j=>current[j]).ToArray():current;
                foreach(int i in rows) {
                    var item=result[i];
                    if(item==null) {
                        int k=Nearest(centers[i],donors,null,Double.PositiveInfinity);
                        item=k<0?Default.Copy():old[k].Copy();
                        // Deleting a pair is specific to that physical copy.
                        item.OmitCut=false;
                        if(global && item.Logo==null) {
                            item.Logo=uniform.Logo;item.Clearance=uniform.Clearance;item.Tile=uniform.Tile;
                            item.LogoScale=uniform.LogoScale;item.LogoRotation=uniform.LogoRotation;
                            item.TileAngle=uniform.TileAngle;
                        }
                        result[i]=item;
                    }
                    item.Source=sources[i];item.Anchor=centers[i];
                }
            }
            return next;
        }
    }

    // Front placements are degrees clockwise and millimetres about the artwork
    // origin. Editor coordinates are inches, at the actual physical paper size.
    internal sealed class SheetScene : IDisposable {
        internal readonly Result Result;
        internal readonly double W,H;
        internal readonly PointF[] Perimeter,Dot;
        internal string[] Sources;
        internal double[][] Poses;
        internal BackPlan Plan;
        internal double[][] Initial;
        internal int Count {get{return Poses.Length;}}
        internal Job Job {get{return Result.design;}}
        internal Report Info {get{return Result.info;}}
        internal const double Mm=25.4;
        internal const double Overrun=.020;
        readonly PointF[][] localRear;
        readonly Dictionary<string,RectangleF> fitted=new Dictionary<string,RectangleF>();
        readonly Dictionary<int,Bitmap> thumbs=new Dictionary<int,Bitmap>();
        readonly Dictionary<BackLogo,Bitmap> logos=new Dictionary<BackLogo,Bitmap>();
        internal SheetScene(Result result,BackPlan plan) {
            Result=result;
            if(result==null || Info.shapes==null || Info.placements==null || Info.placements.Length==0 ||
               Info.copies!=Info.placements.Length)throw new IOException("Generate a fresh sheet to edit its layout.");
            W=Job.paper=="letter"?8.5:12;H=Job.paper=="letter"?11:12;
            Initial=Info.placements;Poses=CloneRows(Initial);
            Perimeter=Points(Info.sheet_edge);Dot=Points(Info.dot_path);
            localRear=new PointF[Info.shapes.Length][];
            RefreshOutlines();
            Sources=Poses.Select(p=>Job.stickers==null?Job.source:Job.stickers[(int)p[0]].source).ToArray();
            Plan=plan.Match(Sources,Enumerable.Range(0,Count).Select(Center).ToArray());
        }
        public void Dispose() {
            foreach(var b in thumbs.Values)b.Dispose();
            foreach(var b in logos.Values)b.Dispose();
            thumbs.Clear();logos.Clear();
        }
        internal static double[][] CloneRows(double[][] p){return p.Select(r=>(double[])r.Clone()).ToArray();}
        // Keep the original design IDs until Apply. The draft still uses the
        // source report's outlines and thumbnails, even after a whole design
        // disappears. Never modify the cached report or its placement rows.
        internal void RemoveCopies(HashSet<int> selected) {
            var keep=Enumerable.Range(0,Count).Where(i=>!selected.Contains(i)).ToArray();
            Poses=keep.Select(i=>Poses[i]).ToArray();
            Initial=keep.Select(i=>Initial[i]).ToArray();
            Sources=keep.Select(i=>Sources[i]).ToArray();
            Plan.Copies=keep.Select(i=>Plan.Copies[i]).ToArray();
            InvalidateGuides();
        }
        internal double[] FindRoom(int donor,CancellationToken token) {
            var job=Job.Copy();
            job.previous=Poses;job.fill_index=donor;
            var outlines=Info.shapes.Select(s=>s.outer).ToArray();
            var result=Engine.Run(job,job.Key(),token,delegate{},false,"duplicate",outlines);
            var rows=result.info.placements;
            if(rows==null || rows.Length!=1 || (rows[0].Length!=4 && rows[0].Length!=5) ||
                rows[0][0]!=Design(donor) || RowScale(rows[0])!=Scale(donor))
                throw new IOException("The new sticker placement was invalid.");
            return rows[0];
        }
        internal void AddCopy(int donor,double[] row) {
            var style=Plan.Copies[donor].Copy();
            style.OmitCut=false;
            Poses=Poses.Concat(new[]{row}).ToArray();
            Initial=Initial.Concat(new[]{(double[])row.Clone()}).ToArray();
            Sources=Sources.Concat(new[]{Sources[donor]}).ToArray();
            style.Anchor=Center(Count-1);
            Plan.Copies=Plan.Copies.Concat(new[]{style}).ToArray();
            InvalidateGuides();
        }
        // Initial is replaced on every copy-list edit. Removing one design and
        // adding another may leave the total count unchanged.
        internal bool Removed {get{return Initial!=Info.placements;}}
        internal Job ManualJob(Job source) {
            if(Count==0)throw new IOException("Add at least one sticker before exporting.");
            var rows=CloneRows(Poses);
            var job=source.Copy();
            if(Removed) {
                // Make the surviving quantities explicit, including for a
                // formerly auto-filled sheet. The worker requires dense IDs
                // and a positive count for every submitted design.
                var members=source.stickers??new[]{source};
                var counts=new int[members.Length];
                var map=new int[members.Length];
                foreach(var row in rows)counts[(int)row[0]]++;
                var active=new List<Job>();
                for(int i=0;i<members.Length;i++)if(counts[i]>0) {
                    map[i]=active.Count;
                    var sticker=members[i].Copy();
                    sticker.count=counts[i];sticker.beforeFill=null;
                    sticker.manual=sticker.balance=sticker.hard=sticker.shapes=false;
                    sticker.minimum_counts=null;sticker.previous=null;
                    active.Add(sticker);
                }
                foreach(var row in rows)row[0]=map[(int)row[0]];
                job=active[0].Copy();job.stickers=active.ToArray();
            }
            job.manual=true;job.previous=rows;job.balance=job.hard=false;
            job.minimum_counts=null;job.fill_index=job.fill_limit=null;
            return job;
        }
        internal static PointF Pt(double x,double y){return new PointF((float)x,(float)y);}
        internal static PointF Add(PointF a,PointF b){return Pt(a.X+b.X,a.Y+b.Y);}
        internal static PointF Sub(PointF a,PointF b){return Pt(a.X-b.X,a.Y-b.Y);}
        internal static PointF Rotate(PointF p,double degrees) {
            double t=degrees*Math.PI/180,c=Math.Cos(t),s=Math.Sin(t);return Pt(c*p.X-s*p.Y,s*p.X+c*p.Y);
        }
        internal static PointF[] Points(double[] data) {
            var a=new PointF[data.Length/2];
            for(int i=0;i<a.Length;i++)a[i]=Pt(data[i*2]/Mm,data[i*2+1]/Mm);
            return a;
        }
        internal static RectangleF Bounds(PointF[] a) {
            float l=a[0].X,r=l,t=a[0].Y,b=t;
            for(int i=1;i<a.Length;i++){l=Math.Min(l,a[i].X);r=Math.Max(r,a[i].X);b=Math.Max(b,a[i].Y);t=Math.Min(t,a[i].Y);}
            return RectangleF.FromLTRB(l,t,r,b);
        }
        internal int Design(int i){return (int)Poses[i][0];}
        static double RowScale(double[] row){return row.Length>4?row[4]:1;}
        internal double Scale(int i){return RowScale(Poses[i]);}
        internal void Resize(int i,double[] startingRow,PointF fixedCornerInches,double factor) {
            if(!(factor>0) || Double.IsInfinity(factor))return;
            double x=fixedCornerInches.X*Mm,y=fixedCornerInches.Y*Mm;
            double size=Math.Min(100,Math.Max(.01,RowScale(startingRow)*factor));
            factor=size/RowScale(startingRow);
            if(factor==1)Poses[i]=(double[])startingRow.Clone();
            else Poses[i]=new[]{startingRow[0],startingRow[1],x+(startingRow[2]-x)*factor,
                y+(startingRow[3]-y)*factor,size};
            InvalidateGuides();
        }
        internal SheetShape Shape(int i){return Info.shapes[Design(i)];}
        internal PointF Origin(int i){return Pt(Poses[i][2]/Mm,Poses[i][3]/Mm);}
        internal PointF Map(int i,PointF local){return Add(Origin(i),Rotate(Pt(local.X*Scale(i),local.Y*Scale(i)),Poses[i][1]));}
        internal static PointF PlacementCenter(double[] row,double width,double height) {
            double half=RowScale(row)/(2*Mm);
            return Add(Pt(row[2]/Mm,row[3]/Mm),Rotate(Pt(width*half,height*half),row[1]));
        }
        internal PointF Center(int i){return PlacementCenter(Poses[i],Shape(i).width,Shape(i).height);}
        internal PointF Mirror(PointF p){return Plan.FlipY?Pt(p.X,H-p.Y):Pt(W-p.X,p.Y);}
        internal double RearAngle(int i){return (Plan.FlipY?180:0)-Poses[i][1];}
        internal double LogoAngle(int i) {
            var b=Plan.Copies[i];
            return RearAngle(i)+(b.Tile?b.TileAngle:b.LogoRotation);
        }
        internal PointF RearLocal(int i,PointF v){return Add(Mirror(Origin(i)),Rotate(v,RearAngle(i)));}
        internal PointF[] Project(int i,double[] ring,bool back) {
            var a=new PointF[ring.Length/2];
            double[] p=Poses[i];
            double t=p[1]*Math.PI/180,c=Math.Cos(t)*Scale(i),s=Math.Sin(t)*Scale(i);
            for(int k=0;k<a.Length;k++) {
                double x=ring[2*k],y=ring[2*k+1];
                var u=Pt((p[2]+c*x-s*y)/Mm,(p[3]+s*x+c*y)/Mm);
                a[k]=back?Mirror(u):u;
            }
            return a;
        }
        internal PointF[] Outline(int i,bool back){return Project(i,Shape(i).outer,back);}
        internal void SetAngle(int i,double angle) {
            PointF center=Center(i);
            Poses[i][1]=(angle%360+360)%360;
            Move(i,Sub(center,Center(i)));
        }
        internal void Move(int i,PointF d){InvalidateGuides();Poses[i][2]+=d.X*Mm;Poses[i][3]+=d.Y*Mm;}
        internal void MoveRear(int i,PointF d,bool cut) {
            BackCopy b=Plan.Copies[i];
            if(cut && b.OmitCut)return;
            var change=Rotate(d,-RearAngle(i));
            if(cut)b.CutOffset=Add(b.CutOffset,change);
            else b.LogoOffset=Add(b.LogoOffset,change);
        }
        internal PointF[] RearDot {get {return Array.ConvertAll(Dot,Mirror);}}
        bool? overDot;
        bool dotFlip;
        internal void InvalidateGuides(){overDot=null;}
        internal bool DotOnSticker {
            get {
                if(!Plan.Dot)return false;
                if(!overDot.HasValue || Plan.FlipY!=dotFlip) {
                    dotFlip=Plan.FlipY;
                    var points=RearDot;
                    var dot=Bounds(points);
                    overDot=false;
                    for(int i=0;i<Count;i++) {
                        var path=Outline(i,true);
                        if(Bounds(path).IntersectsWith(dot) && !RearNative.Spaced(path,points,.00001)){overDot=true;break;}
                    }
                }
                return overDot.Value;
            }
        }
        internal void SyncAnchors(){for(int i=0;i<Count;i++)Plan.Copies[i].Anchor=Center(i);}
        void RefreshOutlines() {
            for(int d=0;d<localRear.Length;d++)
                localRear[d]=Points(Info.shapes[d].outer).Select(u=>Pt(-u.X,u.Y)).ToArray();
            fitted.Clear();InvalidateGuides();
        }
        // Check the whole logo frame. A corner-only check misses inward notches.
        bool ExtendsPastGuide(int i,RectangleF rect) {
            var outline=Outline(i,true);
            var center=Pt(rect.X+rect.Width/2,rect.Y+rect.Height/2);
            if(!Interior(outline,center))return true;
            double angle=-LogoAngle(i)*Math.PI/180,c=Math.Cos(angle),s=Math.Sin(angle);
            double w=rect.Width/2-.00001,h=rect.Height/2-.00001;
            var prev=Rotate(Sub(outline[outline.Length-1],center),-LogoAngle(i));
            double x=prev.X,y=prev.Y;
            foreach(var p in outline) {
                double u=p.X-center.X,v=p.Y-center.Y,a=u*c-v*s,b=u*s+v*c;
                // Separating axes of this segment and the logo rectangle.
                if(Math.Min(a,x)<w && Math.Max(a,x)>-w && Math.Min(b,y)<h && Math.Max(b,y)>-h &&
                    Math.Abs(a*y-b*x)<w*Math.Abs(b-y)+h*Math.Abs(a-x))return true;
                x=a;y=b;
            }
            return false;
        }
        internal string Regenerate() {
            // Poses and per-copy edits are the current draft. Update only derived
            // geometry and the anchors used for the next placement match.
            RefreshOutlines();
            int updated=0,offset=0,bleed=0,missing=0,badCuts=0;
            for(int i=0;i<Count;i++) {
                var b=Plan.Copies[i];
                if(b.Anchor!=Center(i))updated++;
                if(Plan.Cut && !b.OmitCut && PreviewCuts(i)==null)badCuts++;
                if(b.Logo==null)continue;
                var r=Fit(i);
                if(r.IsEmpty){missing++;continue;}
                if(!b.LogoOffset.IsEmpty)offset++;
                if(b.Tile ? b.Clearance<0 : ExtendsPastGuide(i,r))bleed++;
            }
            SyncAnchors();
            var checks=new List<string>();
            string front=CheckMoves(Enumerable.Range(0,Count));
            if(front!=null)checks.Add(front);
            if(badCuts>0)checks.Add("Review "+badCuts+(badCuts==1?" cut pair.":" cut pairs."));
            if(missing>0)checks.Add(missing+(missing==1?" logo cannot fit.":" logos cannot fit.")+
                " Reduce the default edge clearance in Settings and apply to this sheet.");
            if(DotOnSticker)checks.Add("Dot touches a sticker.");
            if(bleed>0)checks.Add(bleed+(bleed==1?" logo frame extends":" logo frames extend")+" past the guide.");
            if(offset>0)checks.Add(offset+(offset==1?" manual offset kept.":" manual offsets kept."));
            string status=updated>0?"Updated "+updated+" of "+Count+" rear positions.":
                "Checked "+Count+(Count==1?" rear position.":" rear positions.");
            return status+" "+(checks.Count==0?"Alignment OK.":String.Join(" ",checks));
        }
        internal bool Moved {get{return Removed || Poses.Where((p,i)=>!Initial[i].SequenceEqual(p)).Any();}}
        // 100% is the fit at the sticker's natural orientation. Keep the local
        // pivot and size independent of the three editable angles and offsets.
        // Preview, picking and export all transform this same rectangle.
        PointF[] RearContour(int i) {
            var outline=localRear[Design(i)];
            double scale=Scale(i);
            return scale==1?outline:Array.ConvertAll(outline,p=>Pt(p.X*scale,p.Y*scale));
        }
        RectangleF BaseFit(int i) {
            var b=Plan.Copies[i];if(b.Logo==null)return RectangleF.Empty;
            string key=Design(i)+"/"+b.Logo.Id+"/"+b.Clearance+"/"+Scale(i).ToString("R");
            RectangleF rect;
            if(!fitted.TryGetValue(key,out rect)) {
                rect=RearNative.Fit(RearContour(i),b.Logo.Aspect,0,(double)b.Clearance);
                if(fitted.Count>=Math.Max(256,Count*2))fitted.Clear();
                fitted[key]=rect;
            }
            return rect;
        }
        internal decimal StepLogoSize(int i,int direction) {
            decimal scale=Plan.Copies[i].LogoScale;
            return BaseFit(i).IsEmpty?scale:Math.Max(.05m,scale+.05m*direction);
        }
        internal RectangleF Fit(int i) {
            var rect=BaseFit(i);
            if(rect.IsEmpty)return RectangleF.Empty;
            var b=Plan.Copies[i];
            var p=RearLocal(i,Add(Pt(rect.X+rect.Width/2,rect.Y+rect.Height/2),b.LogoOffset));
            float w=rect.Width*(float)b.LogoScale,h=rect.Height*(float)b.LogoScale;
            return new RectangleF(p.X-w/2,p.Y-h/2,w,h);
        }
        internal PointF[] Cuts(int i) {
            var b=Plan.Copies[i];
            var pts=RearNative.Cuts(RearContour(i),0,b.Rotation,b.CutOffset.X,b.CutOffset.Y,Overrun);
            if(pts.Length!=4)throw new IOException("Two back cuts could not be placed. Reset the back cut position.");
            for(int j=0;j<pts.Length;j++)pts[j]=RearLocal(i,pts[j]);
            // Clip along the line, leaving room for all supported calibration offsets.
            for(int j=0;j<4;j+=2)Clip(ref pts[j],ref pts[j+1],.435,W-.435,H-.435);
            return pts;
        }
        // A draft may contain an off-page sticker. Keep the other pairs
        // visible while editing. Lines() must still reject an invalid export.
        internal PointF[] PreviewCuts(int i) {
            if(Plan.Copies[i].OmitCut)return null;
            try {return Cuts(i);}
            catch(IOException){return null;}
            catch(InvalidDataException){return null;}
        }
        internal static void Clip(ref PointF a,ref PointF b,double lo,double right,double bottom) {
            double ax=a.X,ay=a.Y,dx=b.X-ax,dy=b.Y-ay,t0=0,t1=1;
            foreach(var pair in new[]{new[]{ax,dx,right},new[]{ay,dy,bottom}}) {
                if(Math.Abs(pair[1])<1e-9) {
                    if(pair[0]<lo || pair[0]>pair[2])t1=-1;
                    continue;
                }
                double l=(lo-pair[0])/pair[1],h=(pair[2]-pair[0])/pair[1];
                t0=Math.Max(t0,Math.Min(l,h));t1=Math.Min(t1,Math.Max(l,h));
            }
            if(t1<=t0)throw new IOException("Move the back cuts into the registration area.");
            a=Pt(ax+dx*t0,ay+dy*t0);b=Pt(ax+dx*t1,ay+dy*t1);
        }
        internal double[][] Lines() {
            var lines=new List<double[]>();
            if(Plan.Cut)for(int i=0;i<Count;i++) {
                if(Plan.Copies[i].OmitCut)continue;
                var p=Cuts(i);
                for(int k=0;k<4;k+=2)lines.Add(new double[]{p[k].X,p[k].Y,p[k+1].X,p[k+1].Y});
            }
            return lines.ToArray();
        }
        internal Bitmap ArtLayer(int dpi,bool exporting,CancellationToken token) {
            // History retains compressed artwork. Only the current set needs
            // decoded bitmaps, particularly when editing captions repeatedly.
            if(logos.Count!=0) {
                var used=new HashSet<BackLogo>(Plan.Copies.Select(c=>c.Logo));
                foreach(var old in logos.Keys.Where(k=>!used.Contains(k)).ToArray()) {
                    logos[old].Dispose();logos.Remove(old);
                }
            }
            var art=new Bitmap((int)Math.Round(W*dpi),(int)Math.Round(H*dpi),PixelFormat.Format32bppPArgb);
            try {
                if(Plan.HasArt)using(var painter=new RearNative.Painter(art,dpi)) {
                    for(int i=0;i<Count;i++) {
                        token.ThrowIfCancellationRequested();
                        var b=Plan.Copies[i];if(b.Logo==null)continue;
                        var rect=Fit(i);
                        if(rect.Width<=0 || rect.Height<=0) {
                            if(exporting)throw new IOException("Logo "+(i+1)+" cannot fit. Reduce the default edge clearance in Settings and apply to this sheet.");
                            continue;
                        }
                        Bitmap image;
                        if(!logos.TryGetValue(b.Logo,out image))logos[b.Logo]=image=b.Logo.ImageForDrawing();
                        painter.Draw(image,Outline(i,true),rect,LogoAngle(i),b.Tile,Math.Min(0,(double)b.Clearance));
                    }
                }
                return art;
            } catch {art.Dispose();throw;}
        }
        void DrawFront(Graphics g,int i,float width) {
            int d=Design(i);
            SheetShape s=Shape(i);Bitmap image;
            if(!thumbs.TryGetValue(d,out image))thumbs[d]=image=Result.GetImage(Convert.FromBase64String(s.png));
            g.DrawImage(image,new[]{Origin(i),Map(i,Pt(s.width/Mm,0)),Map(i,Pt(0,s.height/Mm))});
            using(var pen=new Pen(Color.FromArgb(229,47,58),width))
                if(s.draw_inner)foreach(var a in s.inner_paths)g.DrawPolygon(pen,Project(i,a,false));
            using(var pen=new Pen(s.draw_outer?Color.RoyalBlue:Color.FromArgb(135,141,152),width)){
                if(!s.draw_outer)pen.DashStyle=DashStyle.Dot;
                foreach(var a in s.outer_paths)g.DrawPolygon(pen,Project(i,a,false));
            }
        }
        internal Bitmap Preview(bool back,int dpi,CancellationToken token) {
            var page=new Bitmap((int)Math.Round(W*dpi),(int)Math.Round(H*dpi),PixelFormat.Format32bppPArgb);
            try {
                using(var g=Graphics.FromImage(page)) {
                    g.Clear(Color.White);
                    if(back && Plan.HasArt)using(var art=ArtLayer(dpi,false,token))g.DrawImageUnscaled(art,0,0);
                    g.ScaleTransform(dpi,dpi);
                    g.SmoothingMode=SmoothingMode.AntiAlias;g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                    int invalidPairs=0;
                    float stroke=Math.Max(.003f,1.5f/dpi);
                    using(var guide=new Pen(Color.FromArgb(225,35,50),stroke))
                    using(var cut=new Pen(Color.FromArgb(22,83,224),stroke*1.25f)) {
                        if(!back && Job.draw_perimeter)g.DrawPolygon(guide,Perimeter);
                        for(int i=0;i<Count;i++) {
                            token.ThrowIfCancellationRequested();
                            if(!back){DrawFront(g,i,stroke);continue;}
                            // These guides are drawn after the logo-only layer is complete.
                            foreach(var a in Shape(i).outer_paths)g.DrawPolygon(guide,Project(i,a,true));
                            if(Plan.Cut && !Plan.Copies[i].OmitCut) {
                                var ends=PreviewCuts(i);
                                if(ends==null){invalidPairs++;continue;}
                                g.DrawLine(cut,ends[0],ends[1]);g.DrawLine(cut,ends[2],ends[3]);
                            }
                        }
                    }
                    if(back?Plan.Dot:Job.draw_dot)g.FillPolygon(Brushes.Red,back?RearDot:Dot);
                    if(back?Plan.CutCount>0:Job.registration!="none")foreach(var m in Info.marks) {
                        if(m[4]==0)g.FillRectangle(Brushes.Black,(float)(m[0]/Mm),(float)(m[1]/Mm),
                            (float)((m[2]-m[0])/Mm),(float)((m[3]-m[1])/Mm));
                        else using(var p=new Pen(Color.Black,Math.Max(stroke,(float)(m[4]/Mm)))) {
                            p.StartCap=p.EndCap=LineCap.Square;
                            g.DrawLine(p,Pt(m[0]/Mm,m[1]/Mm),Pt(m[2]/Mm,m[3]/Mm));
                        }
                    }
                    if(invalidPairs>0) {
                        g.ResetTransform();
                        string warning=invalidPairs+(invalidPairs==1?" invalid cut pair. ":" invalid cut pairs. ")+
                            "Check sticker positions or reset lines.";
                        using(var font=new Font("Segoe UI",dpi*.20f,FontStyle.Bold,GraphicsUnit.Pixel))
                        using(var format=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center}) {
                            var banner=new RectangleF(dpi*.60f,0,page.Width-dpi*1.20f,dpi*.36f);
                            g.FillRectangle(Brushes.DarkRed,banner);
                            g.DrawString(warning,font,Brushes.White,banner,format);
                        }
                    }
                }
                return page;
            } catch {page.Dispose();throw;}
        }
        internal bool Interior(PointF[] outline,PointF p) {
            bool inside=false;
            for(int j=0,k=outline.Length-1;j<outline.Length;k=j++) {
                PointF a=outline[k],b=outline[j];
                if((a.Y>p.Y)!=(b.Y>p.Y) && p.X<(b.X-a.X)*(p.Y-a.Y)/(b.Y-a.Y)+a.X)inside=!inside;
            }
            return inside;
        }
        internal string CheckMoves(IEnumerable<int> selection) {
            var changed=new HashSet<int>(selection);
            var outlines=Enumerable.Range(0,Count).Select(i=>Outline(i,false)).ToArray();
            var boxes=outlines.Select(Bounds).ToArray();
            double gap=Job.gap*.001-.00002;
            foreach(int i in changed) {
                var box=boxes[i];box.Inflate((float)gap,(float)gap);
                if(outlines[i].Any(p=>!Interior(Perimeter,p)))return "A sticker extends outside the sheet.";
                if(Job.draw_dot && !RearNative.Spaced(outlines[i],Dot,gap))return "Leave room around the alignment dot.";
                for(int j=0;j<Count;j++)
                    if(i!=j && (!changed.Contains(j) || i<j) && box.IntersectsWith(boxes[j]) &&
                        !RearNative.Spaced(outlines[i],outlines[j],gap))
                        return "Leave the sheet gap between stickers.";
            }
            return null; // The full path and stepped-edge validation runs again on Apply.
        }
    }
}
