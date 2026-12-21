using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace StickerSheet {
    // The window owns the projects. Two opens of the same file still have
    // distinct indexes and can be selected and closed independently.
    internal sealed class SheetTabs : Control, IMessageFilter {
        public Action<int> SelectPage, ClosePage;
        public Action<int,Point> PageMenu;
        public Action OpenPage;
        public Action<Point> RecentMenu;
        static readonly Color Ink=Color.FromArgb(29,48,72), Accent=Color.FromArgb(25,86,168),
            Muted=Color.FromArgb(75,94,115), Rule=Color.FromArgb(178,193,210);
        readonly ToolTip tips=new ToolTip{InitialDelay=380,ReshowDelay=90,AutoPopDelay=10000,ShowAlways=true};
        string[] paths=new string[0], titles=new string[0];
        int[] numbers=new int[0];
        int selected=-1, gap, start, end, span=1, offset, limit;
        double fraction;
        int hot=-1, pressed=-1;
        bool hotClose, pressedClose;
        const int Back=-2, Forward=-3, NewTab=-4;
        const int Wheel=0x020A, HorizontalWheel=0x020E;

        public SheetTabs() {
            DoubleBuffered=true;
            ResizeRedraw=true;
            TabStop=false;
            SetStyle(ControlStyles.Selectable,false);
            BackColor=Color.FromArgb(223,231,241);
            AccessibleRole=AccessibleRole.PageTabList;
            AccessibleName="Open sheets";
        }

        public void SetPages(string[] paths,int selectedIndex) {
            this.paths=paths==null?new string[0]:(string[])paths.Clone();
            selected=selectedIndex>=0 && selectedIndex<this.paths.Length?selectedIndex:-1;
            titles=Array.ConvertAll(this.paths,p=>Path.GetFileNameWithoutExtension(p)??"");
            numbers=new int[titles.Length];
            var names=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            for(int i=0;i<titles.Length;i++) {
                int seen;
                names.TryGetValue(titles[i],out seen);
                numbers[i]=names[titles[i]]=seen+1;
            }
            for(int i=0;i<titles.Length;i++)if(names[titles[i]]==1)numbers[i]=0;
            AccessibleDescription=selected<0?"No sheet selected":String.Format(
                "Sheet {0} of {1}. {2}",selected+1,this.paths.Length,this.paths[selected]);
            Arrange();
        }

        protected override void OnResize(EventArgs e) {
            base.OnResize(e);
            if(paths!=null)Arrange();
        }
        void Arrange() {
            gap=Math.Max(1,Height/8);
            int minimum=Math.Max(1,Height*4), maximum=Math.Max(minimum,Height*6);
            start=2*gap;
            end=Width-Height-2*gap;
            if(paths.Length*minimum>end-start) {
                // Reserve both overflow arrows so the tabs do not move when
                // reaching either end. The new tab button stays accessible.
                start=Height;
                end-=Height;
            }
            end=Math.Max(start+1,end);
            int viewport=end-start;
            span=Math.Max(minimum,Math.Min(maximum,viewport/Math.Max(1,paths.Length)));
            limit=Math.Max(0,paths.Length*span-viewport);
            if(selected>=0)offset=Math.Max((selected+1)*span-viewport,Math.Min(selected*span,offset));
            fraction=0;
            ScrollTo(offset);
        }
        void ScrollTo(int position) {
            offset=Math.Max(0,Math.Min(position,limit));
            pressed=-1;Hover(-1,false);
            Invalidate();
        }
        Rectangle Tab(int i) {
            return new Rectangle(start+i*span-offset,gap,span,Math.Max(1,Height-gap));
        }
        Rectangle CloseBox(Rectangle tab) {
            int side=Height*3/5;
            return new Rectangle(tab.Right-side-gap,tab.Top+(tab.Height-side)/2,side,side);
        }
        Rectangle ButtonArea(int direction) {
            int x=direction==Back?0:direction==Forward?end:
                limit>0?end+Height:start+span*paths.Length+gap;
            return new Rectangle(x,0,Height,Height);
        }
        bool Available(int direction) {
            return direction==NewTab || (direction==Back?offset>0:offset<limit);
        }
        int Hit(Point p,out bool close) {
            close=false;
            if(!ClientRectangle.Contains(p))return -1;
            if(ButtonArea(NewTab).Contains(p))return NewTab;
            if(p.X<start || p.X>=end) {
                int dir=p.X<start?Back:Forward;
                return limit>0 && ButtonArea(dir).Contains(p) && Available(dir)?dir:-1;
            }
            int i=(p.X-start+offset)/span;
            if(i>=paths.Length || !Tab(i).Contains(p))return -1;
            close=CloseBox(Tab(i)).Contains(p);
            return i;
        }
        void Hover(int i,bool close) {
            if(hot==i && hotClose==close)return;
            hot=i;hotClose=close;
            Cursor=i==-1?Cursors.Default:Cursors.Hand;
            string hint=i==NewTab?"Open sheets in new tabs (Ctrl+O)\nRight-click for the 10 most recent files.":i==Back?"Scroll tabs left":i==Forward?"Scroll tabs right":i<0?null:
                (close?"Close tab\n":"")+paths[i];
            tips.SetToolTip(this,hint);
            Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            bool close;
            int i=Hit(e.Location,out close);
            Hover(i,close);
        }
        protected override void OnMouseLeave(EventArgs e) {
            base.OnMouseLeave(e);Hover(-1,false);
        }
        // Windows may deliver the wheel to a focused sibling (including the
        // zoomable proof). Intercept it only while over this overflowing strip.
        protected override void OnHandleCreated(EventArgs e) {
            base.OnHandleCreated(e);
            Application.AddMessageFilter(this);
        }
        protected override void OnHandleDestroyed(EventArgs e) {
            Application.RemoveMessageFilter(this);
            base.OnHandleDestroyed(e);
        }
        bool IMessageFilter.PreFilterMessage(ref Message m) {
            if((m.Msg!=Wheel && m.Msg!=HorizontalWheel) || limit==0 || !Visible ||
                Form.ActiveForm!=FindForm())return false;
            long pt=m.LParam.ToInt64();
            Point at=PointToClient(new Point(unchecked((short)pt),unchecked((short)(pt>>16))));
            if(!ClientRectangle.Contains(at))return false;
            ScrollMessage(m,at);
            return true;
        }
        void ScrollMessage(Message m,Point at) {
            // Windows reports a rightward tilt as positive and downward
            // vertical scrolling as negative, both in the signed high word.
            int delta=unchecked((short)(m.WParam.ToInt64()>>16));
            ScrollWheel(m.Msg==HorizontalWheel?delta:-delta,at);
        }
        void ScrollWheel(int delta,Point at) {
            // Preserve partial high-resolution wheel deltas, without changing
            // the selected sheet. Both vertical and Shift+wheel pan this row.
            fraction+=span*(delta/120.0);
            int pixels=(int)fraction;
            if(pixels==0)return;
            fraction-=pixels;
            ScrollTo(offset+pixels);
            bool close;
            int i=Hit(at,out close);
            Hover(i,close);
        }
        protected override void OnMouseWheel(MouseEventArgs e) {
            if(limit>0)ScrollWheel(-e.Delta,e.Location);
            else base.OnMouseWheel(e);
        }
        protected override void WndProc(ref Message m) {
            if(m.Msg==HorizontalWheel && limit>0) {
                ScrollMessage(m,PointToClient(MousePosition));
                m.Result=IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }
        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);
            pressed=Hit(e.Location,out pressedClose);
        }
        protected override void OnMouseUp(MouseEventArgs e) {
            base.OnMouseUp(e);
            bool close;
            int i=Hit(e.Location,out close), before=pressed;
            pressed=-1;
            if(i==-1 || i!=before)return;
            if(i==NewTab) {
                if(e.Button==MouseButtons.Left && OpenPage!=null)OpenPage();
                else if(e.Button==MouseButtons.Right && RecentMenu!=null)RecentMenu(e.Location);
                return;
            }
            if(i<0) {
                if(e.Button==MouseButtons.Left)ScrollTo(offset+(i==Back?-span:span));
                return;
            }
            if(e.Button==MouseButtons.Right) {
                if(PageMenu!=null)PageMenu(i,e.Location);
            } else if(e.Button==MouseButtons.Middle || (e.Button==MouseButtons.Left && pressedClose && close)) {
                if(ClosePage!=null)ClosePage(i);
            } else if(e.Button==MouseButtons.Left && !pressedClose && !close && SelectPage!=null)SelectPage(i);
        }

        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            if(Height<8)return;
            var g=e.Graphics;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            const TextFormatFlags flags=TextFormatFlags.NoPrefix|TextFormatFlags.VerticalCenter|
                TextFormatFlags.SingleLine|TextFormatFlags.NoPadding|
                TextFormatFlags.PreserveGraphicsClipping;
            using(var rule=new Pen(Rule,Math.Max(1f,Height/40f)))
            using(var hover=new SolidBrush(Color.FromArgb(241,245,250)))
            using(var mark=new SolidBrush(Accent))
            using(var press=new SolidBrush(Color.FromArgb(208,220,235))) {
                var state=g.Save();
                g.SetClip(new Rectangle(start,0,end-start,Height),CombineMode.Intersect);
                int first=offset/span;
                for(int i=first;i<paths.Length && Tab(i).Left<end;i++) {
                    Rectangle tab=Tab(i), x=CloseBox(tab);
                    if(tab.Width<Height)continue;
                    bool current=i==selected;
                    if(current || hot==i) {
                        int d=gap*4;
                        using(var outline=new GraphicsPath()) {
                            int edge=tab.Bottom-(current?0:gap);
                            outline.AddArc(tab.Left+1,tab.Top,d,d,180,90);
                            outline.AddArc(tab.Right-1-d,tab.Top,d,d,270,90);
                            if(current) {
                                // The white surface continues straight into
                                // the toolbar underneath the selected sheet.
                                outline.AddLine(tab.Right-1,edge+1,tab.Left+1,edge+1);
                            } else {
                                outline.AddArc(tab.Right-1-d,edge-d,d,d,0,90);
                                outline.AddArc(tab.Left+1,edge-d,d,d,90,90);
                            }
                            outline.CloseFigure();
                            g.FillPath(current?Brushes.White:hover,outline);
                        }
                    } else if(i+1!=selected && i+1!=hot && i+1<paths.Length)
                        g.DrawLine(rule,tab.Right,tab.Top+2*gap,tab.Right,tab.Bottom-2*gap);
                    // Small sheet glyph and room for the filename.
                    int left=tab.Left+2*gap, top=tab.Top+tab.Height/2-gap*3/2;
                    using(var shape=new GraphicsPath()) {
                        shape.AddPolygon(new[]{new Point(left,top),new Point(left+2*gap,top),
                            new Point(left+2*gap,top+2*gap),new Point(left+gap,top+3*gap),
                            new Point(left,top+3*gap)});
                        g.FillPath(current?mark:Brushes.SlateGray,shape);
                        g.DrawLine(Pens.White,left+2,top+gap,left+2*gap-2,top+gap);
                    }
                    var bounds=Rectangle.FromLTRB(left+4*gap,tab.Top,x.Left-gap,tab.Bottom);
                    if(numbers[i]>0) {
                        // Right-align in the full text area so GDI cannot
                        // truncate a tightly measured number. Only the filename
                        // may be shortened, and it stops before the suffix.
                        string n="("+numbers[i]+")";
                        TextRenderer.DrawText(g,n,Font,bounds,Muted,flags|TextFormatFlags.Right);
                        bounds.Width-=TextRenderer.MeasureText(g,n,Font,bounds.Size,flags).Width+2*gap;
                    }
                    if(bounds.Width>0)TextRenderer.DrawText(g,titles[i],Font,bounds,Ink,flags|TextFormatFlags.EndEllipsis);
                    if(hot==i && hotClose)g.FillEllipse(press,x);
                    int cx=x.Left+x.Width/2, cy=x.Top+x.Height/2, r=Math.Max(3,Height/10);
                    using(var pen=new Pen(hot==i && hotClose?Accent:Muted,Math.Max(1.3f,Height/25f))) {
                        g.DrawLine(pen,cx-r,cy-r,cx+r,cy+r);
                        g.DrawLine(pen,cx-r,cy+r,cx+r,cy-r);
                    }
                }
                g.Restore(state);
                foreach(int dir in new[]{Back,Forward,NewTab}) {
                    if(dir!=NewTab && limit==0)continue;
                    Rectangle box=ButtonArea(dir);
                    int cx=box.Left+Height/2, cy=Height/2, dx=dir==Back?-1:1;
                    if(hot==dir)g.FillEllipse(hover,Rectangle.Inflate(box,-gap,-gap));
                    using(var pen=new Pen(Available(dir)?Ink:Rule,Math.Max(1.5f,Height/20f))) {
                        pen.StartCap=pen.EndCap=LineCap.Round;
                        if(dir==NewTab) {
                            int r=gap*4/3;
                            g.DrawLine(pen,cx-r,cy,cx+r,cy);
                            g.DrawLine(pen,cx,cy-r,cx,cy+r);
                        } else {
                            g.DrawLines(pen,new[]{new Point(cx-dx*gap/2,cy-gap),new Point(cx+dx*gap/2,cy),
                                new Point(cx-dx*gap/2,cy+gap)});
                        }
                    }
                }
            }
        }
        protected override void Dispose(bool disposing) {
            if(disposing)tips.Dispose();
            base.Dispose(disposing);
        }
    }
}
