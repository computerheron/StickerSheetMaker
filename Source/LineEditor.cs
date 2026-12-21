using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace StickerSheet {
    // Keep the project and its thumbnail read-only. Only OK commits Colors.
    internal sealed class LineEditor : Form {
        readonly PrintProject project;
        readonly string[] designs;
        internal string[] Colors {get;private set;}
        readonly List<string[]> undo=new List<string[]>();
        readonly Font heading=new Font("Segoe UI Semibold",11f),strong=new Font("Segoe UI Semibold",9.75f);
        readonly ToolTip tips=new ToolTip{InitialDelay=300,AutoPopDelay=10000,ReshowDelay=100};
        readonly LineList list=new LineList{DrawMode=DrawMode.OwnerDrawFixed,IntegralHeight=false,
            SelectionMode=SelectionMode.MultiExtended,BorderStyle=BorderStyle.FixedSingle,AccessibleName="Cut lines"};
        readonly LineMap map;
        readonly Label status,summary,detail,zoom;
        readonly Button red,blue,ignore,back,reset,focus;
        bool selecting;
        static readonly Color Navy=Color.FromArgb(29,48,72),Muted=Color.FromArgb(75,94,115),
            Red=Color.FromArgb(181,35,48),Blue=Color.FromArgb(24,83,184),Accent=Color.FromArgb(30,96,164);
        const AnchorStyles Wide=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
        const AnchorStyles NE=AnchorStyles.Top|AnchorStyles.Right,SE=AnchorStyles.Bottom|AnchorStyles.Right,
            SW=AnchorStyles.Bottom|AnchorStyles.Left;
        static Color Ink(string value) {return value=="red"?Red:value=="blue"?Blue:Muted;}
        static string Title(string value) {return value=="red"?"Red":value=="blue"?"Blue":"No color";}
        static T Place<T>(Control host,T item,int x,int y,int w,int h,AnchorStyles anchor=AnchorStyles.Left|AnchorStyles.Top) where T:Control {
            item.SetBounds(x,y,w,h);host.Controls.Add(item);item.Anchor=anchor;return item;
        }
        Label Caption(Control host,string text,int x,int y,int w,int h,Font face,Color ink,AnchorStyles anchor=AnchorStyles.Top|AnchorStyles.Left) {
            return Place(host,new Label{Text=text,AutoEllipsis=true,UseMnemonic=false,Font=face,
                TextAlign=ContentAlignment.MiddleLeft,ForeColor=ink},x,y,w,h,anchor);
        }
        Button Command(Control host,string text,int x,int y,int w,Action click,string tip,AnchorStyles anchor) {
            var b=Place(host,new Button{Text=text,UseVisualStyleBackColor=true,AccessibleDescription=tip},x,y,w,34,anchor);
            tips.SetToolTip(b,tip);b.Click+=delegate{click();};return b;
        }
        Button AssignButton(Control area,string color,int x,int width,string hint) {
            var b=Command(area,Title(color),x,509,width,delegate{Assign(color);},hint,SW);
            b.ForeColor=Ink(color);b.Font=strong;
            return b;
        }
        internal LineEditor(PrintProject project,int initialIndex=-1) {
            this.project=project;
            Colors=project.lines.Select(line=>line.color).ToArray();
            designs=project.lines.Select(line=>!project.registration_crosses && line.closed &&
                !line.perimeter && !String.IsNullOrEmpty(line.design)?line.design:null).ToArray();
            bool stickers=designs.Any(id=>id!=null);
            SuspendLayout();
            AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
            Text="Edit cut lines";ShowIcon=ShowInTaskbar=MinimizeBox=false;
            StartPosition=FormStartPosition.CenterParent;
            Font=new Font("Segoe UI",9.5f);ForeColor=Navy;BackColor=Color.FromArgb(240,244,248);
            ClientSize=new Size(1040,660);
            var view=Place(this,new Panel{BackColor=Color.White},14,14,612,584,Wide|AnchorStyles.Bottom);
            var side=Place(this,new Panel{BackColor=Color.White},640,14,386,584,NE|AnchorStyles.Bottom);
            Caption(view,"Preview",14,7,70,32,heading,Navy);
            map=new LineMap(this);
            Command(view,"\u2212",281,6,36,delegate{map.Zoom(.8f);},"Zoom out",NE);
            zoom=Caption(view,"100%",319,6,62,34,strong,Muted,NE);zoom.TextAlign=ContentAlignment.MiddleCenter;
            Command(view,"+",383,6,36,delegate{map.Zoom(1.25f);},"Zoom in",NE);
            Command(view,"Fit",427,6,55,map.Fit,"Fit the sheet and all cut lines.",NE);
            focus=Command(view,"Fit selection",490,6,108,map.FocusSelection,"Zoom to the selected lines.",NE);
            Place(view,map,0,46,612,470,Wide|AnchorStyles.Bottom);
            Caption(view,"Click or drag to select. Scroll to zoom. Right-drag to pan.",
                14,519,584,28,Font,Muted,SW|AnchorStyles.Right);
            tips.SetToolTip(map,stickers?
                "Shift+click or Shift+drag selects every copy of each touched sticker design. Ctrl+Shift adds designs. Ctrl toggles lines. Esc cancels a drag.":
                "Drag across the lines you want. Shift adds to the selection. Ctrl toggles lines. Esc cancels a drag.");
            var image=Place(view,new CheckBox{Text="Show artwork",Enabled=project.Paper!=null},
                14,547,172,28,SW);
            tips.SetToolTip(image,"Show the artwork at its saved page position behind your line assignments.");
            image.CheckedChanged+=delegate{map.ShowImage=image.Checked;map.Invalidate();};
            detail=Caption(view,"",190,547,408,28,Font,Muted,SW|AnchorStyles.Right);
            detail.TextAlign=ContentAlignment.MiddleRight;

            Caption(side,project.studioOnly?"Imported lines":"Sheet lines",14,7,230,32,heading,Navy);
            Command(side,"Autodetect",249,6,123,Detect,
                "Detect inner cuts in red and outer cuts in blue. Use the artwork edge for a missing inner cut.",NE);
            Caption(side,project.studioOnly?"Studio cut lines start red. Ignored lines start blue.\nChoose No color to skip a line when cutting.":
                project.registration_crosses?"Choose the cross in Calibrate. Assign a color to each stroke or choose No color to skip it.":
                "Choose red or blue for each cut. No color skips that line. Changes stay in this tab.",
                14,45,358,47,Font,Muted);
            Place(side,list,14,100,358,366,Wide|AnchorStyles.Bottom);
            list.ModifiedClick=PickRows;
            tips.SetToolTip(list,stickers?
                "Shift+click selects all outlines of that sticker design. Ctrl+Shift+click adds a design. Other lines use Shift for a range. Ctrl+A selects all.":
                "Ctrl+click toggles a line. Shift+click selects a range. Ctrl+Shift+click adds a range. Ctrl+A selects all.");
            list.ItemHeight=2*Font.Height;
            list.DrawItem+=DrawRow;
            for(int i=0;i<Colors.Length;i++) {
                var line=project.lines[i];
                string name=line.perimeter?"Sheet perimeter":line.artwork?"Artwork edge":line.name;
                string prefix=(i+1)+"  ";
                if(name!=null && name.StartsWith(prefix,StringComparison.Ordinal))name=name.Substring(prefix.Length);
                if(String.IsNullOrWhiteSpace(name))name=line.closed?"Closed path":"Open path";
                list.Items.Add(name.Replace('\r',' ').Replace('\n',' '));
            }
            list.SelectedIndexChanged+=delegate{if(!selecting)SelectionChanged();};
            list.DoubleClick+=delegate{map.FocusSelection();};
            status=Caption(side,"",14,472,358,30,strong,Navy,SW);
            red=AssignButton(side,"red",14,107,"Assign the red cut settings (R).");
            blue=AssignButton(side,"blue",129,107,"Assign the blue cut settings (B).");
            ignore=AssignButton(side,"none",244,128,"Ignore the selected lines when cutting (N or Delete).");
            Caption(side,stickers?"Ctrl toggles a line. Shift selects a design.":
                "Ctrl+click toggles. Shift+click selects a range.",14,547,358,28,Font,Muted,SW);
            back=Command(this,"Undo",14,612,84,Undo,"Undo the last change (Ctrl+Z).",SW);
            reset=Command(this,project.studioOnly?"Restore imported":"Restore sheet",106,612,155,Restore,"Restore the colors saved in this project.",SW);
            summary=Caption(this,"",276,612,452,34,Font,Muted,SW|AnchorStyles.Right);
            var apply=Command(this,"Apply changes",742,612,156,delegate{DialogResult=DialogResult.OK;},
                "Use these line assignments in Print and Cut. The original file stays unchanged.",SE);
            apply.Font=strong;apply.BackColor=Accent;apply.ForeColor=Color.White;apply.FlatStyle=FlatStyle.Flat;
            apply.FlatAppearance.BorderSize=0;
            AcceptButton=apply;
            CancelButton=Command(this,"Cancel",906,612,120,delegate{DialogResult=DialogResult.Cancel;},
                "Discard changes made in this window.",SE);
            if(Colors.Length!=0)list.SelectedIndex=initialIndex>=0 && initialIndex<Colors.Length?initialIndex:0;
            UpdateColors();
            Load+=delegate{
                var area=Screen.FromControl(this).WorkingArea;
                var min=new Size(Width*84/100,Height*80/100);
                MinimumSize=new Size(Math.Min(area.Width,min.Width),Math.Min(area.Height,min.Height));
                if(area.Width<min.Width || area.Height<min.Height) {
                    AutoScroll=true;AutoScrollMinSize=new Size(ClientSize.Width*84/100,ClientSize.Height*80/100);
                }
                if(Width>area.Width || Height>area.Height) {
                    Size=new Size(Math.Min(Width,area.Width),Math.Min(Height,area.Height));
                    CenterToScreen();
                }
                list.ItemHeight=2*Font.Height;
                if(list.SelectedIndex>=0)list.TopIndex=Math.Max(0,list.SelectedIndex-3);
            };
            ResumeLayout(true);
        }
        // Keep native extended selection, including Shift+arrows and keyboard
        // focus. A canvas pick must also anchor the next Shift+click in the list.
        sealed class LineList : ListBox {
            internal Action<int,bool,bool> ModifiedClick;
            protected override void WndProc(ref Message m) {
                const int WM_LBUTTONDOWN=0x201,WM_LBUTTONDBLCLK=0x203,MK_SHIFT=4,MK_CONTROL=8;
                if((m.Msg==WM_LBUTTONDOWN || m.Msg==WM_LBUTTONDBLCLK) && ModifiedClick!=null) {
                    // Use the modifier flags captured at the click, including
                    // when focus is moving from the preview to the list.
                    long keys=m.WParam.ToInt64(),xy=m.LParam.ToInt64();
                    if((keys&(MK_SHIFT|MK_CONTROL))!=0) {
                        int row=IndexFromPoint((short)xy,(short)(xy>>16));
                        if(row>=0 && row<Items.Count) {
                            Focus();
                            ModifiedClick(row,(keys&MK_CONTROL)!=0,(keys&MK_SHIFT)!=0);
                            return;
                        }
                    }
                }
                base.WndProc(ref m);
            }
            internal int RangeStart {
                get {
                    const int LB_GETANCHORINDEX=0x019D;
                    var query=Message.Create(Handle,LB_GETANCHORINDEX,IntPtr.Zero,IntPtr.Zero);
                    base.WndProc(ref query);
                    int at=query.Result.ToInt32();
                    return at>=0 && at<Items.Count?at:SelectedIndex;
                }
            }
            internal void AnchorAt(int row,int caretRow=-1) {
                if(row<0 || !IsHandleCreated)return;
                const int LB_SETANCHORINDEX=0x019C, LB_SETCARETINDEX=0x019E;
                var anchor=Message.Create(Handle,LB_SETANCHORINDEX,(IntPtr)row,IntPtr.Zero);
                base.WndProc(ref anchor);
                var caret=Message.Create(Handle,LB_SETCARETINDEX,(IntPtr)(caretRow<0?row:caretRow),(IntPtr)1);
                base.WndProc(ref caret);
            }
        }
        void PickRows(int row,bool ctrl,bool shift) {
            if(!shift){SelectLines(row,true);return;}
            if(PickDesign(row,ctrl))return;
            int anchor=list.RangeStart;
            if(anchor<0)anchor=row;
            var next=ctrl?(bool[])map.Selected.Clone():new bool[Colors.Length];
            for(int i=Math.Min(anchor,row);i<=Math.Max(anchor,row);i++)next[i]=true;
            CommitSelection(next,anchor,row);
        }
        bool PickDesign(int row,bool add) {
            if(row<0 || designs[row]==null)return false;
            var next=new bool[designs.Length];
            for(int i=0;i<next.Length;i++)
                next[i]=designs[i]==designs[row] || (add && map.Selected[i]);
            CommitSelection(next,row);
            return true;
        }
        void DrawRow(object sender,DrawItemEventArgs e) {
            int i=e.Index;
            if(i<0 || i>=Colors.Length)return;
            var g=e.Graphics;var r=e.Bounds;
            bool active=(e.State&DrawItemState.Selected)!=0;
            using(var bg=new SolidBrush(active?Color.FromArgb(222,237,253):Color.White))g.FillRectangle(bg,r);
            int u=Math.Max(1,r.Height/4),badge=10*u;
            int numWidth=(Colors.Length>=1000?7:5)*u;
            var flags=TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis;
            TextRenderer.DrawText(g,(i+1).ToString(),Font,new Rectangle(r.Left+2,r.Top,numWidth,r.Height),
                Muted,flags|TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(g,(string)list.Items[i],Font,new Rectangle(r.Left+numWidth+u,r.Top,Math.Max(1,r.Width-numWidth-badge-u*5),r.Height),
                Navy,flags);
            string value=Colors[i];Color ink=Ink(value);
            using(var pen=new Pen(ink,Math.Max(2,u/3))) {
                if(value=="none")pen.DashStyle=DashStyle.Dash;
                g.DrawLine(pen,r.Right-badge-3*u,r.Top+r.Height/2,r.Right-badge,r.Top+r.Height/2);
            }
            TextRenderer.DrawText(g,Title(value),strong,new Rectangle(r.Right-badge+u,r.Top,badge-u,r.Height),ink,flags);
            if((e.State&DrawItemState.Focus)!=0)e.DrawFocusRectangle();
        }
        void SelectionChanged() {
            Array.Clear(map.Selected,0,Colors.Length);
            foreach(int i in list.SelectedIndices)map.Selected[i]=true;
            int count=list.SelectedIndices.Count;
            red.Enabled=blue.Enabled=ignore.Enabled=focus.Enabled=count!=0;
            status.Text=count==0?"Select lines to change their color":count+(count==1?" line selected":" lines selected");
            detail.Text="";
            if(count==1) {
                int i=list.SelectedIndex;
                var line=project.lines[i];var r=map.Boxes[i];
                detail.Text=String.Format("{0}   \u00b7   {1:0.###} \u00d7 {2:0.###} in",
                    line.artwork?"Artwork edge":line.perimeter?"Perimeter":line.closed?"Closed path":"Open path",
                    r.Width/508,r.Height/508);
            }
            map.Invalidate();
        }
        void SelectLines(int i,bool additive,bool all=false) {
            selecting=true;list.BeginUpdate();
            try {
                if(all) {
                    for(int k=0;k<Colors.Length;k++)list.SetSelected(k,true);
                } else {
                    if(!additive)list.ClearSelected();
                    if(i>=0) {
                        list.SetSelected(i,!additive || !list.GetSelected(i));
                        if(i<list.TopIndex || i>=list.TopIndex+list.ClientSize.Height/list.ItemHeight)
                            list.TopIndex=Math.Max(0,i-2);
                        list.AnchorAt(i);
                    }
                }
            } finally {list.EndUpdate();selecting=false;}
            SelectionChanged();
        }
        void CommitSelection(bool[] included,int anchor,int caret=-1) {
            selecting=true;list.BeginUpdate();
            try {
                for(int i=0;i<included.Length;i++)
                    if(included[i]!=map.Selected[i])list.SetSelected(i,included[i]);
                if(anchor<0)anchor=Array.IndexOf(included,true);
                list.AnchorAt(anchor,caret);
            } finally {list.EndUpdate();selecting=false;}
            SelectionChanged();
        }
        void UpdateColors() {
            int nr=Colors.Count(c=>c=="red"),nb=Colors.Count(c=>c=="blue");
            summary.Text=String.Format("{0} red    \u00b7    {1} blue    \u00b7    {2} ignored",nr,nb,Colors.Length-nr-nb);
            back.Enabled=undo.Count>0;
            reset.Enabled=!Colors.SequenceEqual(project.lines.Select(l=>l.original));
            list.Invalidate();SelectionChanged();
        }
        void Change(string[] next) {
            if(Colors.SequenceEqual(next))return;
            if(undo.Count>=32)undo.RemoveAt(0);
            undo.Add(Colors);Colors=next;UpdateColors();
        }
        void Assign(string value) {
            var next=(string[])Colors.Clone();
            foreach(int index in list.SelectedIndices)next[index]=value;
            Change(next);
        }
        void Undo() {
            if(undo.Count==0)return;
            Colors=undo[undo.Count-1];undo.RemoveAt(undo.Count-1);UpdateColors();
        }
        void Restore(){Change(project.lines.Select(l=>l.original).ToArray());}
        void Detect() {
            string[] next;
            try {
                UseWaitCursor=true;
                next=StudioDetection.Detect(project,Colors);
                if(next==null || next.Length!=Colors.Length || next.Any(x=>x!="red" && x!="blue" && x!="none"))
                    throw new InvalidOperationException("The detected assignments could not be matched to these lines.");
            } catch(Exception ex) {
                UseWaitCursor=false;
                MessageBox.Show(this,"Could not detect cut lines.\n\n"+ex.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning);
                return;
            } finally {UseWaitCursor=false;}
            int changed=next.Where((color,i)=>Colors[i]!=color).Count();
            Change(next);
            status.Text=changed==0?"Autodetect kept the current colors.":
                "Autodetect changed "+changed+(changed==1?" line.":" lines.");
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData) {
            if(map!=null && map.SelectingBox) {
                if(keyData==Keys.Escape)map.CancelBox();
                return true;
            }
            switch(keyData) {
                case Keys.R:Assign("red");return true;
                case Keys.B:Assign("blue");return true;
                case Keys.Delete:case Keys.N:Assign("none");return true;
                case Keys.Control|Keys.A:SelectLines(-1,false,true);return true;
                case Keys.Control|Keys.Z:Undo();return true;
            }
            return base.ProcessCmdKey(ref msg,keyData);
        }
        protected override void Dispose(bool disposing) {
            base.Dispose(disposing);
            if(disposing){tips.Dispose();strong.Dispose();heading.Dispose();}
        }

        // Use the imported cutter coordinates for both hit-testing and display.
        sealed class LineMap : Control {
            readonly LineEditor editor;
            readonly PointF[][] points;
            internal readonly bool[] Selected;
            internal readonly RectangleF[] Boxes;
            readonly RectangleF page,extent;
            internal bool ShowImage;
            float zoom=1,dx,dy;
            bool panning;
            Point last;
            Point start;
            Keys dragKeys;
            bool tracking;
            bool[] pending;
            readonly HashSet<string> hitDesigns=new HashSet<string>();
            int firstInBox;
            Rectangle marquee;
            internal bool SelectingBox {get{return tracking;}}
            float FitScale {get{return Math.Min(Math.Max(1,Width-38)/extent.Width,Math.Max(1,Height-38)/extent.Height);}}
            float ScaleFactor {get{return FitScale*zoom;}}
            float OffsetX {get{return Width*.5f+dx-(extent.Left+extent.Width*.5f)*ScaleFactor;}}
            float OffsetY {get{return Height*.5f+dy-(extent.Top+extent.Height*.5f)*ScaleFactor;}}
            internal LineMap(LineEditor editor) {
                this.editor=editor;
                DoubleBuffered=ResizeRedraw=TabStop=true;
                Cursor=Cursors.Cross;AccessibleName="Select cut lines on the sheet";
                BackColor=Color.FromArgb(222,229,237);
                var p=editor.project;
                page=new RectangleF(0,0,(float)(p.width_in>0?p.width_in:12)*508,(float)(p.height_in>0?p.height_in:12)*508);
                extent=page;
                points=new PointF[p.lines.Length][];
                Selected=new bool[points.Length];Boxes=new RectangleF[points.Length];
                for(int i=0;i<points.Length;i++) {
                    var line=points[i]=p.lines[i].points.Select(q=>new PointF(q[0],q[1])).ToArray();
                    if(line.Length<2)continue;
                    Boxes[i]=RectangleF.FromLTRB(line.Min(q=>q.X),line.Min(q=>q.Y),line.Max(q=>q.X),line.Max(q=>q.Y));
                    extent=RectangleF.Union(extent,Boxes[i]);
                }
            }
            internal void Fit(){zoom=1;dx=dy=0;UpdateView();}
            internal void FocusSelection() {
                RectangleF? area=null;
                for(int i=0;i<Selected.Length;i++)if(Selected[i])area=area.HasValue?RectangleF.Union(area.Value,Boxes[i]):Boxes[i];
                if(!area.HasValue)return;
                var box=area.Value;
                zoom=Math.Min(40,Math.Max(1,.83f*Math.Min(Width/Math.Max(1,box.Width),Height/Math.Max(1,box.Height))/FitScale));
                dx=((extent.Left-box.Left)+(extent.Width-box.Width)*.5f)*ScaleFactor;
                dy=((extent.Top-box.Top)+(extent.Height-box.Height)*.5f)*ScaleFactor;
                UpdateView();
            }
            internal void Zoom(float ratio){ZoomAt(ratio,new Point(Width/2,Height/2));}
            void ZoomAt(float ratio,Point at) {
                float next=Math.Min(40,Math.Max(1,zoom*ratio));
                dx=(dx+Width*.5f-at.X)*next/zoom+at.X-Width*.5f;
                dy=(dy+Height*.5f-at.Y)*next/zoom+at.Y-Height*.5f;
                zoom=next;UpdateView();
            }
            void UpdateView() {
                float mx=Math.Max(0,(extent.Width*ScaleFactor-Width)/2+19),my=Math.Max(0,(extent.Height*ScaleFactor-Height)/2+19);
                dx=Math.Max(-mx,Math.Min(dx,mx));dy=Math.Max(-my,Math.Min(dy,my));
                editor.zoom.Text=Math.Round(100*zoom)+"%";Invalidate();
            }
            protected override void OnResize(EventArgs e){base.OnResize(e);if(tracking)CancelBox();if(editor!=null && editor.zoom!=null)UpdateView();}
            protected override void OnMouseWheel(MouseEventArgs e) {
                if(!tracking)ZoomAt((float)Math.Pow(1.25,e.Delta/120.0),e.Location);
            }
            protected override void OnMouseDown(MouseEventArgs e) {
                Focus();
                if(tracking){if(e.Button==MouseButtons.Right)CancelBox();return;}
                if(panning)return;
                if(e.Button==MouseButtons.Left)BeginBox(e.Location,ModifierKeys);
                if(e.Button==MouseButtons.Right && zoom>1){panning=true;last=e.Location;Capture=true;Cursor=Cursors.SizeAll;}
            }
            protected override void OnMouseMove(MouseEventArgs e) {
                if(tracking){UpdateBox(e.Location);return;}
                if(!panning)return;
                dx+=e.X-last.X;dy+=e.Y-last.Y;last=e.Location;UpdateView();
            }
            protected override void OnMouseUp(MouseEventArgs e) {
                if(e.Button==MouseButtons.Left && tracking) {
                    UpdateBox(e.Location);
                    var next=pending;
                    tracking=false;pending=null;Capture=false;
                    if(next!=null)editor.CommitSelection(next,firstInBox);
                    else {
                        int i=Hit(start);
                        if((dragKeys&Keys.Shift)!=0 && editor.PickDesign(i,(dragKeys&Keys.Control)!=0))return;
                        if((dragKeys&Keys.Shift)!=0 && (dragKeys&Keys.Control)==0 &&
                           (i<0 || Selected[i]))return;
                        editor.SelectLines(i,(dragKeys&(Keys.Control|Keys.Shift))!=0);
                    }
                }
                if(e.Button==MouseButtons.Right && panning){Capture=false;panning=false;Cursor=Cursors.Cross;}
            }
            protected override void OnMouseCaptureChanged(EventArgs e) {
                base.OnMouseCaptureChanged(e);
                if(!Capture){panning=false;Cursor=Cursors.Cross;if(tracking)CancelBox();}
            }
            void BeginBox(Point at,Keys modifiers) {
                start=at;dragKeys=modifiers;tracking=true;pending=null;Capture=true;
            }
            internal void CancelBox() {
                tracking=false;pending=null;Capture=false;
                if(!editor.Disposing && !editor.IsDisposed)editor.SelectionChanged();
            }
            void UpdateBox(Point at) {
                if(pending==null) {
                    var size=SystemInformation.DragSize;
                    if(Math.Abs(at.X-start.X)<Math.Max(3,size.Width) &&
                       Math.Abs(at.Y-start.Y)<Math.Max(3,size.Height))return;
                    pending=new bool[points.Length];
                }
                marquee=Rectangle.FromLTRB(Math.Min(start.X,at.X),Math.Min(start.Y,at.Y),
                    Math.Max(start.X,at.X),Math.Max(start.Y,at.Y));
                float scale=ScaleFactor;
                var box=new RectangleF((marquee.Left-OffsetX)/scale,(marquee.Top-OffsetY)/scale,
                    marquee.Width/scale,marquee.Height/scale);
                box.Inflate(.85f/scale,.85f/scale);
                bool shift=(dragKeys&Keys.Shift)!=0,ctrl=(dragKeys&Keys.Control)!=0;
                hitDesigns.Clear();
                if(shift) {
                    for(int i=0;i<points.Length;i++) {
                        pending[i]=Touches(i,box);
                        if(pending[i] && editor.designs[i]!=null)hitDesigns.Add(editor.designs[i]);
                    }
                }
                bool add=shift && (ctrl || hitDesigns.Count==0);
                int count=0;firstInBox=-1;
                for(int i=0;i<points.Length;i++) {
                    bool hit=shift?pending[i]:Touches(i,box);
                    pending[i]=ctrl && !shift?(Selected[i]^hit):hit || (add && Selected[i]) ||
                        (hitDesigns.Count!=0 && hitDesigns.Contains(editor.designs[i]));
                    if(pending[i]) {
                        count++;
                        if(hit && firstInBox<0)firstInBox=i;
                    }
                }
                // Preview on the canvas during dragging. Update native list
                // selection only once, on release, even for very large sheets.
                editor.status.Text=count+(count==1?" line selected":" lines selected");
                editor.detail.Text="Release to select. Esc cancels.";
                Invalidate();
            }
            bool Touches(int i,RectangleF r) {
                var b=Boxes[i];
                if(b.Left>r.Right || b.Right<r.Left || b.Top>r.Bottom || b.Bottom<r.Top)return false;
                if(r.Contains(b))return true;
                var path=points[i];
                // A segment and an axis-aligned rectangle can be separated
                // only in X, Y or along the segment's normal. Test all three.
                double halfW=r.Width*.5,halfH=r.Height*.5,cx=r.X+halfW,cy=r.Y+halfH;
                for(int k=1;k<path.Length;k++) {
                    var a=path[k-1];var z=path[k];
                    if((a.X<r.Left && z.X<r.Left) || (a.X>r.Right && z.X>r.Right) ||
                       (a.Y<r.Top && z.Y<r.Top) || (a.Y>r.Bottom && z.Y>r.Bottom))continue;
                    double vx=z.X-a.X,vy=z.Y-a.Y;
                    if(Math.Abs((a.X-cx)*vy-(a.Y-cy)*vx)<=halfW*Math.Abs(vy)+halfH*Math.Abs(vx))
                        return true;
                }
                return false;
            }
            int Hit(Point p) {
                float scale=ScaleFactor;
                float x=(p.X-OffsetX)/scale,y=(p.Y-OffsetY)/scale,radius=8/scale;
                double best=radius*radius;
                int pick=-1;
                for(int i=0;i<points.Length;i++) {
                    var box=Boxes[i];box.Inflate(radius,radius);
                    if(!box.Contains(x,y))continue;
                    var path=points[i];
                    for(int j=1;j<path.Length;j++) {
                        var a=path[j-1];var b=path[j];
                        double vx=b.X-a.X,vy=b.Y-a.Y,u=x-a.X,v=y-a.Y,len=vx*vx+vy*vy;
                        double t=len==0?0:Math.Max(0,Math.Min(1,(u*vx+v*vy)/len));
                        u-=t*vx;v-=t*vy;
                        double d=u*u+v*v;
                        if(d<best){best=d;pick=i;}
                    }
                }
                return pick;
            }
            protected override void OnPaint(PaintEventArgs e) {
                var g=e.Graphics;
                float scale=ScaleFactor;
                var state=g.Save();
                var highlighted=pending??Selected;
                g.TranslateTransform(OffsetX,OffsetY);g.ScaleTransform(scale,scale);
                g.FillRectangle(Brushes.White,page);
                if(ShowImage && editor.project.Paper!=null) {
                    g.DrawImage(editor.project.Paper,page);
                    using(var pale=new SolidBrush(Color.FromArgb(193,255,255,255)))g.FillRectangle(pale,page);
                }
                g.SmoothingMode=SmoothingMode.AntiAlias;
                editor.project.DrawMarks(g,page);
                using(var outline=new Pen(Color.FromArgb(190,204,221),1/scale))
                    g.DrawRectangle(outline,0,0,page.Width,page.Height);
                using(var red=new Pen(Red,1.65f/scale))
                using(var blue=new Pen(Blue,1.65f/scale))
                using(var gray=new Pen(Color.FromArgb(111,126,143),1.5f/scale))
                using(var halo=new Pen(Color.FromArgb(212,255,199,67),7/scale)) {
                    red.LineJoin=blue.LineJoin=gray.LineJoin=halo.LineJoin=LineJoin.Round;
                    gray.DashStyle=DashStyle.Dash;
                    // A highlight must leave adjacent lines visible at sheet scale.
                    for(int i=0;i<points.Length;i++)if(highlighted[i] && points[i].Length>=2)g.DrawLines(halo,points[i]);
                    for(int pass=0;pass<2;pass++)for(int i=0;i<points.Length;i++) {
                        if(highlighted[i]!=(pass==1) || points[i].Length<2)continue;
                        string c=editor.Colors[i];
                        g.DrawLines(c=="red"?red:c=="blue"?blue:gray,points[i]);
                    }
                }
                g.Restore(state);
                if(pending!=null) {
                    using(var fill=new SolidBrush(Color.FromArgb(35,36,121,207)))g.FillRectangle(fill,marquee);
                    using(var edge=new Pen(Accent,1.5f))g.DrawRectangle(edge,marquee);
                }
            }
        }
    }
}
