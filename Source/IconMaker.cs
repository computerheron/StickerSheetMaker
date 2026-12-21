using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Drawing.Imaging;
class IconMaker {
    static byte[] Draw(int side) {
        using(var big=new Bitmap(512,512))
        using(var g=Graphics.FromImage(big))
        using(var p=new GraphicsPath())
        using(var stream=new MemoryStream()) {
            g.SmoothingMode=SmoothingMode.AntiAlias;
            g.TranslateTransform(256,256);g.ScaleTransform(6.2f,6.2f);g.RotateTransform(-9);
            p.AddArc(-33,-33,20,20,180,90);p.AddArc(13,-33,20,20,270,90);
            p.AddLine(33,9,9,33);p.AddArc(-33,13,20,20,90,90);p.CloseFigure();
            using(var fill=new LinearGradientBrush(new Point(-12,-34),new Point(19,33),Color.FromArgb(42,148,245),Color.FromArgb(26,63,164))) g.FillPath(fill,p);
            using(var border=new Pen(Color.White,2)) g.DrawPath(border,p);
            g.FillPolygon(Brushes.White,new[]{new Point(9,33),new Point(9,9),new Point(33,9)});
            g.FillEllipse(Brushes.White,-19,-13,7,10);g.FillEllipse(Brushes.White,4,-13,7,10);
            using(var smile=new Pen(Color.White,3.5f))g.DrawArc(smile,-17,-5,25,17,15,150);
            using(var icon=new Bitmap(big,side,side))icon.Save(stream,ImageFormat.Png);
            return stream.ToArray();
        }
    }
    static void Main(string[] args) {
        int[] sizes={16,20,24,32,40,48,64,128,256};var images=sizes.Select(Draw).ToArray();
        using(var w=new BinaryWriter(File.Create(args[0]))) {
            w.Write((short)0);w.Write((short)1);w.Write((short)sizes.Length);
            int offset=6+sizes.Length*16;
            for(int i=0;i<sizes.Length;i++) {
                w.Write((byte)sizes[i]);w.Write((byte)sizes[i]);w.Write((short)0);
                w.Write((short)1);w.Write((short)32);w.Write(images[i].Length);w.Write(offset);offset+=images[i].Length;
            }
            foreach(var image in images)w.Write(image);
        }
    }
}
