using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace StickerSheet {
    // World coordinates use the longer side of the cleaned artwork as one unit.
    // The worker projects each saved move onto the newly fitted Bézier paths.
    internal sealed partial class EditView : Control {
        class Ring {
            public string line;
            public PointF[] source, points, live;
            public PointF[] Display {get{return live??points;}}
            public Ring(Contour item) {
                line=item.line;
                var bytes=Convert.FromBase64String(item.xy);
                var xy=new float[bytes.Length/4];
                Buffer.BlockCopy(bytes,0,xy,0,bytes.Length);
                source=new PointF[xy.Length/2];
                for(int i=0;i<source.Length;i++)source[i]=new PointF(xy[2*i],xy[2*i+1]);
            }
        }
        Bitmap art;
        float aw,ah;
        double inches;
        public double StickerWidthInches {get;private set;}
        int outerThou,trimThou;
        double offsetFraction;
        readonly LiveOffset follower=new LiveOffset();
        PointF[][] followingOuter;
        Ring[] guarded;
        DragGuard guard;
        string limiting;
        bool spread;
        public Action<MoveEdit> Released;
        public string ReplayError {get;private set;}
        readonly List<Ring> rings=new List<Ring>();
        PointF center;
        float zoom=1,scale;
        Point down,mouse;
        bool pan,hover;
        MoveEdit drag;
        string target;
        public string Target {get{return target;}set{target=value;Cursor=value==null && !Painting?Cursors.Default:Cursors.Cross;Invalidate();}}
        bool hasCutPaint;
        public int Radius=140;
        public Action StateChanged;
        public int ZoomPercent {get{return (int)Math.Round(100*zoom);}}
        public string Delta {
            get {
                if(drag==null)return null;
                string detail=limiting!=null?"Limited by "+limiting:spread?"Adjusted nearby sections":"Drag";
                if(drag.follow)detail+=String.Format("  ·  Blue follows at {0:0.000} in",outerThou/1000m);
                return String.Format("{0}   ·   {1:+0.000;-0.000;0.000} in horizontal    {2:+0.000;-0.000;0.000} in vertical",
                    detail,drag.dx*inches,drag.dy*inches);
            }
        }
        public EditView(Job job,Result scene) {
            DoubleBuffered=true;ResizeRedraw=true;TabStop=true;
            BackColor=Color.FromArgb(219,227,237);Cursor=Cursors.Cross;
            AccessibleName="Drag to adjust sticker cut lines";
            ReplaceArtwork(scene,null);
            LoadLines(job,scene.info);Fit();
        }
        internal void ReplaceArtwork(Result scene,int[] oldCrop) {
            var next=Result.GetImage(scene.detail);
            CancelErase();
            if(erased!=null){erased.Dispose();erased=null;}
            artworkHistory=new PaintStroke[0];
            if(art!=null)art.Dispose();
            art=next;
            var dims=scene.info.art_mm;
            double span=dims.Max();
            aw=(float)(dims[0]/span);ah=(float)(dims[1]/span);
            var crop=scene.info.crop_px;
            if(oldCrop!=null && crop!=null) {
                float before=Math.Max(oldCrop[2],oldCrop[3]),after=Math.Max(crop[2],crop[3]);
                center=new PointF((center.X*before+oldCrop[0]-crop[0])/after,
                                  (center.Y*before+oldCrop[1]-crop[1])/after);
            }
        }
        internal void ReframeArtwork(){ScaleView(ZoomPercent==100);}
        public void LoadLines(Job job,Report geometry) {
            // Use the horizontal extent of the finished sticker before
            // page rotation. On portrait images this is the shorter side.
            StickerWidthInches=geometry.outer_size_in[0];
            hasCutPaint=job.edits.Any(m=>!ArtworkEdit(m));
            RestoreArtwork(job.edits);
            outerThou=job.outer;trimThou=job.trim;
            offsetFraction=outerThou/((double)job.size*1000-2*outerThou);
            followingOuter=null;
            // A redraw response contains the finished curves. Opening a
            // saved design also includes original curves for legacy edits.
            int start=job.edits.Length;
            var paths=geometry.contours;
            var mm=geometry.art_mm;
            ReplayError=null;
            if(geometry.refits!=null) {
                start=0;
                foreach(var snapshot in geometry.refits) {
                    if(snapshot.error!=null) {
                        ReplayError="Click Redraw to repair the previous adjustments.";
                        continue;
                    }
                    paths=snapshot.contours;mm=snapshot.art_mm;
                    start=snapshot.index+1;
                }
            }
            inches=mm.Max()/25.4;
            rings.Clear();
            foreach(var item in paths)if(item.line==Role.Inner?job.draw_red:job.draw_blue)
                rings.Add(new Ring(item));
            foreach(var ring in rings)ring.points=ring.source;
            for(int i=start;i<job.edits.Length;i++)if(!job.edits[i].redraw)Deform(job.edits[i],false);
            guard=null;limiting=null;spread=false;
            Invalidate();
        }
        protected override void Dispose(bool disposing) {
            if(disposing){CancelErase();if(erased!=null)erased.Dispose();art.Dispose();}
            base.Dispose(disposing);
        }
        void Notify() {Invalidate();if(StateChanged!=null)StateChanged();}
        double Proposed(MoveEdit move) {
            Deform(move,true);
            return guard.Limit(guarded.Select(k=>k.Display).ToArray());
        }
        void Pull(Point p) {
            mouse=p;
            double dx=(p.X-down.X)/Units,dy=(p.Y-down.Y)/Units;
            double radius=Radius/(1000*inches);
            // Smoothstep's maximum derivative is 1.5. Widen the influence
            // before a long pull can turn a local tangent back on itself.
            double distance=Math.Sqrt(dx*dx+dy*dy);
            double r=Math.Min(Math.Max(radius,1.65*distance),Math.Max(radius,.42));
            drag.r=r;drag.dx=dx;drag.dy=dy;
            double allowed=Proposed(drag);
            limiting=guard.Reason;
            if(allowed<.995 && r<.32) {
                // Try including adjacent segments first. A wider brush can
                // keep more of the desired motion without a narrow return.
                double broad=Math.Min(.42,r*1.65);
                drag.r=broad;
                double more=Proposed(drag);
                if(more>allowed+.015) {
                    r=broad;allowed=more;limiting=guard.Reason;
                }
            }
            spread=r>radius*1.001;
            drag.r=r;drag.dx=dx*allowed;drag.dy=dy*allowed;
            Deform(drag,true);
            if(drag.follow)
                followingOuter=follower.Follow(guarded.Select(k=>k.Display).ToArray(),offsetFraction,Units);
            Notify();
        }
        static double Dist2(PointF a,PointF b) {
            double x=a.X-b.X,y=a.Y-b.Y;return x*x+y*y;
        }
        Ring Nearest(PointF p,string line,out PointF anchor) {
            double best=double.MaxValue;
            Ring chosen=null;anchor=p;
            foreach(var ring in rings) {
                if(line!="both" && line!=ring.line)continue;
                var points=ring.points;
                var a=points[points.Length-1];
                foreach(PointF b in points) {
                    double x=b.X-a.X,y=b.Y-a.Y;
                    double t=Math.Max(0,Math.Min(1,((p.X-a.X)*x+(p.Y-a.Y)*y)/(x*x+y*y+1e-24)));
                    PointF q=new PointF((float)(a.X+x*t),(float)(a.Y+y*t));
                    double d=Dist2(p,q);
                    if(d<best){best=d;chosen=ring;anchor=q;}
                    a=b;
                }
            }
            return chosen;
        }
        void Deform(MoveEdit m,bool live) {
            foreach(string line in new[]{Role.Inner,Role.Outer}) {
                if(m.follow && line==Role.Outer)continue;
                if(m.line!="both" && m.line!=line)continue;
                PointF a;
                var ring=Nearest(new PointF((float)m.x,(float)m.y),line,out a);
                if(ring==null)continue;
                PointF[] copy=live && ring.live!=null ? ring.live : new PointF[ring.points.Length];
                for(int i=0;i<copy.Length;i++) {
                    var p=ring.points[i];double d=Dist2(p,a);
                    if(d<m.r*m.r) {
                        double t=Math.Sqrt(d)/m.r;
                        double weight=(1-t)*(1-t)*(1+2*t);
                        p.X+=(float)(weight*m.dx);p.Y+=(float)(weight*m.dy);
                    }
                    copy[i]=p;
                }
                if(live)ring.live=copy;else ring.points=copy;
            }
        }
        internal bool StretchPreview {get;set;}
        protected override void OnResize(EventArgs e) {
            base.OnResize(e);if(art!=null)ScaleView(false);
        }
        public void Fit() {ScaleView(true);}
        void ScaleView(bool reset) {
            float x0=0,y0=0,x1=aw,y1=ah;
            foreach(var ring in rings)foreach(var p in ring.points) {
                x0=Math.Min(x0,p.X);x1=Math.Max(x1,p.X);
                y0=Math.Min(y0,p.Y);y1=Math.Max(y1,p.Y);
            }
            scale=Math.Max(1,Math.Min((Width-70)/(x1-x0),(Height-70)/(y1-y0)));
            // ResizeRedraw already repaints on resize. Only an explicit Fit
            // changes the zoom and needs to update all the editor controls.
            if(reset) {zoom=1;center=new PointF((x0+x1)/2,(y0+y1)/2);Notify();}
        }
        float Units {get{return zoom*scale;}}
        PointF World(Point p) {
            return new PointF(center.X+(p.X-Width*.5f)/Units,center.Y+(p.Y-Height*.5f)/Units);
        }
        public void Magnify(float factor) {Magnify(factor,new Point(Width/2,Height/2));}
        void Magnify(float factor,Point p) {
            if(Capture)return;
            var a=World(p);zoom=Math.Max(.35f,Math.Min(32f,zoom*factor));var b=World(p);
            center.X+=a.X-b.X;center.Y+=a.Y-b.Y;Notify();
        }
        protected override void OnMouseWheel(MouseEventArgs e) {
            Magnify((float)Math.Pow(1.25,e.Delta/120.0),e.Location);base.OnMouseWheel(e);
        }
        Ring Grab(Point p,out PointF a) {
            var pos=World(p);
            var hit=Nearest(pos,target,out a);
            return Dist2(pos,a)*Units*Units<24*24?hit:null;
        }
        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);Focus();
            if(drag!=null || pan)return;
            mouse=down=e.Location;
            if(PaintDown(e))return;
            if(e.Button==MouseButtons.Right || e.Button==MouseButtons.Middle) {
                pan=true;Capture=true;Cursor=Cursors.SizeAll;return;
            }
            PointF a;
            var hit=Grab(down,out a);
            if(e.Button==MouseButtons.Left && hit!=null) {
                bool follow=target==Role.Both && hit.line==Role.Inner;
                // A fresh envelope replaces blue during a red pull. Only
                // constrain the moving red curves against their neighbors.
                guarded=rings.Where(k=>!follow || k.line==Role.Inner).ToArray();
                guard=new DragGuard(guarded.Select(k=>k.points).ToArray(),
                    guarded.Select(k=>k.line).ToArray(),inches,outerThou,trimThou);
                drag=new MoveEdit{line=target,follow=follow,x=a.X,y=a.Y,r=Radius/(1000*inches)};
                Capture=true;Notify();
            }
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);hover=true;
            if(PaintMove(e))return;
            if(pan) {
                center.X-=(e.X-mouse.X)/Units;center.Y-=(e.Y-mouse.Y)/Units;
            }
            if(drag!=null)Pull(e.Location);
            else {mouse=e.Location;Invalidate();}
        }
        protected override void OnMouseUp(MouseEventArgs e) {
            if(PaintUp(e)){base.OnMouseUp(e);return;}
            MoveEdit move=null;
            if(drag!=null && e.Button==MouseButtons.Left) {
                if(mouse!=e.Location)Pull(e.Location);
                if(Math.Sqrt(drag.dx*drag.dx+drag.dy*drag.dy)*Units>.20 && e.Location!=down) {
                    move=drag;
                    // Keep the limited shape visible during the exact check.
                    foreach(var ring in rings)ring.points=ring.Display;
                }
            }
            Release(move!=null && move.follow);base.OnMouseUp(e);
            if(move!=null && Released!=null)Released(move);
        }
        void Release(bool keepOuter=false) {
            if(!keepOuter)followingOuter=null;
            guarded=null;
            drag=null;pan=false;guard=null;limiting=null;spread=false;
            foreach(var ring in rings)ring.live=null;
            Cursor=target==null && !Painting?Cursors.Default:Cursors.Cross;Capture=false;Notify();
        }
        protected override void OnMouseCaptureChanged(EventArgs e) {
            base.OnMouseCaptureChanged(e);
            if(!Capture)PaintCaptureLost();
            if(!Capture && (pan || drag!=null))Release();
        }
        protected override void OnMouseLeave(EventArgs e) {
            hover=false;Invalidate();base.OnMouseLeave(e);
        }
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.InterpolationMode=StretchPreview?InterpolationMode.NearestNeighbor:InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode=PixelOffsetMode.HighQuality;
            float u=Units;
            var state=g.Save();
            g.TranslateTransform(Width*.5f-center.X*u,Height*.5f-center.Y*u);g.ScaleTransform(u,u);
            using(var stock=new GraphicsPath(FillMode.Alternate)) {
                string line=rings.Any(k=>k.line==Role.Outer)?Role.Outer:Role.Inner;
                if(followingOuter!=null) {
                    foreach(var curve in followingOuter)stock.AddPolygon(curve);
                } else foreach(var ring in rings)if(ring.line==line)stock.AddPolygon(ring.Display);
                if(stock.PointCount>0)g.FillPath(Brushes.White,stock);
            }
            g.DrawImage(VisibleArt,new RectangleF(0,0,aw,ah));
            // A painted notch or hole may pass through art of either cut
            // color. Keep both lines legible over the print in the editor.
            if(hasCutPaint)using(var halo=new Pen(Color.FromArgb(215,Color.White),4.2f/u)) {
                halo.LineJoin=LineJoin.Round;
                foreach(var ring in rings)
                    if(followingOuter==null || ring.line!=Role.Outer)g.DrawPolygon(halo,ring.Display);
                if(followingOuter!=null)foreach(var curve in followingOuter)g.DrawPolygon(halo,curve);
            }
            foreach(var ring in rings) {
                if(followingOuter!=null && ring.line==Role.Outer)continue;
                bool active=target=="both" || target==ring.line;
                var ink=ring.line==Role.Inner?Color.FromArgb(230,34,38):Color.FromArgb(0,77,245);
                using(var pen=new Pen(ink,(active?2.1f:1.35f)/u)) {
                    pen.LineJoin=LineJoin.Round;
                    g.DrawPolygon(pen,ring.Display);
                }
            }
            if(followingOuter!=null)
                using(var pen=new Pen(Color.FromArgb(0,77,245),2.1f/u)) {
                    pen.LineJoin=LineJoin.Round;
                    foreach(var curve in followingOuter)g.DrawPolygon(pen,curve);
                }
            PaintOverlay(g,u);
            PointF a=new PointF();
            if(!Painting && !pan && (drag!=null || (hover && Grab(mouse,out a)!=null))) {
                if(drag!=null)a=new PointF((float)(drag.x+drag.dx),(float)(drag.y+drag.dy));
                float r=(float)(drag==null?Radius/(1000*inches):drag.r);
                using(var outline=new Pen(limiting==null?Color.FromArgb(33,56,79):Color.DarkOrange,1.3f/u))
                using(var tint=new SolidBrush(Color.FromArgb(24,29,97,167))) {
                    outline.DashStyle=DashStyle.Dash;
                    g.FillEllipse(tint,a.X-r,a.Y-r,r*2,r*2);
                    g.DrawEllipse(outline,a.X-r,a.Y-r,r*2,r*2);
                    g.FillEllipse(Brushes.White,a.X-4/u,a.Y-4/u,8/u,8/u);
                    outline.DashStyle=DashStyle.Solid;
                    g.DrawEllipse(outline,a.X-4/u,a.Y-4/u,8/u,8/u);
                }
            }
            g.Restore(state);base.OnPaint(e);
        }
    }
}
