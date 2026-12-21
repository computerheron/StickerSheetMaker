using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace StickerSheet {
    // Only geometry is painted. Every stroke is an ordered chain of round
    // brush impressions, in the same artwork-relative units as a drag.
    internal sealed partial class EditView {
        readonly List<PaintStroke> strokes=new List<PaintStroke>();
        readonly Stack<PaintStroke> undrawn=new Stack<PaintStroke>();
        readonly List<PointF> ink=new List<PointF>();
        string tool;
        double strokeRadius;
        public const string AddTool="include", CutTool="exclude", EraseTool="erase";
        PaintStroke[] appliedPaint=new PaintStroke[0];
        Bitmap pendingLayer;
        TextureBrush erasedMarks;
        PointF marksCenter;
        float marksUnits;
        public void SetPaintHistory(MoveEdit[] edits) {
            appliedPaint=edits.Where(edit=>edit.paint!=null).SelectMany(edit=>edit.paint).ToArray();
            DropLayers();
        }
        void DropLayers() {
            if(erasedMarks!=null){erasedMarks.Dispose();erasedMarks=null;}
            if(pendingLayer!=null){pendingLayer.Dispose();pendingLayer=null;}
        }
        public int BrushDiameter=200;
        public bool Painting {get{return tool!=null;}}
        public bool HasPaint {get{return strokes.Count!=0;}}
        public bool CanRestoreStroke {get{return undrawn.Count!=0;}}
        public int StrokeCount {get{return strokes.Count;}}
        public PaintStroke[] PendingPaint {get{return HasPaint?strokes.ToArray():null;}}
        public Action PaintChanged;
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
                   mode==CutTool?Color.FromArgb(177,66,12):Color.FromArgb(27,89,174);
        }
        void StrokeChanged() {
            if(PaintChanged!=null)PaintChanged();
            Invalidate();
        }
        public void UndoStroke() {
            if(!HasPaint)return;
            undrawn.Push(strokes[strokes.Count-1]);strokes.RemoveAt(strokes.Count-1);
            StrokeChanged();
        }
        public void RestoreStroke() {
            if(!CanRestoreStroke)return;
            strokes.Add(undrawn.Pop());StrokeChanged();
        }
        public void ClearStrokes() {
            strokes.Clear();undrawn.Clear();ink.Clear();StrokeChanged();
        }
        bool PaintDown(MouseEventArgs e) {
            if(!Painting || e.Button!=MouseButtons.Left)return false;
            if(tool==EraseTool && !HasPaint && appliedPaint.Length==0)return true;
            strokeRadius=BrushDiameter/(2000.0*inches);
            ink.Clear();ink.Add(World(e.Location));
            Capture=true;Invalidate();return true;
        }
        void ExtendStroke(Point point,bool finish) {
            PointF p=World(point);
            // Preserve corners while bounding the file size at high zoom.
            double limit=finish?1e-8:Math.Min(.00125,strokeRadius*.08);
            if(Dist2(ink[ink.Count-1],p)>limit*limit)ink.Add(p);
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
            strokes.Add(new PaintStroke{mode=tool,r=strokeRadius,xy=xy});
            ink.Clear();undrawn.Clear();Capture=false;
            StrokeChanged();return true;
        }
        void PaintCaptureLost() {if(ink.Count!=0){ink.Clear();Invalidate();}}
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
        // Render the history in screen coordinates for the pending eraser.
        // Transparent pixels clear pending paint. A hatch shows exactly
        // where the eraser hits an earlier, already-applied stroke.
        Brush EraserFill(Matrix world,float units) {
            if(appliedPaint.Length==0)return Brushes.Transparent;
            if(erasedMarks!=null && marksCenter==center && marksUnits==units)return erasedMarks;
            if(erasedMarks!=null){erasedMarks.Dispose();erasedMarks=null;}
            using(var mask=new Bitmap(Width,Height,System.Drawing.Imaging.PixelFormat.Format32bppPArgb))
            using(var hatch=new HatchBrush(HatchStyle.ForwardDiagonal,
                        Color.FromArgb(195,107,46,173),Color.FromArgb(92,240,229,255))) {
                using(var layer=Graphics.FromImage(mask)) {
                    layer.CompositingMode=CompositingMode.SourceCopy;
                    layer.SmoothingMode=SmoothingMode.AntiAlias;
                    layer.PixelOffsetMode=PixelOffsetMode.HighQuality;
                    foreach(var stroke in appliedPaint) {
                        var points=StrokePoints(stroke);
                        world.TransformPoints(points);
                        StrokeShape(layer,stroke.mode==EraseTool?Brushes.Transparent:hatch,
                                    (float)stroke.r*units,points);
                    }
                }
                erasedMarks=new TextureBrush(mask,WrapMode.Clamp);
            }
            marksCenter=center;marksUnits=units;
            return erasedMarks;
        }
        void DrawPending(Graphics g,float units) {
            if(Width<1 || Height<1)return;
            if(pendingLayer==null || pendingLayer.Size!=ClientSize) {
                DropLayers();
                pendingLayer=new Bitmap(Width,Height,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                Disposed-=PaintingDisposed;Disposed+=PaintingDisposed;
            }
            using(var world=g.Transform)
            using(var add=new SolidBrush(Color.FromArgb(126,0,210,132)))
            using(var cut=new SolidBrush(Color.FromArgb(146,255,112,24)))
            using(var layer=Graphics.FromImage(pendingLayer)) {
                layer.Clear(Color.Transparent);
                layer.CompositingMode=CompositingMode.SourceCopy;
                layer.SmoothingMode=SmoothingMode.AntiAlias;
                layer.PixelOffsetMode=PixelOffsetMode.HighQuality;
                for(int i=0;i<strokes.Count+(ink.Count==0?0:1);i++) {
                    var stroke=i==strokes.Count?null:strokes[i];
                    string mode=stroke==null?tool:stroke.mode;
                    float radius=(float)(stroke==null?strokeRadius:stroke.r)*units;
                    var points=stroke==null?ink.ToArray():StrokePoints(stroke);
                    world.TransformPoints(points);
                    Brush fill=mode==EraseTool?EraserFill(world,units):mode==AddTool?add:cut;
                    StrokeShape(layer,fill,radius,points);
                }
            }
            var state=g.Save();
            g.ResetTransform();
            g.DrawImageUnscaled(pendingLayer,0,0);
            g.Restore(state);
        }
        void PaintingDisposed(object sender,EventArgs e) {DropLayers();}
        void PaintOverlay(Graphics g,float units) {
            if(HasPaint || ink.Count>0)DrawPending(g,units);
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
        Button clearPaint;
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
            view.SetPaintHistory(job.edits);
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
            paintBar.SetBounds(0,91,ClientSize.Width,40);
            paintBar.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
            paintBar.BackColor=Color.FromArgb(245,248,252);
            toolbar.Controls.Add(paintBar);
            ModeButton(12,72,null,"Drag","Reshape the cut lines. With both unlocked, pull red to keep blue at the applied outer spacing.");
            ModeButton(90,100,EditView.AddTool,"+  Include","Paint material to keep. Touch the main shape or cover a hole, then press Redraw.");
            ModeButton(196,100,EditView.CutTool,"-  Exclude","Paint a notch or an interior cutout, including over printed art. Press Redraw to update both cuts.");
            ModeButton(302,82,EditView.EraseTool,"Erase","Remove parts of earlier Include or Exclude strokes. Purple hatching shows saved paint to remove on Redraw.");
            var label=new Label{Text="Brush size",TextAlign=ContentAlignment.MiddleLeft};
            label.SetBounds(402,4,79,30);
            brushRail.SetBounds(477,9,153,27);
            brushBox.SetBounds(637,7,76,25);
            var unit=new Label{Text="in",TextAlign=ContentAlignment.MiddleLeft};
            unit.SetBounds(715,4,24,30);
            brushLimit.SetBounds(740,4,100,30);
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
            clearPaint=AddButton(paintBar,"Clear paint",ClientSize.Width-129,117,delegate{view.ClearStrokes();},
                "Clear the paint waiting for Redraw. Use Undo to revert an applied change.");
            clearPaint.Anchor=AnchorStyles.Right|AnchorStyles.Top;clearPaint.Top=5;clearPaint.Height=29;
            SelectMode(null);
        }
        string PaintingHint() {
            if(view.PaintMode==EditView.EraseTool)
                return "Erase   ·   Brush over Include or Exclude paint. Purple hatching marks previously applied paint to remove.\nPress Redraw to update the cuts. Undo restores the last stroke.";
            if(view.HasPaint)
                return String.Format("{0} pending stroke{1}   ·   Press Redraw to update both contours. Undo removes the last stroke.\nThe printed artwork stays unchanged. Redraw or clear the paint before using Apply.",
                    view.StrokeCount,view.StrokeCount==1?"":"s");
            if(view.PaintMode==EditView.AddTool)
                return "Include   ·   Paint onto the sticker to extend its edge or fill a hole. Press Redraw to apply.\nBrush size is the diameter. Right-drag to pan.";
            if(view.PaintMode==EditView.CutTool)
                return "Exclude   ·   Paint across an edge for a notch, or inside for a hole. Press Redraw to apply.\nYou can paint over printed areas. Right-drag to pan.";
            return null;
        }
    }
}
