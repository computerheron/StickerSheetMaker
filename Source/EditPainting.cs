using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace StickerSheet {
    // A release commits a single history entry. Every brush uses the same
    // normalized coordinates as the cut lines, even when the image is resized.
    internal sealed partial class EditView {
        readonly List<PointF> ink=new List<PointF>();
        string tool;
        double strokeRadius;
        public const string AddTool="include", CutTool="exclude", EraseTool="erase_art", SmoothTool="smooth";
        public Action<PaintStroke> BrushReleased;
        public int BrushDiameter=200;
        public bool Painting {get{return tool!=null;}}
        public string PaintMode {
            get{return tool;}
            set{
                tool=value;
                Cursor=Painting || target!=null?Cursors.Cross:Cursors.Default;
                Invalidate();
            }
        }
        internal static Color Swatch(string mode) {
            return mode==AddTool?Color.FromArgb(0,118,84):
                   mode==EraseTool?Color.FromArgb(111,53,167):
                   mode==SmoothTool?Color.FromArgb(0,104,132):
                   mode==CutTool?Color.FromArgb(177,66,12):Color.FromArgb(27,89,174);
        }
        // The clean bitmap remains available for undo. The active eraser
        // works on a temporary copy so loss of capture can cancel the stroke.
        Bitmap erased,erasing;
        PaintStroke[] artworkHistory=new PaintStroke[0];
        Bitmap VisibleArt {get{return erasing??erased??art;}}
        static void ErasePixels(Bitmap image,double radius,PointF[] points) {
            float span=Math.Max(image.Width,image.Height);
            using(var g=Graphics.FromImage(image)) {
                g.CompositingMode=CompositingMode.SourceCopy;
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.PixelOffsetMode=PixelOffsetMode.HighQuality;
                g.ScaleTransform(span,span);
                StrokeShape(g,Brushes.Transparent,(float)radius,points);
            }
        }
        internal static bool ArtworkEdit(MoveEdit e){return e.brush!=null && e.brush.mode==EraseTool;}
        void RestoreArtwork(MoveEdit[] edits) {
            var applied=edits.Where(ArtworkEdit).Select(e=>e.brush).ToArray();
            if(applied.SequenceEqual(artworkHistory))return;
            // A new stroke extends the current bitmap. Undo and reopening
            // replay only the raster strokes. They never change a cut.
            int start=artworkHistory.Length;
            if(!applied.Take(start).SequenceEqual(artworkHistory)) {
                if(erased!=null){erased.Dispose();erased=null;}
                start=0;
            }
            if(applied.Length>start) {
                if(erased==null)erased=(Bitmap)art.Clone();
                foreach(var stroke in applied.Skip(start))ErasePixels(erased,stroke.r,StrokePoints(stroke));
            }
            artworkHistory=applied;
        }
        void CancelErase() {if(erasing!=null){erasing.Dispose();erasing=null;}}
        bool PaintDown(MouseEventArgs e) {
            if(!Painting || e.Button!=MouseButtons.Left)return false;
            if(tool==SmoothTool && target==null)return true;
            strokeRadius=BrushDiameter/(2000.0*inches);
            ink.Clear();ink.Add(World(e.Location));
            if(tool==EraseTool) {
                erasing=(Bitmap)VisibleArt.Clone();
                ErasePixels(erasing,strokeRadius,ink.ToArray());
            }
            Capture=true;Invalidate();return true;
        }
        void ExtendStroke(Point point,bool finish) {
            PointF p=World(point);
            // Preserve corners while bounding the file size at high zoom.
            double limit=finish?1e-8:Math.Min(.00125,strokeRadius*.08);
            var last=ink[ink.Count-1];
            if(Dist2(last,p)>limit*limit) {
                ink.Add(p);
                if(erasing!=null)ErasePixels(erasing,strokeRadius,new[]{last,p});
            }
        }
        bool PaintMove(MouseEventArgs e) {
            if(!Painting || pan)return false;
            mouse=e.Location;
            if(ink.Count!=0)ExtendStroke(mouse,false);
            Invalidate();return true;
        }
        bool PaintUp(MouseEventArgs e) {
            if(ink.Count==0 || e.Button!=MouseButtons.Left)return false;
            mouse=e.Location;ExtendStroke(mouse,true);
            var xy=new double[ink.Count*2];
            for(int i=0;i<ink.Count;i++){xy[2*i]=ink[i].X;xy[2*i+1]=ink[i].Y;}
            var stroke=new PaintStroke{mode=tool,r=strokeRadius,xy=xy};
            ink.Clear();Capture=false;
            CancelErase();
            Invalidate();
            if(BrushReleased!=null)BrushReleased(stroke);
            return true;
        }
        void PaintCaptureLost() {if(ink.Count!=0){ink.Clear();CancelErase();Invalidate();}}
        static void StrokeShape(Graphics g,Brush brush,float radius,PointF[] points) {
            if(points.Length==1) {
                g.FillEllipse(brush,points[0].X-radius,points[0].Y-radius,2*radius,2*radius);
            } else {
                using(var pen=new Pen(brush,2*radius)) {
                    pen.StartCap=pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;
                    g.DrawLines(pen,points);
                }
            }
        }
        static PointF[] StrokePoints(PaintStroke stroke) {
            var xy=stroke.xy;
            var points=new PointF[xy.Length/2];
            for(int i=0;i<points.Length;i++)points[i]=new PointF((float)xy[i*2],(float)xy[i*2+1]);
            return points;
        }
        void PaintOverlay(Graphics g,float units) {
            if(ink.Count>0 && tool!=EraseTool) {
                var color=tool==AddTool?Color.FromArgb(126,0,210,132):
                    tool==SmoothTool?Color.FromArgb(100,0,180,215):Color.FromArgb(146,255,112,24);
                using(var fill=new SolidBrush(color))StrokeShape(g,fill,(float)strokeRadius,ink.ToArray());
            }
            if(!Painting || pan || !hover)return;
            PointF p=World(mouse);
            float r=(float)(BrushDiameter/(2000.0*inches));
            using(var halo=new Pen(Color.White,3f/units))
            using(var color=new Pen(Swatch(tool),1.6f/units)) {
                foreach(var pen in new[]{halo,color}) {
                    g.DrawEllipse(pen,p.X-r,p.Y-r,r*2,r*2);
                    if(tool==EraseTool) {
                        float d=Math.Min(.48f*r,5/units);
                        pen.LineJoin=LineJoin.Round;
                        g.DrawPolygon(pen,new[]{new PointF(p.X-d,p.Y+.35f*d),new PointF(p.X+.35f*d,p.Y-d),
                            new PointF(p.X+d,p.Y-.35f*d),new PointF(p.X-.35f*d,p.Y+d)});
                        g.DrawLine(pen,p.X-.5f*d,p.Y-.15f*d,p.X+.15f*d,p.Y+.5f*d);
                    } else if(tool==SmoothTool) {
                        float d=Math.Min(.6f*r,7/units);
                        g.DrawBezier(pen,p.X-d,p.Y,p.X-.33f*d,p.Y-d,p.X+.33f*d,p.Y+d,p.X+d,p.Y);
                    } else {
                        float d=Math.Min(.6f*r,5/units);
                        g.DrawLine(pen,p.X-d,p.Y,p.X+d,p.Y);
                        if(tool==AddTool)g.DrawLine(pen,p.X,p.Y-d,p.X,p.Y+d);
                    }
                }
            }
        }
    }

    internal sealed partial class EditDialog {
        readonly Panel paintBar=new Panel();
        readonly List<Button> modes=new List<Button>();
        readonly TrackBar brushRail=new TrackBar{AutoSize=false,TickStyle=TickStyle.None,Minimum=0,
            SmallChange=1,LargeChange=5,AccessibleName="Brush size slider"};
        readonly InchNumber brushBox=new InchNumber{Increment=.010m,Value=.200m,
            AccessibleName="Brush diameter in inches",TextAlign=HorizontalAlignment.Right};
        readonly Label brushLimit=new Label{TextAlign=ContentAlignment.MiddleLeft,ForeColor=Color.FromArgb(64,83,106)};
        bool syncingBrush;
        decimal preferredBrush=.200m;
        void BrushChanged() {
            if(syncingBrush)return;
            preferredBrush=brushBox.Value;
            UpdateBrush();
        }
        void UpdateBrush() {
            decimal size=brushBox.Value;
            int position=(int)Math.Round((size-brushBox.Minimum)/brushBox.Increment);
            brushRail.Value=size==brushBox.Maximum?brushRail.Maximum:Math.Min(position,brushRail.Maximum);
            view.BrushDiameter=(int)Math.Round(size*1000);
            view.Invalidate();
        }
        void SyncBrushLimit() {
            // Round the actual width limit down. Preserve the requested
            // diameter across a temporary clamp, e.g. when undoing a resize.
            decimal max=Math.Max(.001m,Math.Floor((decimal)view.StickerWidthInches*200m)/1000m);
            decimal min=max>=.050m?.050m:Math.Min(.010m,max);
            syncingBrush=true;
            try {
                brushBox.Minimum=.001m;
                brushBox.Maximum=max;brushBox.Minimum=min;
                brushBox.Value=Math.Max(min,Math.Min(max,preferredBrush));
                brushRail.Maximum=(int)Math.Ceiling((max-min)/brushBox.Increment);
                brushLimit.Text=String.Format("Max {0:0.000} in",max);
                UpdateBrush();
            } finally {syncingBrush=false;}
        }
        void ModeButton(int x,int width,string mode,string title,string help) {
            var button=AddButton(paintBar,title,x,width,delegate{SelectMode(mode);},help);
            button.Tag=mode;button.SetBounds(x,5,width,29);
            button.FlatStyle=FlatStyle.Flat;
            button.FlatAppearance.BorderSize=1;
            modes.Add(button);
        }
        void SelectMode(string mode) {
            view.PaintMode=mode;
            foreach(var button in modes) {
                var id=(string)button.Tag;bool selected=id==mode;
                button.ForeColor=selected?Color.White:EditView.Swatch(id);
                button.BackColor=selected?EditView.Swatch(id):Color.White;
                button.FlatAppearance.BorderColor=selected?button.BackColor:Color.FromArgb(173,188,207);
            }
            problem=null;UpdateState();view.Focus();
        }
        void BuildPainter() {
            paintBar.SetBounds(0,134,ClientSize.Width,40);
            paintBar.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
            paintBar.BackColor=Color.FromArgb(245,248,252);
            toolbar.Controls.Add(paintBar);
            ModeButton(12,60,null,"Drag","Reshape the cut lines. With both unlocked, pull red to keep blue at the applied outer spacing.");
            ModeButton(78,88,EditView.AddTool,"+  Include","Extend the sticker edge or fill a hole. Release to apply both cuts.");
            ModeButton(172,88,EditView.CutTool,"-  Exclude","Cut a notch or a hole. Release to apply both cuts and keep the printed artwork.");
            ModeButton(266,62,EditView.EraseTool,"Erase","Erase artwork from the print. Your original image file and cut paths stay intact.");
            ModeButton(334,82,EditView.SmoothTool,"Smooth","Soften the section of an unlocked cut line under the brush. Smoothness sets the strength.");
            var label=new Label{Text="Brush size",TextAlign=ContentAlignment.MiddleLeft};
            label.SetBounds(429,4,76,30);
            brushRail.SetBounds(507,9,231,27);
            brushRail.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
            brushBox.SetBounds(746,7,76,25);
            var unit=new Label{Text="in",TextAlign=ContentAlignment.MiddleLeft};
            unit.SetBounds(824,4,22,30);
            brushLimit.SetBounds(848,4,120,30);
            brushBox.Anchor=unit.Anchor=brushLimit.Anchor=AnchorStyles.Top|AnchorStyles.Right;
            const string brushHelp="Brush diameter in inches. Each step changes it by 0.010 in, up to one fifth of the sticker width. Existing strokes keep their size.";
            foreach(Control c in new Control[]{label,brushRail,brushBox,unit,brushLimit}) {
                paintBar.Controls.Add(c);
                tip.SetToolTip(c,brushHelp);
                c.AccessibleDescription=brushHelp;
            }
            foreach(Control c in brushBox.Controls)tip.SetToolTip(c,brushHelp);
            brushRail.Scroll+=delegate{
                brushBox.Value=Math.Min(brushBox.Maximum,brushBox.Minimum+brushRail.Value*brushBox.Increment);
            };
            brushBox.ValueChanged+=delegate{BrushChanged();};
            SyncBrushLimit();
            SelectMode(null);
        }
        string PaintingHint() {
            if(view.PaintMode==EditView.SmoothTool)
                return view.Target==null?"Unlock a cut line to use Smooth.":
                    "Smooth   \u00b7   Brush over an unlocked cut line. Release to smooth that area.\n"+
                    (settings.SpacingPending(job)?"Pending spacing applies first.":"Smoothness sets the strength. Ctrl+Z undoes the stroke.");
            if(view.PaintMode==EditView.EraseTool)
                return "Erase   \u00b7   Brush over artwork to remove it from the print. Cut lines stay in place.\nCtrl+Z restores the last stroke. The original file stays intact.";
            if(view.PaintMode==EditView.AddTool)
                return "Include   \u00b7   Extend the sticker edge or fill a hole. Release to update both cuts.\nCtrl+Z undoes the stroke. Right-drag to pan.";
            if(view.PaintMode==EditView.CutTool)
                return "Exclude   \u00b7   Brush across an edge for a notch, or inside for a hole. Release to update both cuts.\nArtwork stays unchanged. Ctrl+Z undoes the stroke.";
            return null;
        }
    }
}
