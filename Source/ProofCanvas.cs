using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace StickerSheet {
    internal sealed class ProofCanvas : Control {
        internal readonly PreviewFrame Frame=new PreviewFrame();
        PrintProject page;
        string message;
        float zoom=1, shiftX,shiftY;
        Point last;
        public bool ShowRed,ShowBlue;
        bool crosses;
        int selectedCross,crossX,crossY;
        public void ShowCross(bool test,int selection,int shiftX=0,int shiftY=0) {
            if(test==crosses && selection==selectedCross && crossX==shiftX && crossY==shiftY)return;
            Frame.Clear();
            crosses=test;selectedCross=selection;crossX=shiftX;crossY=shiftY;Invalidate();
        }
        public Action ZoomChanged;
        public int Percent {get{return (int)Math.Round(100*zoom);}}
        int FitSide {
            get {
                if(page==null || page.width_in<=0 || page.height_in<=0)
                    return Math.Max(1,Math.Min(ClientSize.Width,ClientSize.Height)-36);
                double factor=Math.Min((ClientSize.Width-36)/page.width_in,(ClientSize.Height-36)/page.height_in);
                return Math.Max(1,(int)Math.Round(factor*Math.Max(page.width_in,page.height_in)));
            }
        }
        public ProofCanvas() {
            DoubleBuffered=true;ResizeRedraw=true;
            BackColor=Color.FromArgb(222,229,237);
            ForeColor=Color.FromArgb(66,86,109);
            AccessibleName="Full sheet print preview";
            TabStop=true;
        }
        public void Display(PrintProject value,string text) {
            Frame.Clear();
            page=value;message=text;Fit();
        }
        protected override void Dispose(bool disposing) {
            if(disposing)Frame.Clear();
            base.Dispose(disposing);
        }
        public void Fit() {
            shiftX=shiftY=0;zoom=1;Clamp();
        }
        void Clamp(bool notify=true) {
            float available=FitSide*zoom;
            float w=available,h=available;
            if(page!=null && page.width_in>0 && page.height_in>0) {
                double longer=Math.Max(page.width_in,page.height_in);
                w*=(float)(page.width_in/longer);h*=(float)(page.height_in/longer);
            }
            float dx=Math.Max(0,(w-ClientSize.Width)/2+18);
            float dy=Math.Max(0,(h-ClientSize.Height)/2+18);
            shiftX=Math.Min(dx,Math.Max(-dx,shiftX));
            shiftY=Math.Min(dy,Math.Max(-dy,shiftY));
            Cursor=zoom>1?Cursors.Hand:Cursors.Default;
            Invalidate();
            if(notify && ZoomChanged!=null)ZoomChanged();
        }
        public void Magnify(float factor) {
            ZoomAt(factor,new Point(Width/2,Height/2));
        }
        void ZoomAt(float factor,Point at) {
            if(page==null)return;
            float next=Math.Max(1,Math.Min(6,zoom*factor)), ratio=next/zoom;
            shiftX=shiftX*ratio+(1-ratio)*(at.X-Width/2);
            shiftY=shiftY*ratio+(1-ratio)*(at.Y-Height/2);
            zoom=next;
            Clamp();
        }
        protected override void OnResize(EventArgs e) {base.OnResize(e);Clamp(false);}
        protected override void OnMouseWheel(MouseEventArgs e) {
            ZoomAt((float)Math.Pow(1.25,e.Delta/120.0),e.Location);
        }
        protected override void OnMouseDown(MouseEventArgs e) {
            Focus();last=e.Location;
            if(e.Button==MouseButtons.Left && zoom>1){Capture=true;Cursor=Cursors.SizeAll;}
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            if(!Capture || e.Button!=MouseButtons.Left || zoom<=1)return;
            shiftX+=e.X-last.X;shiftY+=e.Y-last.Y;last=e.Location;
            Clamp(false);Cursor=Cursors.SizeAll;
        }
        protected override void OnMouseUp(MouseEventArgs e) {Capture=false;Clamp();}
        protected override void OnDoubleClick(EventArgs e) {
            if(zoom>1)Fit();else Magnify(2);
        }
        protected override void OnPaint(PaintEventArgs e) {
            var g=e.Graphics;
            if(page==null) {
                var area=ClientRectangle;area.Inflate(-36,-36);
                TextRenderer.DrawText(g,message??"",Font,area,ForeColor,
                    TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.WordBreak|TextFormatFlags.NoPrefix);
                return;
            }
            int side=(int)Math.Round(FitSide*zoom);
            int w=side,h=side;
            if(page.width_in>0 && page.height_in>0) {
                double factor=side/Math.Max(page.width_in,page.height_in);
                w=Math.Max(1,(int)Math.Round(page.width_in*factor));
                h=Math.Max(1,(int)Math.Round(page.height_in*factor));
            }
            var rect=new Rectangle((Width-w)/2+(int)shiftX,(Height-h)/2+(int)shiftY,w,h);
            int flags=(ShowRed?1:0)|(ShowBlue?2:0)|(page.ShowArt?4:0)|
                      (page.IncludeDot?8:0)|(page.IncludeMarks?16:0);
            Frame.Paint(this,g,page,flags,rect,delegate(Graphics target,bool fast){DrawPage(target,rect,fast);});
        }
        void DrawPage(Graphics g,Rectangle rect,bool fast) {
            int w=rect.Width,h=rect.Height;
            for(int i=5;i>=1;i--)using(var shadow=new SolidBrush(Color.FromArgb(10,25,42,64))) {
                g.FillRectangle(shadow,rect.X-i,rect.Y-i+2,w+2*i,h+2*i);
            }
            g.FillRectangle(Brushes.White,rect);
            g.PixelOffsetMode=PixelOffsetMode.Half;
            g.InterpolationMode=fast && !Capture?InterpolationMode.NearestNeighbor:
                fast?InterpolationMode.Bilinear:InterpolationMode.HighQualityBicubic;
            if(!crosses)DrawPreview(g,rect,page,ShowRed,ShowBlue);
            else {
                page.DrawPrintLayer(g,rect,page.ShowArt);
                if((!ShowBlue && !ShowRed) || selectedCross<0 || selectedCross>=5)return;
                var pair=page.CrossPair(selectedCross);
                // The highlight identifies the printed target. Only the blade
                // paths move with correction. Never clip the full five-cross mask
                // to a square, since the larger targets overlap at the corners.
                HighlightCross(g,rect,pair[0].ScreenPath,pair[1].ScreenPath);
                page.DrawStudioLines(g,rect,ShowRed,ShowBlue,pair,crossX,crossY);
            }
        }
        void HighlightCross(Graphics g,Rectangle rect,PointF[] horizontal,PointF[] vertical) {
            float scale=rect.Width/(508f*(float)page.width_in);
            float sy=rect.Height/(508f*(float)page.height_in);
            float x=rect.X+vertical[0].X*scale,y=rect.Y+horizontal[0].Y*sy;
            float dx=Math.Abs(horizontal[1].X-horizontal[0].X)/2f;
            float dy=Math.Abs(vertical[1].Y-vertical[0].Y)/2f;
            using(var tint=new SolidBrush(Color.FromArgb(14,28,104,205)))
            using(var pen=new Pen(Color.FromArgb(87,150,223),1.5f)) {
                if(dx<=635 && dy<=635) {
                    // Preserve the half-inch margin of the original square tile.
                    float w=(dx+254)*scale,h=(dy+254)*sy;
                    g.FillRectangle(tint,x-w,y-h,2*w,2*h);
                    g.DrawRectangle(pen,x-w,y-h,2*w,2*h);
                    return;
                }
                // Follow the long arms, leaving the neighboring scales untinted.
                float r=254*scale,l=x-(dx+24)*scale,t=y-(dy+24)*sy;
                float right=x+(dx+24)*scale,bottom=y+(dy+24)*sy;
                var outline=new[]{
                    new PointF(x-r,t),new PointF(x+r,t),new PointF(x+r,y-r),
                    new PointF(right,y-r),new PointF(right,y+r),new PointF(x+r,y+r),
                    new PointF(x+r,bottom),new PointF(x-r,bottom),new PointF(x-r,y+r),
                    new PointF(l,y+r),new PointF(l,y-r),new PointF(x-r,y-r)
                };
                g.FillPolygon(tint,outline);g.DrawPolygon(pen,outline);
            }
        }
        internal static void DrawPreview(Graphics g,Rectangle rect,PrintProject sheet,bool red,bool blue) {
            sheet.DrawPrintLayer(g,rect,sheet.ShowArt);
            if(sheet.HasLines && (sheet.studioOnly || sheet.EditedLines)){sheet.DrawStudioLines(g,rect,red,blue);return;}
            if(red && sheet.RedInk!=null)g.DrawImage(sheet.RedInk,rect);
            if(blue && sheet.BlueInk!=null)g.DrawImage(sheet.BlueInk,rect);
        }
        public float[] Position {
            get {return new[]{zoom,shiftX/FitSide,shiftY/FitSide};}
            set {
                if(value==null){Fit();return;}
                zoom=value[0];shiftX=value[1]*FitSide;shiftY=value[2]*FitSide;
                Clamp();
            }
        }
    }
}
