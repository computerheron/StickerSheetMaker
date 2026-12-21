using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

// Build a native multi-resolution icon without external image files.
internal static class PrintIconMaker {
    static readonly Color Navy=Color.FromArgb(13,48,105);
    static readonly Color Coral=Color.FromArgb(255,78,51);

    static void Round(Graphics g, Brush fill, float x, float y, float w, float h, float r) {
        float d=2*r;
        using(var p=new GraphicsPath()) {
            p.AddArc(x,y,d,d,180,90);p.AddArc(x+w-d,y,d,d,270,90);
            p.AddArc(x+w-d,y+h-d,d,d,0,90);p.AddArc(x,y+h-d,d,d,90,90);
            p.CloseFigure();g.FillPath(fill,p);
        }
    }

    static byte[] Draw(int side) {
        bool small=side<32;
        using(var image=new Bitmap(side*4,side*4,PixelFormat.Format32bppPArgb))
        using(var g=Graphics.FromImage(image))
        using(var dark=new SolidBrush(Navy))
        using(var red=new SolidBrush(Coral))
        using(var body=new LinearGradientBrush(new Point(29,14),new Point(35,49),
            Color.FromArgb(60,176,255),Color.FromArgb(20,82,197)))
        using(var paper=new LinearGradientBrush(new Point(0,35),new Point(0,46),
            Color.FromArgb(160,201,249),Color.White)) {
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.ScaleTransform(side/16f,side/16f);
            // Input paper, rolled front housing and status lamp.
            Round(g,dark,12,1,40,26,5);
            Round(g,Brushes.White,15,4,34,20,2);
            Round(g,dark,1,15,62,36,8);
            Round(g,body,3.5f,17.5f,57,30,6);
            if(!small) {
                using(var light=new SolidBrush(Color.FromArgb(120,255,255,255)))
                    Round(g,light,9,18.5f,46,1.5f,.75f);
                Round(g,dark,9,22,13,5,2.5f);
                Round(g,Brushes.White,11,23.5f,9,2,1);
            }
            g.FillEllipse(Brushes.White,48,21,7,7);
            g.FillEllipse(red,49,22,5,5);
            Round(g,dark,7,31,50,14,4);
            Round(g,dark,12,34,40,29,4);
            paper.WrapMode=WrapMode.TileFlipXY;
            Round(g,Brushes.White,15,36,34,24,2);
            g.FillRectangle(paper,15,36,34,9);

            // The round sticker has a lifted corner and a dashed cut path.
            // Preserve the silhouette at taskbar sizes by dropping the dashes.
            if(!small)using(var cut=new Pen(Navy,1.4f)) {
                cut.DashPattern=new float[]{2.5f,1.6f};
                g.DrawEllipse(cut,22,38,20,20);
            }
            using(var sticker=new GraphicsPath()) {
                sticker.AddArc(24,40,16,16,90,270);sticker.CloseFigure();
                g.FillPath(red,sticker);
            }
            using(var fold=new SolidBrush(Color.FromArgb(172,37,38)))
            using(var corner=new GraphicsPath()) {
                corner.AddBezier(32,56,32,49,33,48,40,48);
                corner.CloseFigure();
                g.FillPath(fold,corner);
            }
            using(var icon=new Bitmap(side,side,PixelFormat.Format32bppArgb))
            using(var target=Graphics.FromImage(icon))
            using(var stream=new MemoryStream()) {
                target.InterpolationMode=InterpolationMode.HighQualityBicubic;
                target.PixelOffsetMode=PixelOffsetMode.Half;
                target.DrawImage(image,new Rectangle(0,0,side,side));
                icon.Save(stream,ImageFormat.Png);
                return stream.ToArray();
            }
        }
    }

    static void Main(string[] args) {
        int[] sizes={16,20,24,32,40,48,64,96,128,256};
        var images=sizes.Select(Draw).ToArray();
        using(var writer=new BinaryWriter(File.Create(args[0]))) {
            writer.Write((ushort)0);writer.Write((ushort)1);writer.Write((ushort)sizes.Length);
            int offset=6+16*sizes.Length;
            for(int i=0;i<sizes.Length;i++) {
                writer.Write((byte)(sizes[i]%256));writer.Write((byte)(sizes[i]%256));
                writer.Write((ushort)0);writer.Write((ushort)1);writer.Write((ushort)32);
                writer.Write(images[i].Length);writer.Write(offset);offset+=images[i].Length;
            }
            foreach(var image in images)writer.Write(image);
        }
    }
}
