using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace StickerSheet {
    internal class Surface : Control {
        internal readonly PreviewFrame Frame=new PreviewFrame();
        public Bitmap image;
        Bitmap front;
        byte[] frontBytes;
        internal Bitmap RearImage {get;private set;}
        public bool HasInput, Generating, Single;
        public Surface() { DoubleBuffered=true; ResizeRedraw=true; BackColor=Color.FromArgb(232,238,245); Cursor=Cursors.Hand; }
        // Keep one page per face. A sticker is only needed while displayed.
        void DetachImage() {
            Frame.Clear();
            if(image!=null && image!=front && image!=RearImage)image.Dispose();
            image=null;
        }
        void ClearPages() {
            DetachImage();
            if(front!=null)front.Dispose();
            if(RearImage!=null)RearImage.Dispose();
            front=RearImage=null;frontBytes=null;
        }
        public void ShowImage(byte[] bytes) {
            if(bytes==null){ClearPages();Invalidate();return;}
            var next=!Single && bytes==frontBytes?front:Result.GetImage(bytes);
            DetachImage();
            if(!Single && next!=front) {
                if(front!=null)front.Dispose();
                front=next;frontBytes=bytes;
            }
            image=next;Invalidate();
        }
        internal void ShowRearImage(Bitmap page) {
            DetachImage();
            if(RearImage!=null && RearImage!=page)RearImage.Dispose();
            image=RearImage=page;Single=false;Invalidate();
        }
        protected override void Dispose(bool disposing) {
            if(disposing)ClearPages();
            base.Dispose(disposing);
        }
        protected override void OnPaint(PaintEventArgs e) {
            Graphics g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            if(image!=null) {
                var factor=Math.Min((float)Width/image.Width,(float)Height/image.Height);
                float w=image.Width*factor,h=image.Height*factor;
                var bounds=new RectangleF((Width-w)/2,(Height-h)/2,w,h);
                Frame.Paint(this,g,image,0,bounds,delegate(Graphics target,bool fast) {
                    target.SmoothingMode=SmoothingMode.AntiAlias;
                    target.InterpolationMode=fast?InterpolationMode.Bilinear:InterpolationMode.HighQualityBicubic;
                    target.PixelOffsetMode=PixelOffsetMode.HighQuality;
                    target.DrawImage(image,bounds);
                });
            } else {
                var state=g.Save();
                float scale=Math.Min(Width/208f,Height/156f);
                g.TranslateTransform(Width/2,Height/2-23*scale);
                g.ScaleTransform(scale,scale);
                g.RotateTransform(-10);
                using(var brush=new SolidBrush(Color.FromArgb(220,231,244)))
                using(var pen=new Pen(Color.FromArgb(38,99,177),2.4f))
                using(var face=new SolidBrush(Color.FromArgb(49,113,194)))
                using(var sheet=new GraphicsPath()) {
                    sheet.AddLine(-23,-31,23,-31);
                    sheet.AddArc(15,-31,16,16,270,90);
                    sheet.AddLine(31,-23,31,12);
                    sheet.AddLine(31,12,12,31);
                    sheet.AddLine(12,31,-23,31);
                    sheet.AddArc(-31,15,16,16,90,90);
                    sheet.AddArc(-31,-31,16,16,180,90);
                    sheet.CloseFigure();
                    g.TranslateTransform(3,4);g.FillPath(brush,sheet);g.TranslateTransform(-3,-4);
                    g.FillPath(Brushes.White,sheet);g.DrawPath(pen,sheet);
                    g.FillPolygon(brush,new Point[]{new Point(12,31),new Point(12,12),new Point(31,12)});
                    g.DrawLines(pen,new Point[]{new Point(12,31),new Point(12,12),new Point(31,12)});
                    g.FillEllipse(face,-15,-10,6,8);g.FillEllipse(face,4,-10,6,8);
                    g.DrawArc(pen,-12,-4,18,16,15,150);
                }
                g.Restore(state);
                string title=Generating?(Single?"Drawing sticker…":"Building sheet…"):HasInput?"Click to retry":"Drop an image or folder";
                TextRenderer.DrawText(g,title, Font,
                    new Rectangle(0,Height/2+(int)(19*scale),Width,(int)(23*scale)),
                    Color.FromArgb(35,57,82),TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                TextRenderer.DrawText(g,Generating?"":HasInput?"Single sticker":"PNG  /  WebP  /  JPG",Font,
                    new Rectangle(0,Height/2+(int)(42*scale),Width,(int)(23*scale)),
                    Color.FromArgb(79,102,129),TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
            }
            base.OnPaint(e);
        }
    }

}
