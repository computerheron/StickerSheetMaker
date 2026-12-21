using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace StickerSheet {
    // One opaque, screen-sized frame per preview, never a print source.
    // Moving an exposed window can repaint the same large artwork repeatedly.
    // During live sizing reuse that frame, then render once at the final size.
    internal sealed class PreviewFrame {
        Bitmap pixels;
        RectangleF page;
        Size size;
        Point margin;
        object content;
        int layers;
        Color background;
        bool moving,temporary;
        internal bool Moving {get{return moving;}}

        internal void Track(Form form,Control view) {
            form.ResizeBegin+=delegate{moving=true;};
            form.ResizeEnd+=delegate {
                moving=false;
                if(temporary) {
                    temporary=false;
                    view.Invalidate();
                }
            };
        }
        internal void Clear() {
            if(pixels!=null)pixels.Dispose();
            pixels=null;content=null;
        }
        internal void Paint(Control view,Graphics g,object source,int flags,RectangleF bounds,
                            Action<Graphics,bool> render) {
            Size viewport=view.ClientSize;
            if(viewport.Width<=0 || viewport.Height<=0 || bounds.Width<=0 || bounds.Height<=0)return;
            if(view.Capture) {render(g,true);return;}
            if(pixels!=null && source==content && layers==flags && background==view.BackColor &&
               pixels.HorizontalResolution==g.DpiX && pixels.VerticalResolution==g.DpiY) {
                if(size==viewport && bounds==page) {
                    g.DrawImageUnscaled(pixels,-margin.X,-margin.Y);
                    return;
                }
                if(moving) {
                    temporary=true;
                    float sx=bounds.Width/page.Width,sy=bounds.Height/page.Height;
                    var target=Rectangle.Round(new RectangleF(
                        bounds.X-(page.X+margin.X)*sx,bounds.Y-(page.Y+margin.Y)*sy,
                        pixels.Width*sx,pixels.Height*sy));
                    // At high zoom a resize can expose a new part of the sheet.
                    // Never stretch the wrong crop to cover those new pixels.
                    if(!target.Contains(Rectangle.Intersect(view.ClientRectangle,Rectangle.Round(bounds)))) {
                        render(g,true);
                        return;
                    }
                    var state=g.Save();
                    try {
                        g.SmoothingMode=SmoothingMode.None;
                        g.CompositingMode=CompositingMode.SourceCopy;
                        g.InterpolationMode=InterpolationMode.NearestNeighbor;
                        g.PixelOffsetMode=PixelOffsetMode.Half;
                        g.DrawImage(pixels,target);
                    } finally {g.Restore(state);}
                    return;
                }
            }
            Clear();
            // Keep a small margin for newly exposed edges when zoomed in.
            // Cap memory on multi-monitor desktops, including during 600% zoom.
            margin=new Point(bounds.Width>viewport.Width?viewport.Width/10:0,
                             bounds.Height>viewport.Height?viewport.Height/10:0);
            int width=viewport.Width+2*margin.X,height=viewport.Height+2*margin.Y;
            if((long)width*height>12*1024*1024) {
                temporary=moving;
                render(g,moving);
                return;
            }
            var frame=new Bitmap(width,height,PixelFormat.Format32bppPArgb);
            try {
                frame.SetResolution(g.DpiX,g.DpiY);
                using(var buffer=Graphics.FromImage(frame)) {
                    buffer.Clear(view.BackColor);
                    buffer.TranslateTransform(margin.X,margin.Y);
                    render(buffer,false);
                }
            } catch {frame.Dispose();throw;}
            pixels=frame;size=viewport;page=bounds;content=source;layers=flags;background=view.BackColor;
            g.DrawImageUnscaled(pixels,-margin.X,-margin.Y);
        }
    }
}
