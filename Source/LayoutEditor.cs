using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.IO;

namespace StickerSheet {
    internal sealed partial class LayoutEditor : UserControl {
        sealed class Canvas : Control {
            internal Canvas() {
                SetStyle(ControlStyles.Selectable|ControlStyles.ResizeRedraw|ControlStyles.OptimizedDoubleBuffer|
                    ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint,true);
                BackColor=Color.FromArgb(216,226,238);TabStop=true;Cursor=Cursors.Cross;
                AccessibleName="Editable sheet";
            }
        }
        readonly Canvas paper=new Canvas();
        readonly Panel rail=new Panel(),rear=new Panel(),front=new Panel();
        readonly Label selectedCount=new Label(),fileName=new Label(),frontInfo=new Label(),zoomLabel=new Label();
        readonly CheckBox dot=new CheckBox(),tile=new CheckBox(),backCut=new CheckBox();
        readonly TrackBar logoSize=new TrackBar {Minimum=5,Maximum=300,Value=100,LargeChange=10,
            SmallChange=1,TickStyle=TickStyle.None,AutoSize=false,AccessibleName="Logo size in percent"};
        readonly Label sizeReadout=new Label(),rearHelp=new Label();
        bool sizing;
        readonly NumericUpDown tileAngle=new NumericUpDown(),angle=new NumericUpDown(),rotation=new NumericUpDown(),
            force=new NumericUpDown(),speed=new NumericUpDown(),passes=new NumericUpDown();
        readonly ToolTip tips=new ToolTip{AutoPopDelay=10000,InitialDelay=340};
        readonly HashSet<int> selected=new HashSet<int>();
        readonly Func<Task<SheetScene>> load;
        readonly Func<SheetScene,Task> commit;
        readonly string outputStem;
        readonly CancellationToken token;
        readonly decimal nudge,step;
        readonly Font bold=new Font("Segoe UI Semibold",9.5f);
        readonly Color accent=Color.FromArgb(23,77,171);
        readonly Button undo,redo,remove;
        SheetScene scene;
        Bitmap image;
        bool back,binding,truncatedHistory;
        string note;
        internal bool Busy {get;private set;}
        internal bool Dirty {get{return truncatedHistory || past.Count!=0;}}
        internal event Action Changed;
        internal string Hint {
            get {
                if(!String.IsNullOrEmpty(note))return note;
                if(scene==null)return "Preparing the sheet.";
                if(scene.Count==0)return "No stickers remain. Apply clears this sheet and keeps your files. Ctrl+Z restores the deletion.";
                string common="Ctrl+click toggles copies. Shift+click selects a design. Delete removes selected "+
                    (back?(CutSelection?"cut pairs.":"logos."):"stickers.");
                if(back && scene.DotOnSticker)return "The rear alignment dot touches a sticker. You can turn off Rear alignment dot for this side.\n"+common;
                string profile=back && scene.Plan.Cut?String.Format("Force {0}   Speed {1}   Passes {2}.  ",
                    scene.Plan.Force,scene.Plan.Speed,scene.Plan.Passes):"";
                return common+"\n"+(back?profile+"Red guides never print. Flip "+
                    (scene.Plan.FlipY?"top to bottom.":"left to right."):
                    "Drag to move or use the round handle to rotate. Arrow keys nudge. Apply checks spacing.");
            }
        }
        void Notify(){var handler=Changed;if(handler!=null)handler();}
        T At<T>(Control parent,T c,string text,int x,int y,int w,int h,string tip=null) where T:Control {
            c.Text=text;c.SetBounds(x,y,w,h);parent.Controls.Add(c);
            if(tip!=null){tips.SetToolTip(c,tip);c.AccessibleDescription=tip;}
            return c;
        }
        Label LabelAt(Control panel,string text,int x,int y,int w) {
            return At(panel,new Label {TextAlign=ContentAlignment.MiddleLeft},text,x,y,w,26);
        }
        Button ButtonAt(Control panel,string text,int x,int y,int w,Action act,string tip=null) {
            var b=At(panel,new Button {UseVisualStyleBackColor=true},text,x,y,w,30,tip);
            b.Click+=delegate{if(!Busy && scene!=null){act();if(!Busy && !IsDisposed)paper.Focus();}};return b;
        }
        void Number(Control panel,NumericUpDown n,string name,int x,int y,int width,
            decimal min,decimal max,decimal increment,int places,Action<decimal> change) {
            n.Minimum=min;n.Maximum=max;n.DecimalPlaces=places;n.Increment=increment;n.AccessibleName=name;
            n.TextAlign=HorizontalAlignment.Right;At(panel,n,n.Text,x,y,width,26);
            n.ValueChanged+=delegate{if(!binding && scene!=null && !Busy)change(n.Value);};
        }
        internal LayoutEditor(Func<Task<SheetScene>> open,Func<SheetScene,Task> apply,
                CancellationToken cancellation,MakerSettings prefs,string stem) {
            load=open;commit=apply;token=cancellation;outputStem=stem;nudge=prefs.Nudge;step=prefs.ResizeStep;
            SuspendLayout();AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
            Font=new Font("Segoe UI",9.25f);ForeColor=Color.FromArgb(32,49,69);Size=new Size(980,620);
            rail.BackColor=Color.White;rail.Width=296;rail.Dock=DockStyle.Right;rail.AutoScroll=true;
            paper.Dock=DockStyle.Fill;Controls.Add(paper);Controls.Add(rail);
            At(rail,selectedCount,"Selection",14,9,142,29).Font=bold;
            ButtonAt(rail,"All",159,8,54,SelectAll,"Select all copies (Ctrl+A).");
            ButtonAt(rail,"None",219,8,61,ClearSelection,"Clear the selection. Logo controls will apply to all copies.");
            var z=new Panel();At(rail,z,"",14,46,266,31);
            ButtonAt(z,"\u2212",0,0,32,()=>Zoom(.8f,Midpoint()),"Zoom out");
            At(z,zoomLabel,"100%",34,2,58,26).TextAlign=ContentAlignment.MiddleCenter;
            ButtonAt(z,"+",94,0,32,()=>Zoom(1.25f,Midpoint()),"Zoom in");
            ButtonAt(z,"Fit",132,0,48,FitView,"Fit the sheet. Use the mouse wheel to zoom and middle-drag to pan.");
            undo=ButtonAt(z,"\u21b6",188,0,36,()=>History(false),"Undo (Ctrl+Z)");
            redo=ButtonAt(z,"\u21b7",230,0,36,()=>History(true),"Redo (Ctrl+Y)");
            undo.AccessibleName="Undo";redo.AccessibleName="Redo";
            At(rail,front,"",14,87,266,298);At(rail,rear,"",14,87,266,404);
            At(front,frontInfo,"Select a sticker to move or rotate it.",0,0,265,45).AutoEllipsis=true;
            LabelAt(front,"Sticker angle",0,51,110).Font=bold;
            Number(front,angle,"Sticker angle in degrees",124,53,106,-360,360,1,1,SetFrontAngle);
            LabelAt(front,"\u00b0",236,49,20);
            ButtonAt(front,"\u221290\u00b0",0,88,60,()=>Turn(-90));
            ButtonAt(front,"\u221215\u00b0",67,88,60,()=>Turn(-15));
            ButtonAt(front,"+15\u00b0",134,88,60,()=>Turn(15));
            ButtonAt(front,"+90\u00b0",201,88,63,()=>Turn(90));
            ButtonAt(front,"Restore original positions",0,130,264,RestoreFront,"Restore selected copies or all positions if nothing is selected.");
            At(front,new Label(),"Drag the round handle to rotate the group. Right-drag turns each sticker around its own center.\n\nUse the mouse wheel to zoom and middle-drag to pan.",0,177,262,119);
            At(rear,fileName,"No logo",0,0,266,23).AutoEllipsis=true;
            ButtonAt(rear,"Replace logo\u2026",0,25,154,Pick,"Replace selected logos, or all when nothing is selected.").ForeColor=accent;
            remove=ButtonAt(rear,"Clear logo",160,25,105,()=>ApplyLogo(null));
            LabelAt(rear,"Logo size",0,63,90).Font=bold;
            At(rear,sizeReadout,"100%",91,63,85,26).TextAlign=ContentAlignment.MiddleRight;
            ButtonAt(rear,"\u2212",190,61,35,()=>SizeLogo(-1),"Shrink the selected logos or all logos.").AccessibleName="Smaller logos";
            ButtonAt(rear,"+",230,61,35,()=>SizeLogo(1),"Enlarge the selected logos or all logos, including beyond the edge.").AccessibleName="Larger logos";
            At(rear,logoSize,"",0,94,265,26,"100% uses the initial fit. Turning and moving keep the same size. Click the percentage to reset.");
            sizeReadout.Cursor=Cursors.Hand;
            tips.SetToolTip(sizeReadout,"Click to return to 100%.");
            sizeReadout.Click+=delegate{SetLogoSize(100);paper.Focus();};
            logoSize.ValueChanged+=delegate{SetLogoSize(logoSize.Value);};
            logoSize.MouseCaptureChanged+=delegate{if(!logoSize.Capture)FinishSizing();};
            logoSize.MouseUp+=delegate{FinishSizing();};
            logoSize.DoubleClick+=delegate{SetLogoSize(100);};
            At(rear,tile,"Tiling",0,123,106,27,"Repeat the logo over the sticker. Reduce Logo size for more repeats.").Font=bold;
            tile.ForeColor=Color.FromArgb(0,119,91);
            tile.Click+=delegate{movingLines=false;Alter(b=>b.Tile=tile.Checked,true);};
            LabelAt(rear,"Angle",111,123,52);
            Number(rear,tileAngle,"Tiling angle in degrees",165,124,79,-360,360,1,1,value=>{
                movingLines=false;Alter(b=>b.TileAngle=(double)value,true);});
            tips.SetToolTip(tileAngle,"Turn the repeating artwork independently of the single logo and cut lines.");
            LabelAt(rear,"\u00b0",248,121,14);
            At(rear,backCut,"Back cut",0,155,106,27,"Add registration marks and two blue cut lines to each sticker.").Font=bold;
            backCut.ForeColor=accent;backCut.Click+=delegate{movingLines=backCut.Checked;Edit(()=>scene.Plan.Cut=backCut.Checked);};
            LabelAt(rear,"Angle",111,155,52);
            Number(rear,rotation,"Back cut rotation in degrees",165,156,79,-360,360,1,1,value=>{
                movingLines=true;Alter(b=>b.Rotation=(double)value,true);});
            LabelAt(rear,"\u00b0",248,153,14);
            string[] labels={"Force","Speed","Passes"};
            var profile=new[]{force,speed,passes};
            for(int i=0;i<3;i++) {
                int k=i;
                LabelAt(rear,labels[i],i*90,183,80);
                Number(rear,profile[i],"Back cut "+labels[i],i*90,210,83,1,new[]{40,30,10}[i],1,0,
                    v=>Edit(()=>{if(k==0)scene.Plan.Force=(int)v;else if(k==1)scene.Plan.Speed=(int)v;else scene.Plan.Passes=(int)v;},false));
            }
            At(rear,dot,"Rear alignment dot",0,240,262,27,"Print the alignment dot on this side independently of the front.");
            dot.Click+=delegate{Edit(()=>scene.Plan.Dot=dot.Checked);};
            ButtonAt(rear,"Recenter logos",0,276,130,()=>{movingLines=false;Alter(b=>b.LogoOffset=PointF.Empty,false);});
            ButtonAt(rear,"Reset lines",136,276,129,ResetLines,"Restore deleted cut pairs and reset their positions and angles. With no selection, restore all pairs.");
            ButtonAt(rear,"Regenerate",0,313,130,Regenerate,"Rebuild the back from current sticker positions, check alignment and keep your edits.");
            ButtonAt(rear,"Export rear\u2026",136,313,129,Export,"Save the rear as a full-size PDF or Silhouette Studio project.").ForeColor=accent;
            At(rear,rearHelp,"",0,348,265,55);
            paper.Paint+=PaintPage;paper.MouseDown+=StartDrag;paper.MouseMove+=WhileDrag;paper.MouseUp+=EndDrag;
            paper.MouseWheel+=delegate(object sender,MouseEventArgs e){Zoom(e.Delta>0?1.2f:1/1.2f,e.Location);};
            paper.MouseCaptureChanged+=delegate{if(!paper.Capture && dragging!=Drag.None)FinishDrag();};
            paper.Resize+=delegate{ClampPan();};
            ResumeLayout(true);
        }
        protected override void Dispose(bool disposing) {
            if(disposing){tips.Dispose();if(image!=null)image.Dispose();if(scene!=null)scene.Dispose();bold.Dispose();}
            base.Dispose(disposing);
        }
        internal async Task ShowSide(bool showBack) {
            if(scene==null)scene=await load();
            if(IsDisposed)return;
            back=showBack;note=null;
            front.Visible=!back;rear.Visible=back;
            UpdateControls();Redraw();paper.Focus();
        }
        internal async Task ApplyLayout() {
            if(scene==null || !Dirty)return;
            await commit(scene);
            past.Clear();future.Clear();truncatedHistory=false;Notify();
        }
        IEnumerable<int> Targets() {
            return selected.Count==0?Enumerable.Range(0,scene.Count):selected.OrderBy(i=>i);
        }
        void UpdateControls() {
            if(scene==null)return;
            binding=true;
            try {
                selectedCount.ForeColor=ForeColor;
                selectedCount.Text=selected.Count==0?scene.Count+" stickers":selected.Count+" selected";
                undo.Enabled=past.Count!=0;redo.Enabled=future.Count!=0;
                front.Enabled=rear.Enabled=scene.Count>0;
                if(scene.Count==0) {
                    frontInfo.Text=fileName.Text="Empty sheet";
                    rearHelp.Text="Undo to restore the stickers.";
                    return;
                }
                var indices=Targets().ToArray();int first=indices[0];
                var p=scene.Plan;
                if(back) {
                    var list=indices.Select(i=>p.Copies[i]).ToArray();var b=list[0];
                    fileName.Text=list.Any(c=>c.Logo!=b.Logo)?"Multiple logos":b.Logo==null?"No logo selected":b.Logo.Name;
                    int logos=list.Count(c=>c.Logo!=null);
                    tips.SetToolTip(fileName,fileName.Text);remove.Enabled=logos>0;
                    tileAngle.Value=(decimal)Math.Round(b.TileAngle,1);
                    tileAngle.Enabled=list.Any(c=>c.Tile);
                    tileAngle.BackColor=list.Any(c=>c.TileAngle!=b.TileAngle)?Color.LemonChiffon:Color.White;
                    rotation.Value=(decimal)Math.Round(b.Rotation,1);
                    logoSize.Value=(int)Math.Round(b.LogoScale*100);
                    bool varied=list.Any(c=>c.LogoScale!=b.LogoScale);
                    sizeReadout.Text=varied?"Mixed":(b.LogoScale*100).ToString("0.##")+"%";
                    sizeReadout.ForeColor=varied || logoSize.Value>100 || b.Clearance<0?Color.SaddleBrown:accent;
                    int pairs=p.Cut?list.Count(c=>!c.OmitCut):0;
                    if(!p.Cut)movingLines=false;
                    else if(logos==0)movingLines=true;
                    if(selected.Count>0) {
                        selectedCount.ForeColor=SelectionColor;
                        if(CutSelection)selectedCount.Text=pairs+(pairs==1?" cut pair":" cut pairs");
                        else if(logos==0)selectedCount.Text=selected.Count+" blank";
                        else if(logos<selected.Count)selectedCount.Text=logos+" / "+selected.Count+" logos";
                        else selectedCount.Text=logos+(logos==1?" logo":" logos");
                    }
                    rearHelp.Text=p.Cut && pairs==0?"Cuts removed. Use Reset lines to restore them.":
                        logos==0 && !p.Cut?
                        (selected.Count==0?"All copies are blank. ":"Blank selection. ")+"Choose Replace logo to add artwork.":
                        (list.Any(c=>c.Logo!=null && (c.Clearance<0 || (!c.Tile && c.LogoScale>1)))?
                        "Check bleed. ":"")+
                        (selected.Count==0?"All copies. ":CutSelection?"Cut lines selected. ":
                            logos<selected.Count?(selected.Count-logos)+" blank. ":"Logos selected. ")+
                        (p.Cut?"Drag a logo or blue cut. Arrows nudge.":"Drag a logo. Arrows nudge.");
                    tile.CheckState=list.Any(c=>c.Tile!=b.Tile)?CheckState.Indeterminate:b.Tile?CheckState.Checked:CheckState.Unchecked;
                    dot.Checked=p.Dot;backCut.Checked=p.Cut;
                    force.Value=p.Force;speed.Value=p.Speed;passes.Value=p.Passes;
                    force.Enabled=speed.Enabled=passes.Enabled=p.Cut;
                    rotation.Enabled=pairs>0;
                    rotation.BackColor=list.Any(c=>c.Rotation!=b.Rotation)?Color.LemonChiffon:Color.White;
                } else {
                    angle.Enabled=selected.Count!=0;
                    angle.Value=(decimal)Math.Round(scene.Poses[first][1]%360,1);
                    frontInfo.Text=selected.Count==0?"Select a sticker to move or rotate it.":selected.Count==1?
                        Path.GetFileName(scene.Sources[first]):selected.Count+" copies selected";
                }
            } finally{binding=false;}
        }
        void StateChanged(bool redraw) {
            if(redraw && scene!=null)scene.InvalidateGuides();
            UpdateControls();Notify();
            if(redraw)Redraw();else paper.Invalidate();
        }
        void SetBusy(bool value,string text) {
            Busy=value;paper.Enabled=rail.Enabled=!value;note=text;Notify();
        }
        async void Pick() {
            var path=RearFiles.Choose(this);if(path==null)return;
            SetBusy(true,"Reading the logo.");
            try {
                var logo=await Task.Run(()=>RearFiles.Load(path,token),token);
                if(!IsDisposed){ApplyLogo(logo);paper.Focus();}
            } catch(Exception e){note=e.Message;}
            finally{if(!IsDisposed)SetBusy(false,note);}
        }
        void ApplyLogo(BackLogo logo){movingLines=false;Alter(b=>{b.Logo=logo;b.LogoOffset=PointF.Empty;},false);}
        void ResetLines() {
            movingLines=scene.Plan.Cut;
            Alter(b=>{b.OmitCut=false;b.CutOffset=PointF.Empty;b.Rotation=0;},true);
        }
        void Regenerate() {
            try {
                note=scene.Regenerate();
                Redraw();
            } catch(Exception e) {note="Check the rear layout. "+e.GetBaseException().Message;}
            UpdateControls();Notify();
        }
        async void Export() {
            using(var picker=new SaveFileDialog{Filter="PDF print sheet (*.pdf)|*.pdf|Silhouette Studio (*.studio3)|*.studio3",
                FileName=outputStem+"_rear",AddExtension=true,OverwritePrompt=true,Title="Export rear sheet"}) {
                if(picker.ShowDialog(this)!=DialogResult.OK)return;
                string path=picker.FileName;bool overwrite=File.Exists(path);
                SetBusy(true,"Checking the sheet and saving the rear.");
                string result;
                try {
                    var draft=new SheetScene(scene.Result,scene.Plan);
                    using(draft) {
                        new Snapshot(this).Restore(draft);
                        await Task.Run(delegate {
                            if(draft.Moved) {
                                Job job=draft.ManualJob(draft.Job);job.shapes=false;
                                Engine.Run(job,job.Key(),token,delegate{},false,"layout");
                            }
                            RearFiles.Export(draft,path,null,overwrite,token);
                        },token);
                    }
                    result="Saved "+path;
                } catch(Exception ex){result="Export failed. "+ex.Message;}
                if(!IsDisposed)SetBusy(false,result);
            }
        }
        sealed class Snapshot {
            internal double[][] Poses;
            internal BackPlan Plan;
            readonly double[][] initial;
            readonly string[] sources;
            internal readonly int[] Selection;
            internal readonly bool Lines;
            internal Snapshot(LayoutEditor editor) {
                var s=editor.scene;
                Poses=SheetScene.CloneRows(s.Poses);Plan=s.Plan.Copy();
                // Initial and Sources are never mutated in place.
                initial=s.Initial;sources=s.Sources;
                Selection=editor.selected.ToArray();Lines=editor.movingLines;
            }
            internal void Restore(SheetScene s) {
                s.Poses=Poses;s.Plan=Plan;s.Initial=initial;s.Sources=sources;
                s.InvalidateGuides();
            }
        }
        readonly List<Snapshot> past=new List<Snapshot>(),future=new List<Snapshot>();
        void SaveStep() {
            past.Add(new Snapshot(this));future.Clear();note=null;
            if(past.Count>40){past.RemoveAt(0);truncatedHistory=true;}
        }
        void History(bool forward) {
            var from=forward?future:past;var to=forward?past:future;
            if(from.Count==0)return;
            to.Add(new Snapshot(this));
            var snapshot=from[from.Count-1];
            snapshot.Restore(scene);from.RemoveAt(from.Count-1);
            selected.Clear();selected.UnionWith(snapshot.Selection);movingLines=snapshot.Lines;
            note=null;StateChanged(true);
        }
        void Edit(Action change,bool draw=true) {
            if(scene==null || binding)return;
            SaveStep();change();StateChanged(draw);
        }
        void Alter(Action<BackCopy> change,bool useDefault) {
            Edit(delegate{
                if(selected.Count==0 && useDefault)change(scene.Plan.Default);
                foreach(int i in Targets())change(scene.Plan.Copies[i]);
            });
        }
        void SizeLogo(int direction) {
            var changes=Targets().Select(i=>new {Item=scene.Plan.Copies[i],Size=scene.StepLogoSize(i,step*direction)})
                .Where(c=>c.Size!=c.Item.LogoScale).ToArray();
            if(changes.Length==0)return;
            movingLines=false;
            Edit(delegate{foreach(var change in changes)change.Item.LogoScale=change.Size;});
        }
        void SetLogoSize(int percent) {
            if(binding || scene==null || Busy || !back)return;
            decimal value=percent/100m;
            if(!Targets().Any(i=>scene.Plan.Copies[i].LogoScale!=value))return;
            if(!sizing)SaveStep();
            sizing=logoSize.Capture;
            movingLines=false;
            if(selected.Count==0)scene.Plan.Default.LogoScale=value;
            foreach(int i in Targets())scene.Plan.Copies[i].LogoScale=value;
            StateChanged(true);
        }
        void FinishSizing() {
            if(!sizing)return;
            sizing=false;
            if(!IsDisposed && !Disposing)paper.Invalidate();
        }
        void SetFrontAngle(decimal value) {
            if(selected.Count==0)return;
            Edit(delegate{foreach(int i in selected)scene.SetAngle(i,(double)value);});
        }
        void Turn(double degrees) {
            if(selected.Count==0)return;
            Edit(delegate{foreach(int i in selected)scene.SetAngle(i,scene.Poses[i][1]+degrees);});
        }
        void RestoreFront() {
            Edit(delegate{foreach(int i in Targets())scene.Poses[i]=(double[])scene.Initial[i].Clone();});
        }
        void SelectAll(){selected.UnionWith(Enumerable.Range(0,scene.Count));note=null;StateChanged(false);}
        void ClearSelection(){selected.Clear();note=null;StateChanged(false);}
        void DeleteSelection() {
            if(selected.Count==0)return; // Other controls treat no selection as all.
            bool cuts=CutSelection;
            if(back && !selected.Any(i=>cuts?!scene.Plan.Copies[i].OmitCut:scene.Plan.Copies[i].Logo!=null))return;
            Edit(delegate{
                if(!back)scene.RemoveCopies(selected);
                else foreach(int i in selected) {
                    var copy=scene.Plan.Copies[i];
                    if(cuts)copy.OmitCut=true;
                    else if(copy.Logo!=null){copy.Logo=null;copy.LogoOffset=PointF.Empty;}
                }
                // A held key must not delete the next item or the other layer.
                selected.Clear();knobVisible=false;
            });
        }
        void SelectCopies(IEnumerable<int> hits,Keys mods,bool toggle) {
            var list=new HashSet<int>(hits);
            if((mods&Keys.Shift)!=0) {
                var designs=new HashSet<int>(list.Select(scene.Design));
                list.UnionWith(Enumerable.Range(0,scene.Count).Where(i=>designs.Contains(scene.Design(i))));
                toggle=false;
            }
            if((mods&Keys.Control)==0){selected.Clear();toggle=false;}
            if(toggle)selected.SymmetricExceptWith(list);else selected.UnionWith(list);
            note=null;StateChanged(false);
        }
        void Nudge(PointF d) {
            if(selected.Count==0)return;
            Edit(delegate{
                foreach(int i in selected) {
                    if(back)scene.MoveRear(i,d,movingLines && scene.Plan.Cut);
                    else scene.Move(i,d);
                }
            });
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key) {
            if(scene!=null && !Busy && dragging==Drag.None) {
                if(key==Keys.Delete && !sizing && !angle.ContainsFocus && !tileAngle.ContainsFocus &&
                    !rotation.ContainsFocus && !force.ContainsFocus && !speed.ContainsFocus && !passes.ContainsFocus) {
                    DeleteSelection();return true;
                }
                if(key==(Keys.Control|Keys.Z)){History(false);return true;}
                if(key==(Keys.Control|Keys.Y)){History(true);return true;}
                if(key==(Keys.Control|Keys.A) && !rail.ContainsFocus){SelectAll();return true;}
                if(!rail.ContainsFocus && selected.Count!=0 && (key&~(Keys.KeyCode|Keys.Shift))==0) {
                    float stepIn=(float)nudge*((key&Keys.Shift)!=0?10:1);
                    switch(key&Keys.KeyCode) {
                        case Keys.Left:Nudge(new PointF(-stepIn,0));return true;
                        case Keys.Right:Nudge(new PointF(stepIn,0));return true;
                        case Keys.Up:Nudge(new PointF(0,-stepIn));return true;
                        case Keys.Down:Nudge(new PointF(0,stepIn));return true;
                    }
                }
            }
            return base.ProcessCmdKey(ref msg,key);
        }

        // Zoom and pan are view state only. A redraw is requested only while
        // this view is actually painted. Sheet editing never rasterizes a back.
        double zoom=1;
        PointF pan;
        bool stale=true;
        Point Midpoint(){return new Point(paper.Width/2,paper.Height/2);}
        float ScaleInches {
            get{return (float)(zoom*Math.Max(1,Math.Min((paper.Width-32)/scene.W,(paper.Height-32)/scene.H)));}
        }
        RectangleF Box {
            get {
                float w=(float)scene.W*ScaleInches,h=(float)scene.H*ScaleInches;
                return new RectangleF((paper.Width-w)/2+pan.X,(paper.Height-h)/2+pan.Y,w,h);
            }
        }
        PointF Page(PointF p){var r=Box;return SheetScene.Pt((p.X-r.Left)/ScaleInches,(p.Y-r.Top)/ScaleInches);}
        PointF Pixel(PointF p){var r=Box;return SheetScene.Pt(r.X+p.X*ScaleInches,r.Y+p.Y*ScaleInches);}
        void Redraw(){stale=true;paper.Invalidate();}
        void FitView(){zoom=1;pan=PointF.Empty;zoomLabel.Text="100%";Redraw();}
        void ClampPan() {
            if(scene==null)return;
            float w=Math.Max(0,(Box.Width-paper.Width)/2+18),h=Math.Max(0,(Box.Height-paper.Height)/2+18);
            pan.X=Math.Max(-w,Math.Min(w,pan.X));pan.Y=Math.Max(-h,Math.Min(h,pan.Y));
            paper.Invalidate();
        }
        void Zoom(float factor,Point anchor) {
            if(scene==null || dragging!=Drag.None)return;
            PointF at=Page(anchor);zoom=Math.Min(8,Math.Max(1,zoom*factor));
            pan=SheetScene.Add(pan,SheetScene.Sub(anchor,Pixel(at)));
            if(zoom<=1)pan=PointF.Empty;
            zoomLabel.Text=Math.Round(zoom*100)+"%";ClampPan();Redraw();
        }
        static RectangleF Between(PointF a,PointF b) {
            return RectangleF.FromLTRB(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Max(a.X,b.X),Math.Max(a.Y,b.Y));
        }
        internal bool StretchPreview {get;set;}
        void PaintPage(object sender,PaintEventArgs e) {
            if(scene==null || IsDisposed || paper.Width<8 || paper.Height<8)return;
            var g=e.Graphics;
            try {
                // Use a lighter raster while turning, moving or sizing. Mouse-up
                // invalidates the canvas and restores the full-resolution frame.
                bool interactive=sizing || ((dragging==Drag.Move || dragging==Drag.Rotate) && stepped);
                int dpi=interactive?Math.Min(96,Math.Max(56,(int)ScaleInches)):
                    Math.Min(230,Math.Max(96,(int)(ScaleInches*1.35)));
                // Reuse the current render during an interactive resize. An
                // actual edit still redraws immediately, even during resizing.
                if(stale || image==null || (!StretchPreview && image.Width!=(int)Math.Round(dpi*scene.W))) {
                    var next=scene.Preview(back,dpi,token);
                    if(image!=null)image.Dispose();image=next;stale=false;
                }
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.InterpolationMode=StretchPreview || interactive?InterpolationMode.NearestNeighbor:
                    InterpolationMode.HighQualityBicubic;
                var r=Box;
                using(var shadow=new SolidBrush(Color.FromArgb(45,37,56,80)))g.FillRectangle(shadow,r.Left+3,r.Top+4,r.Width,r.Height);
                g.DrawImage(image,r);
                knobVisible=false;
                if(selected.Count==0 && dragging!=Drag.Marquee)return;
                var color=SelectionColor;
                float unit=KnobRadius/11f,scale=ScaleInches;
                using(var outline=new Pen(color,(CutSelection?3:2)*unit))
                using(var halo=new Pen(Color.White,outline.Width+2.5f*unit))
                using(var fill=new SolidBrush(Color.FromArgb(32,color)))
                using(var ink=new SolidBrush(color)) {
                    outline.LineJoin=halo.LineJoin=LineJoin.Round;
                    // Measure while painting so selected cut pairs only need
                    // one geometry query for both the overlay and its handle.
                    var bounds=SelectionBounds((path,empty)=>{
                        for(int k=0;k<path.Length;k++)
                            path[k]=new PointF(r.Left+path[k].X*scale,r.Top+path[k].Y*scale);
                        if(CutSelection && !empty) {
                            for(int k=0;k<4;k+=2) {
                                g.DrawLine(halo,path[k],path[k+1]);
                                g.DrawLine(outline,path[k],path[k+1]);
                            }
                            foreach(var p in path) {
                                g.FillEllipse(Brushes.White,p.X-4.5f*unit,p.Y-4.5f*unit,9*unit,9*unit);
                                g.FillEllipse(ink,p.X-3*unit,p.Y-3*unit,6*unit,6*unit);
                            }
                        } else if(empty) {
                            outline.DashStyle=DashStyle.Dash;
                            g.DrawPolygon(outline,path);
                            outline.DashStyle=DashStyle.Solid;
                        } else {
                            g.FillPolygon(fill,path);
                            if(back)g.DrawPolygon(halo,path);
                            g.DrawPolygon(outline,path);
                        }
                    });
                    if(dragging==Drag.Marquee) {
                        var rect=Rectangle.Round(Between(start,last));
                        g.FillRectangle(fill,rect);outline.DashStyle=DashStyle.Dash;
                        g.DrawRectangle(outline,rect);
                    } else if(PositionHandle(bounds))PaintRotationHandle(g);
                }
            } catch(OperationCanceledException){} catch(Exception ex) {
                TextRenderer.DrawText(g,"Cannot draw this sheet. "+ex.GetBaseException().Message,Font,
                    paper.ClientRectangle,Color.DarkRed,TextFormatFlags.WordBreak|TextFormatFlags.VerticalCenter);
            }
        }
        bool CutSelection {get{return back && scene!=null && scene.Plan.Cut && movingLines;}}
        Color SelectionColor {get{return CutSelection?Color.FromArgb(21,82,212):
            back?Color.FromArgb(0,119,91):Color.FromArgb(0,115,131);}}
        // All paths here belong to the overlay. Never draw selection cues
        // into the preview raster shared with the sheet renderer.
        RectangleF SelectionBounds(Action<PointF[],bool> draw) {
            var bounds=RectangleF.Empty;
            foreach(int i in selected) {
                PointF[] path;
                bool empty=false;
                if(!back)path=scene.Outline(i,false);
                else if(CutSelection) {
                    path=scene.PreviewCuts(i);
                    if(path==null){empty=true;path=scene.Outline(i,true);}
                }
                else {
                    var fit=scene.Fit(i);
                    empty=fit.Width<=0 || fit.Height<=0;
                    // A tiled pattern selects its clipped area. A single
                    // logo selects the actual shifted and rotated image.
                    if(empty || scene.Plan.Copies[i].Tile)path=scene.Outline(i,true);
                    else {
                        float w=fit.Width/2,h=fit.Height/2;
                        var center=new PointF(fit.X+w,fit.Y+h);
                        var angle=scene.LogoAngle(i);
                        var x=SheetScene.Rotate(new PointF(w,0),angle);
                        var y=SheetScene.Rotate(new PointF(0,h),angle);
                        var a=SheetScene.Sub(center,x);var b=SheetScene.Add(center,x);
                        path=new[]{SheetScene.Sub(a,y),SheetScene.Sub(b,y),SheetScene.Add(b,y),SheetScene.Add(a,y)};
                    }
                }
                if(!empty) {
                    var box=SheetScene.Bounds(path);
                    bounds=bounds.IsEmpty?box:RectangleF.Union(bounds,box);
                }
                if(draw!=null)draw(path,empty);
            }
            return bounds;
        }
        static double Distance(PointF p,PointF a,PointF b) {
            double dx=b.X-a.X,dy=b.Y-a.Y;
            double fraction=Math.Max(0,Math.Min(1,((p.X-a.X)*dx+(p.Y-a.Y)*dy)/Math.Max(1e-12,dx*dx+dy*dy)));
            double x=p.X-a.X-dx*fraction,y=p.Y-a.Y-dy*fraction;return Math.Sqrt(x*x+y*y);
        }
        int Hit(PointF p,out bool line) {
            line=false;
            double tol=4/ScaleInches;
            // All blue lines are drawn on top of the artwork, including
            // when a neighbouring sticker's logo extends across them.
            if(back && scene.Plan.Cut)for(int i=scene.Count-1;i>=0;i--) {
                var v=scene.PreviewCuts(i);
                if(v==null)continue;
                if(Distance(p,v[0],v[1])<=tol || Distance(p,v[2],v[3])<=tol){line=true;return i;}
            }
            int edge=-1,interior=-1;
            for(int i=scene.Count-1;i>=0;i--) {
                // A moved logo can sit over the empty part of a neighbour.
                // Test the visible artwork before falling back to an outline.
                if(back && scene.Plan.Copies[i].Logo!=null && !scene.Plan.Copies[i].Tile) {
                    var r=scene.Fit(i);var c=new PointF(r.X+r.Width/2,r.Y+r.Height/2);
                    var local=SheetScene.Rotate(SheetScene.Sub(p,c),-scene.LogoAngle(i));
                    if(Math.Abs(local.X)<r.Width/2 && Math.Abs(local.Y)<r.Height/2)return i;
                }
                if(interior>=0)continue;
                var polygon=scene.Outline(i,back);
                if(scene.Interior(polygon,p)) {
                    if(!back || (scene.Plan.Copies[i].Logo!=null && scene.Plan.Copies[i].Tile))return i;
                    interior=i;continue;
                }
                if(edge<0) {
                    var box=SheetScene.Bounds(polygon);box.Inflate((float)tol,(float)tol);
                    if(box.Contains(p))for(int k=0;k<polygon.Length;k++)
                        if(Distance(p,polygon[k],polygon[(k+1)%polygon.Length])<=tol){edge=i;break;}
                }
            }
            return interior>=0?interior:edge;
        }
        // GDI+ Region rounds inch-sized figures. Clip each segment to the
        // selection rectangle instead, including boxes wholly within a copy.
        static bool Slab(double origin,double delta,double low,double high,ref double enter,ref double leave) {
            if(Math.Abs(delta)<1e-12)return origin>=low && origin<=high;
            var a=(low-origin)/delta;
            var b=(high-origin)/delta;
            enter=Math.Max(enter,Math.Min(a,b));leave=Math.Min(leave,Math.Max(a,b));
            return enter<=leave;
        }
        static bool HitsBox(RectangleF r,PointF a,PointF b) {
            double enter=0,leave=1;
            return Slab(a.X,b.X-a.X,r.Left,r.Right,ref enter,ref leave) &&
                Slab(a.Y,b.Y-a.Y,r.Top,r.Bottom,ref enter,ref leave);
        }
        IEnumerable<int> Crossed(RectangleF area) {
            if(area.Width<=0 || area.Height<=0)yield break;
            for(int i=0;i<scene.Count;i++) {
                var points=scene.Outline(i,back);
                if(!area.IntersectsWith(SheetScene.Bounds(points)))continue;
                if(scene.Interior(points,area.Location)){yield return i;continue;}
                for(int n=0,m=points.Length-1;n<points.Length;m=n++)
                    if(HitsBox(area,points[m],points[n])){yield return i;break;}
            }
        }
        float KnobRadius {get{return Math.Max(10f,rail.Width*11f/296f);}}
        PointF knob,stem,rotationCenter;
        bool knobVisible;
        // Handle coordinates are device pixels. Use the same geometry for
        // drawing and hit testing, even when only part of the sheet is visible.
        bool LocateHandle() {
            try {return PositionHandle(scene==null?RectangleF.Empty:SelectionBounds(null));}
            catch(IOException){knobVisible=false;return false;}
        }
        bool PositionHandle(RectangleF bounds) {
            knobVisible=false;
            if(bounds.IsEmpty)return false;
            rotationCenter=new PointF(bounds.Left+bounds.Width/2,bounds.Top+bounds.Height/2);
            if(selected.Count==1) {
                int i=selected.First();
                if(!back)rotationCenter=scene.Center(i);
                else if(!CutSelection && scene.Plan.Copies[i].Tile) {
                    var fit=scene.Fit(i);
                    if(!fit.IsEmpty)rotationCenter=new PointF(fit.X+fit.Width/2,fit.Y+fit.Height/2);
                }
            }
            PointF a=Pixel(bounds.Location),b=Pixel(new PointF(bounds.Right,bounds.Bottom));
            float margin=KnobRadius+3,tail=KnobRadius*2.35f;
            if(b.X<0 || a.X>paper.Width || b.Y<0 || a.Y>paper.Height)return false;
            float x=Math.Max(margin,Math.Min(paper.Width-margin,(a.X+b.X)/2));
            bool bottom=a.Y-tail<margin && b.Y+tail<=paper.Height-margin;
            float y=bottom?b.Y:a.Y;
            stem=new PointF(x,y);
            knob=new PointF(x,Math.Max(margin,Math.Min(paper.Height-margin,y+(bottom?tail:-tail))));
            knobVisible=true;return true;
        }
        void PaintRotationHandle(Graphics g) {
            float r=KnobRadius;
            bool turning=dragging==Drag.Rotate && byHandle;
            PointF k=turning?(PointF)last:knob;
            PointF origin=turning?Pixel(pivot):stem;
            Color color=SelectionColor;
            using(var brush=new SolidBrush(color))
            using(var white=new Pen(Color.White,r*.16f))
            using(var line=new Pen(color,r*.15f)) {
                if(turning)line.DashStyle=DashStyle.Dash;
                g.DrawLine(line,origin,k);
                g.FillEllipse(brush,k.X-r,k.Y-r,r*2,r*2);
                g.DrawEllipse(white,k.X-r,k.Y-r,r*2,r*2);
                g.DrawArc(white,k.X-r*.46f,k.Y-r*.46f,r*.92f,r*.92f,35,265);
                g.FillPolygon(Brushes.White,new[]{new PointF(k.X+.57f*r,k.Y-.12f*r),
                    new PointF(k.X+.02f*r,k.Y-.17f*r),new PointF(k.X+.48f*r,k.Y-.69f*r)});
            }
        }
        bool OnHandle(Point p) {
            double x=p.X-knob.X,y=p.Y-knob.Y,r=KnobRadius+3;
            return knobVisible && x*x+y*y<=r*r;
        }
        enum Drag {None,Pan,Marquee,Move,Rotate}
        Drag dragging;
        Point start,last;
        Keys modifiers;
        bool movingLines,stepped,byHandle;
        PointF pivot;
        void StartDrag(object sender,MouseEventArgs e) {
            if(scene==null || Busy || dragging!=Drag.None)return;
            paper.Focus();last=start=e.Location;stepped=false;
            modifiers=ModifierKeys;byHandle=false;
            if(e.Button==MouseButtons.Middle)dragging=Drag.Pan;
            else if(e.Button==MouseButtons.Left && (modifiers&(Keys.Control|Keys.Shift))==0 &&
                    LocateHandle() && OnHandle(start)) {
                byHandle=true;pivot=rotationCenter;dragging=Drag.Rotate;paper.Cursor=Cursors.Hand;
            }
            else {
                bool line;int hit=Hit(Page(start),out line);
                if(hit<0) {
                    if(e.Button!=MouseButtons.Left)return;
                    dragging=Drag.Marquee;
                } else {
                    if(back)movingLines=scene.Plan.Cut && (line || scene.Plan.Copies[hit].Logo==null);
                    if((modifiers&(Keys.Control|Keys.Shift))!=0 || !selected.Contains(hit))
                        SelectCopies(new[]{hit},modifiers,true);
                    else if(back){UpdateControls();paper.Invalidate();}
                    if(!selected.Contains(hit))return;
                    pivot=scene.Center(hit);
                    dragging=!back && e.Button==MouseButtons.Right?Drag.Rotate:Drag.Move;
                }
            }
            paper.Capture=true;
        }
        void WhileDrag(object sender,MouseEventArgs e) {
            if(dragging==Drag.None){paper.Cursor=OnHandle(e.Location)?Cursors.Hand:Cursors.Cross;return;}
            if(scene==null || last==e.Location)return;
            if(!stepped && Math.Abs(e.X-start.X)+Math.Abs(e.Y-start.Y)<3)return;
            var d=SheetScene.Sub(Page(e.Location),Page(last));
            if(dragging==Drag.Pan) {
                pan=SheetScene.Add(pan,new PointF(e.X-last.X,e.Y-last.Y));ClampPan();
            } else if(dragging==Drag.Move || dragging==Drag.Rotate) {
                if(!stepped)SaveStep();
                if(dragging==Drag.Rotate)RotateDrag(e.Location);
                else foreach(int i in selected) {
                    if(back)scene.MoveRear(i,d,movingLines);
                    else scene.Move(i,d);
                }
                Redraw();
            }
            stepped=true;last=e.Location;paper.Invalidate();
        }
        void RotateDrag(Point current) {
            // Always compute from the initial snapshot, avoiding accumulated
            // center drift, rounding and direction changes at the angle wrap.
            var a=SheetScene.Sub(Page(start),pivot);var b=SheetScene.Sub(Page(current),pivot);
            var turn=(Math.Atan2(b.Y,b.X)-Math.Atan2(a.Y,a.X))*180/Math.PI;
            var initial=past[past.Count-1];
            foreach(int i in selected) {
                if(back) {
                    var src=initial.Plan.Copies[i];var dst=scene.Plan.Copies[i];
                    if(movingLines) {
                        if(!src.OmitCut)dst.Rotation=(src.Rotation+turn)%360;
                    }
                    else if(src.Logo!=null && src.Tile)dst.TileAngle=(src.TileAngle+turn)%360;
                    else if(src.Logo!=null)dst.LogoRotation=(src.LogoRotation+turn)%360;
                } else {
                    var src=initial.Poses[i];
                    Array.Copy(src,scene.Poses[i],src.Length);
                    if(byHandle && selected.Count>1) {
                        var offset=SheetScene.Sub(scene.Center(i),pivot);
                        scene.Move(i,SheetScene.Sub(SheetScene.Rotate(offset,turn),offset));
                    }
                    scene.SetAngle(i,src[1]+turn);
                }
            }
        }
        void EndDrag(object sender,MouseEventArgs e) {
            if(dragging==Drag.None)return;
            WhileDrag(sender,e);FinishDrag();paper.Capture=false;
        }
        void FinishDrag() {
            var action=dragging;dragging=Drag.None;
            if(scene==null || IsDisposed || Disposing)return;
            paper.Cursor=Cursors.Cross;byHandle=false;
            if(action==Drag.Marquee) {
                SelectCopies(Crossed(Between(Page(start),Page(last))),modifiers,false);
            } else if(stepped && action!=Drag.Pan) {
                if(!back){scene.InvalidateGuides();note=scene.CheckMoves(selected);}
                StateChanged(false);
            }
            paper.Invalidate();
        }
    }
}
