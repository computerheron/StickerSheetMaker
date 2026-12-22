using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace StickerSheet {
    internal sealed partial class EditDialog : Form {
        EditView view;
        Result original,current;
        readonly ComboBox stickerPicker=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,
            AccessibleName="Working sticker",MaxDropDownItems=12};
        readonly Panel pickerPanel=new Panel{Visible=false};
        int stickerIndex;
        Func<int,Task<Result>> loadSticker;
        Action<int,Result> commitSwitch;
        Job job {get{return current.design;}}
        readonly EditorValues settings;
        readonly Stack<Result> previous=new Stack<Result>(),following=new Stack<Result>();
        bool Dirty {get{return original!=current;}}
        bool HasMoves {get{return job.edits.Length!=0;}}
        bool GlobalSmoothPending {get{return view.PaintMode!=EditView.SmoothTool && settings.SmoothPending;}}
        bool HasPending {get{return settings.SpacingPending(job) || GlobalSmoothPending;}}
        string activity;
        bool closeRequested;
        readonly Panel toolbar=new Panel();
        readonly CheckBox lockBlue=new CheckBox{Text="Lock blue",ForeColor=Color.FromArgb(25,78,195)},
            lockRed=new CheckBox{Text="Lock red",ForeColor=Color.Firebrick};
        readonly InchNumber radius=new InchNumber{AccessibleName="Drag radius in inches",Minimum=.010m,Maximum=1.000m,Increment=.010m,Value=.140m,TextAlign=HorizontalAlignment.Right};
        readonly Button undo,redo,reset,redraw,smoothAll,apply,cancel;
        readonly Label hint=new Label{TextAlign=ContentAlignment.MiddleLeft}, zoom=new Label{TextAlign=ContentAlignment.MiddleCenter};
        readonly ToolTip tip=new ToolTip{InitialDelay=300,ReshowDelay=100,AutoPopDelay=10000};
        readonly Color text=Color.FromArgb(41,61,82);
        bool checking,leaving;
        string problem;
        public Result CheckedPreview {get;private set;}
        public Result OpenedSticker {get{return original;}}
        Button AddButton(Control panel,string caption,int x,int width,EventHandler action,string help) {
            var b=new Button{Text=caption,UseVisualStyleBackColor=true};
            b.SetBounds(x,8,width,31);
            panel.Controls.Add(b);b.Click+=action;b.AccessibleDescription=help;
            tip.SetToolTip(b,help);return b;
        }
        void LabelAt(string caption,int x,int w) {
            var label=new Label{Text=caption,TextAlign=ContentAlignment.MiddleLeft};
            label.SetBounds(x,8,w,31);toolbar.Controls.Add(label);
        }
        public EditDialog(Job design,Result scene,byte[] proof) {
            SuspendLayout();
            original=current=scene;
            UpdateTitle();
            ShowInTaskbar=false;ShowIcon=false;StartPosition=FormStartPosition.CenterParent;
            Font=new Font("Segoe UI",9.5f);
            BackColor=Color.FromArgb(245,247,250);ForeColor=text;
            AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
            ClientSize=new Size(980,748);
            MinimumSize=SizeFromClientSize(new Size(980,608));
            toolbar.Width=ClientSize.Width;toolbar.Dock=DockStyle.Top;toolbar.Height=175;
            settings=new EditorValues(design,tip);
            settings.SetBounds(0,47,ClientSize.Width,44);
            settings.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
            toolbar.Controls.Add(settings);
            lockRed.SetBounds(12,8,86,31);lockBlue.SetBounds(99,8,93,31);
            toolbar.Controls.Add(lockBlue);toolbar.Controls.Add(lockRed);
            tip.SetToolTip(lockBlue,"Hold blue fixed for Drag and Smooth. Include, Exclude, spacing changes and Smooth all apply to both colors.");
            tip.SetToolTip(lockRed,"Hold red fixed for Drag and Smooth. Include, Exclude, spacing changes and Smooth all apply to both colors.");
            LabelAt("Radius",195,51);radius.SetBounds(247,12,72,26);toolbar.Controls.Add(radius);
            const string radiusHelp="Drag radius in inches. A larger radius spreads the movement along more of the cut.";
            tip.SetToolTip(radius,radiusHelp);
            foreach(Control c in radius.Controls)tip.SetToolTip(c,radiusHelp);
            LabelAt("in",322,23);
            redraw=AddButton(toolbar,"Redraw",348,74,delegate{Redraw(false);},
                "Refit only the areas you dragged.\nChanged outline spacing applies to the entire sticker.");
            smoothAll=AddButton(toolbar,"Smooth all",426,94,delegate{Redraw(true);},
                "Smooth the entire drawing using the Smoothness slider, including both outlines and interior holes.\nApplies pending outline spacing first.");
            undo=AddButton(toolbar,"Undo",531,53,delegate{UndoMove();},"Undo the last stroke or adjustment (Ctrl+Z).");
            redo=AddButton(toolbar,"Redo",587,53,delegate{RedoMove();},"Redo the last stroke or adjustment (Ctrl+Y).");
            reset=AddButton(toolbar,"Reset",643,55,delegate{ResetMoves();},"Clear all adjustments for this image. Undo restores them.");
            AddButton(toolbar,"−",708,29,delegate{view.Magnify(.8f);},"Zoom out").AccessibleName="Zoom out";
            zoom.SetBounds(737,8,52,31);toolbar.Controls.Add(zoom);
            AddButton(toolbar,"+",789,29,delegate{view.Magnify(1.25f);},"Zoom in").AccessibleName="Zoom in";
            AddButton(toolbar,"Fit",821,42,delegate{view.Fit();},"Fit the entire sticker in the window.");
            var foot=new Panel{Dock=DockStyle.Bottom,Height=60};
            foot.Width=ClientSize.Width;
            pickerPanel.SetBounds(12,3,212,54);
            var caption=new Label{Text="Working sticker",TextAlign=ContentAlignment.MiddleLeft};
            caption.SetBounds(0,0,212,21);
            stickerPicker.SetBounds(0,23,212,26);
            stickerPicker.SelectionChangeCommitted+=ChooseSticker;
            pickerPanel.Controls.Add(caption);pickerPanel.Controls.Add(stickerPicker);
            foot.Controls.Add(pickerPanel);
            hint.SetBounds(12,3,ClientSize.Width-233,54);
            hint.Anchor=AnchorStyles.Left|AnchorStyles.Top|AnchorStyles.Right;foot.Controls.Add(hint);
            apply=AddButton(foot,"Apply",ClientSize.Width-210,98,delegate{ApplyChanges();},"Validate and save adjustments for this artwork.");
            cancel=AddButton(foot,"Cancel",ClientSize.Width-108,96,delegate{Discard();},"Discard changes since opening the editor.");
            foreach(var b in new[]{apply,cancel}){b.Top=14;b.Anchor=AnchorStyles.Top|AnchorStyles.Right;}
            apply.BackColor=Color.FromArgb(27,89,174);apply.ForeColor=Color.White;
            apply.FlatStyle=FlatStyle.Flat;apply.FlatAppearance.BorderSize=0;
            BindView(new EditView(job,scene));
            BuildNavigation();
            settings.Changed=delegate{problem=null;UpdateState();};
            lockBlue.CheckedChanged+=delegate{UpdateLocks();};
            lockRed.CheckedChanged+=delegate{UpdateLocks();};
            BuildEdgeControls();
            BuildPainter();
            UpdateLocks();
            radius.ValueChanged+=delegate{view.Radius=radius.Thousandths;view.Invalidate();};
            Controls.Add(view);Controls.Add(toolbar);Controls.Add(foot);Controls.Add(viewBar);
            KeyPreview=true;AcceptButton=apply;
            ResumeLayout(true);UpdateState();
        }
        void UpdateTitle() {
            Text="Edit stickers   \u00b7   "+System.IO.Path.GetFileName(job.source);
            if(popup!=null)popup.Text=Text;
            viewCaption.Text=System.IO.Path.GetFileName(job.source);
            tip.SetToolTip(viewCaption,job.source);
            tip.SetToolTip(stickerPicker,job.source);
        }
        void BindView(EditView canvas) {
            view=canvas;
            view.Dock=DockStyle.Fill;
            view.Radius=radius.Thousandths;
            view.Released=CommitPull;
            view.BrushReleased=CommitBrush;
            view.StateChanged=delegate{if(view.Delta!=null)problem=null;UpdateState();};
        }
        public void ConfigurePicker(string[] names,int selected,Func<int,Task<Result>> load,Action<int,Result> commit) {
            if(names==null || names.Length<2)return;
            loadSticker=load;commitSwitch=commit;
            FillStickerPicker(names,selected);
            int left=pickerPanel.Right+pickerPanel.Left;
            hint.SetBounds(left,hint.Top,hint.Right-left,hint.Height);
            hint.AutoEllipsis=true;
            pickerPanel.Visible=true;
            tip.SetToolTip(cancel,"Discard unapplied changes to the working sticker.");
        }
        void FillStickerPicker(string[] names,int selected) {
            stickerPicker.Items.Clear();
            stickerPicker.Items.AddRange(names);
            stickerPicker.SelectedIndex=stickerIndex=selected;
            stickerPicker.DropDownWidth=Math.Max(stickerPicker.Width,Math.Min(600,
                names.Max(name=>TextRenderer.MeasureText(name,stickerPicker.Font).Width)+32));
        }
        // Applying a sheet while switching back to Sticker can remove the
        // design currently shown by the hidden outline editor.
        internal void RefreshAfterDeletion(string[] names,int index,Result replacement) {
            if(names.Length==0){FinishEditor(DialogResult.OK);return;}
            FillStickerPicker(names,index);
            if(replacement!=null)InstallSticker(index,replacement,new EditView(replacement.design,replacement));
        }
        async void ChooseSticker(object sender,EventArgs e) {
            int target=stickerPicker.SelectedIndex;
            if(target==stickerIndex)return;
            // Keep the selector and canvas in agreement while the new artwork
            // loads, and when a prompt or a failed validation stops the switch.
            stickerPicker.SelectedIndex=stickerIndex;
            if(target<0 || checking || leaving || onSheet || view.Capture)return;
            if(stickerPicker.DroppedDown)stickerPicker.DroppedDown=false;
            var answer=DialogResult.No;
            if(Dirty || HasPending) {
                answer=MessageBox.Show(this,"Apply changes to "+System.IO.Path.GetFileName(job.source)+
                    " before switching stickers?\n\nChoose No to discard these changes or Cancel to keep editing this sticker.",
                    "Unsaved sticker changes",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button3);
            }
            await SwitchSticker(target,answer);
        }
        internal async Task SwitchSticker(int target,DialogResult answer) {
            if(answer==DialogResult.Cancel || checking || leaving || IsDisposed || onSheet || view.Capture ||
                target==stickerIndex || target<0 || target>=stickerPicker.Items.Count)return;
            bool save=answer==DialogResult.Yes && (Dirty || HasPending);
            BeginCheck(save?"Checking the cut lines…":"Loading sticker…");
            EditView next=null;
            try {
                Result applied=null;
                if(save) {
                    // Check pending slider changes on a private job.
                    // Failure leaves strokes and undo history intact.
                    applied=await CheckPreview(HasPending?RedrawJob(null):job);
                    if(IsDisposed)return;
                    activity="Loading sticker…";UpdateState();
                }
                var scene=await loadSticker(target);
                if(IsDisposed)return;
                next=new EditView(scene.design,scene);
                commitSwitch(target,applied);
                InstallSticker(target,scene,next);next=null;
            } catch(Exception ex) {
                problem="Could not switch stickers. "+ex.Message;
            } finally {
                if(next!=null && next!=view)next.Dispose();
                EndCheck();
            }
        }
        void InstallSticker(int target,Result scene,EditView next) {
            SuspendLayout();
            try {
                var old=view;
                original=current=scene;
                previous.Clear();following.Clear();
                BindView(next);
                Controls.Add(view);view.BringToFront();old.Dispose();
                stickerPicker.SelectedIndex=stickerIndex=target;
                UpdateTitle();
                settings.Restore(job);
                RestoreEdgeControls();
                UpdateLocks();SyncBrushLimit();SelectMode(null);
            } finally {ResumeLayout(true);}
            view.Fit();
        }
        void UpdateLocks() {
            bool blue=job.draw_blue && !lockBlue.Checked;
            bool red=job.draw_red && !lockRed.Checked;
            view.Target=blue?(red?Role.Both:Role.Outer):red?Role.Inner:null;
            UpdateState();
        }
        bool HasUnrefittedDrag {
            get {
                for(int i=job.edits.Length-1;i>=0;i--) {
                    var e=job.edits[i];
                    if(e.guard || EditView.ArtworkEdit(e))continue;
                    return !e.redraw;
                }
                return false;
            }
        }
        static void Highlight(Button button,bool pending) {
            button.FlatStyle=pending?FlatStyle.Flat:FlatStyle.Standard;
            button.FlatAppearance.BorderColor=Color.FromArgb(174,113,6);
            button.FlatAppearance.BorderSize=pending?2:1;
            button.FlatAppearance.MouseOverBackColor=Color.FromArgb(255,225,127);
            button.BackColor=pending?Color.FromArgb(255,211,82):SystemColors.Control;
            button.ForeColor=pending?Color.FromArgb(63,40,0):Color.FromArgb(41,61,82);
            button.UseVisualStyleBackColor=!pending;
        }
        void UpdateState() {
            bool active=!onSheet && !updatingEdge, staged=HasPending;
            UpdateNavigation();
            stickerPicker.Enabled=active && !Checking;
            undo.Enabled=active && (previous.Count!=0 || HasMoves);
            redo.Enabled=active && following.Count!=0;
            reset.Enabled=active && HasMoves;
            lockBlue.Enabled=active && job.draw_blue;lockRed.Enabled=active && job.draw_red;
            radius.Enabled=active && !view.Painting && view.Target!=null;
            settings.Enabled=active && (job.draw_blue || job.draw_red);
            paintBar.Enabled=active;
            foreach(var button in modes)button.Enabled=job.draw_blue || job.draw_red || (string)button.Tag==EditView.EraseTool;
            apply.Enabled=!Checking;
            bool spacing=settings.SpacingPending(job), smoothing=GlobalSmoothPending;
            bool local=spacing || HasUnrefittedDrag || view.ReplayError!=null;
            // Keep the tooltip available before the first edit, too.
            redraw.Enabled=active && (job.draw_blue || job.draw_red);
            smoothAll.Enabled=active && (job.draw_blue || job.draw_red);
            Highlight(redraw,spacing || (smoothing && local));
            Highlight(smoothAll,smoothing);
            zoom.Text=view.ZoomPercent+"%";
            string issue=problem??(active?view.ReplayError:null);
            string warning=active && !staged && view.Delta==null?current.info.SpacingHint():null;
            hint.ForeColor=issue!=null?Color.Firebrick:warning!=null || staged && active?Color.FromArgb(122,77,0):text;
            string which=view.Target==Role.Both?String.Format("Drag red and blue follows at {0:0.000} in.",job.outer/1000m):"Drag the "+(view.Target==Role.Inner?"red inner":"blue outer")+" cut.";
            int count=job.edits.Count(m=>!m.guard);
            string summary=count==0?"Apply or close to save your edits.":String.Format("{0} adjustment{1}   ·   Apply or close to save.",count,count==1?"":"s");
            string message=onSheet && layoutEditor!=null?layoutEditor.Hint:
                view.PaintMode==EditView.EraseTool?PaintingHint():
                !job.draw_blue && !job.draw_red?"Use Erase to edit artwork. Enable a cut on the main screen to edit its outline.":
                view.Delta??(spacing?"New spacing pending. Redraw applies the offsets to the sticker. Smooth all also refits the whole drawing.":
                smoothing?"Smoothness pending. Press Smooth all for the entire drawing."+(local?" Redraw uses it only on edited areas.":""):
                PaintingHint()!=null?PaintingHint():
                view.Target==null?"All visible lines are locked. Uncheck a lock to edit that color.":
                which+" Wheel to zoom. Right-drag to pan.\n"+summary);
            hint.Text=checking?activity:(issue??(warning!=null?warning+"\n"+summary:message));
            if(view.Delta==null)tip.SetToolTip(hint,hint.Text);
        }
        void ShowFrame(Result frame,bool sync) {
            // A local refit has no new bitmap. Share the compressed original
            // through history, and replace it only when the crop changes.
            if(frame.detail==null)frame.detail=current.detail;
            if(frame.info.crop_px==null)frame.info.crop_px=current.info.crop_px;
            bool newArt=frame.detail!=current.detail;
            if(newArt)view.ReplaceArtwork(frame,current.info.crop_px);
            current=frame;
            RestoreEdgeControls();
            if(sync) {
                var display=job.Copy();
                var last=job.edits.LastOrDefault(e=>!EditView.ArtworkEdit(e));
                if(!newArt && last!=null && last.local && last.strength.HasValue)display.smoothness=last.strength.Value;
                settings.Restore(display);
            }
            view.LoadLines(job,frame.info);SyncBrushLimit();
            if(newArt)view.ReframeArtwork();
            else if(sync && view.ZoomPercent==100)view.Fit();
            UpdateState();
        }
        void BeginCheck(string what) {
            problem=null;activity=what;checking=true;
            toolbar.Enabled=view.Enabled=apply.Enabled=cancel.Enabled=false;
            UpdateState();
        }
        void EndCheck(bool focus=true) {
            if(IsDisposed)return;
            checking=false;toolbar.Enabled=view.Enabled=apply.Enabled=cancel.Enabled=true;
            UpdateState();if(focus)FocusSide();
            FinishPendingClose();
        }
        async void UndoMove() {
            if(checking || view.Capture)return;
            problem=null;
            bool sync=!HasPending;
            if(previous.Count!=0) {
                following.Push(current);
                ShowFrame(previous.Pop(),sync);return;
            }
            if(!HasMoves)return;
            // Undo from a previous session. The drag and its automatic
            // guard are one user action, regardless of how long ago it ran.
            var check=job.Copy();
            int n=check.edits.Length-1;
            if(n>0 && check.edits[n].guard && !check.edits[n-1].redraw)n--;
            check.edits=check.edits.Take(n).ToArray();
            BeginCheck("Restoring the previous shape…");
            try {
                var prior=await Task.Run(()=>Engine.Run(check,check.Key(true),CancellationToken.None,delegate{},true,"editor"));
                if(IsDisposed)return;
                prior.detail=null;
                following.Push(current);ShowFrame(prior,sync);
            } catch(Exception ex) {problem=ex.Message;}
            finally {EndCheck();}
        }
        void RedoMove() {
            if(checking || view.Capture)return;
            if(following.Count==0)return;
            problem=null;
            previous.Push(current);ShowFrame(following.Pop(),!HasPending);
        }
        void ResetMoves() {
            if(!HasMoves || checking || onSheet || view.Capture)return;
            var check=job.Copy();check.edits=new MoveEdit[0];
            Commit(check,false,"Restoring the original artwork and outlines…");
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys keyData) {
            if(Checking && !(updatingEdge && edgeBar.ContainsFocus))return true;
            if(Checking || stickerPicker.DroppedDown || edgeMode.DroppedDown)return base.ProcessCmdKey(ref msg,keyData);
            if(keyData==Keys.Escape){Discard();return true;}
            if(keyData==(Keys.Control|Keys.Tab) || keyData==(Keys.Control|Keys.Shift|Keys.Tab)) {
                int offset=(keyData&Keys.Shift)==0?1:2;
                ChangeSide((EditSide)(((int)side+offset)%3));return true;
            }
            if(!onSheet && !view.Capture) {
                if(keyData==(Keys.Control|Keys.Z)){UndoMove();return true;}
                if(keyData==(Keys.Control|Keys.Y) || keyData==(Keys.Control|Keys.Shift|Keys.Z)){RedoMove();return true;}
            }
            return base.ProcessCmdKey(ref msg,keyData);
        }
        void Discard() {
            if(Checking || leaving)return;
            FinishEditor(DialogResult.Cancel);
        }
        void Redraw(bool entire) {
            if(checking || leaving || IsDisposed || onSheet || view.Capture)return;
            if(!entire && !HasUnrefittedDrag &&
                !settings.SpacingPending(job) && view.ReplayError==null) {
                hint.Text="No pending areas to redraw. Use Smooth all to refit the whole drawing.";
                tip.SetToolTip(hint,hint.Text);
                return;
            }
            Commit(RedrawJob(entire),true,entire?"Smoothing the entire drawing…":"Redrawing edited areas and checking clearances…");
        }
        Job RedrawJob(bool? whole,PaintStroke stroke=null) {
            var check=job.Copy();
            settings.ReadInto(check);
            int strength=check.smoothness;
            // On a switch, a local redraw's displayed strength is already
            // applied. Only a fresh smoothness change requests global Smooth.
            if(!whole.HasValue) {
                bool changed=GlobalSmoothPending;
                if(!changed && check.inner==job.inner && check.outer==job.outer)return job;
                whole=changed;
            }
            bool entire=whole.Value;
            // A local refit must not change the smoothness used to generate
            // the source contours. Store that strength with just this edit.
            if(!entire)check.smoothness=job.smoothness;
            var operation=new MoveEdit{line=Role.Both,redraw=true,local=!entire,smooth=entire,
                                       strength=strength,paint=stroke==null?null:new[]{stroke}};
            check.edits=job.edits.Concat(new[]{operation}).ToArray();
            return check;
        }
        void CommitBrush(PaintStroke stroke) {
            if(onSheet || checking || leaving || IsDisposed)return;
            if(stroke.mode==EditView.EraseTool) {
                // No geometry changed. Keep the checked contours and update the
                // editor bitmap immediately, including on undo and redo.
                var next=job.Copy();
                next.edits=job.edits.Concat(new[]{new MoveEdit{line=Role.Both,redraw=true,brush=stroke}}).ToArray();
                previous.Push(current);following.Clear();problem=null;
                ShowFrame(new Result{design=next,info=current.info},false);
                return;
            }
            if(stroke.mode!=EditView.SmoothTool) {
                Commit(RedrawJob(false,stroke),true,"Applying the stroke to the cut lines.");
                return;
            }
            if(view.Target==null)return;
            var check=settings.SpacingPending(job)?RedrawJob(false):job.Copy();
            var operation=new MoveEdit{line=view.Target,redraw=true,local=true,strength=settings.Strength,brush=stroke};
            check.edits=check.edits.Concat(new[]{operation}).ToArray();
            Commit(check,true,"Smoothing the brushed area.");
        }
        void CommitPull(MoveEdit move) {
            var check=job.Copy();
            var guard=new MoveEdit{line=move.line,redraw=true,guard=true};
            check.edits=job.edits.Concat(new[]{move,guard}).ToArray();
            Commit(check,false,move.follow?String.Format("Fitting blue at {0:0.000} in and checking joins…",job.outer/1000m):"Checking the adjusted curves and joins…");
        }
        async void Commit(Job check,bool sync,string message) {
            if(checking || leaving || IsDisposed)return;
            BeginCheck(message);
            try {
                var result=await Task.Run(()=>Engine.Run(check,check.Key(true),CancellationToken.None,delegate{},true,"redraw"));
                if(IsDisposed)return;
                // Missing a cut or brushing a straight span leaves the redo stack intact.
                var last=check.edits.LastOrDefault();
                if(last!=null && last.brush!=null && check.edits.Length==job.edits.Length+1) {
                    var refit=current.info.refits==null?null:current.info.refits.LastOrDefault();
                    var before=refit!=null && refit.contours!=null?refit.contours:current.info.contours;
                    if(before!=null && before.Select(c=>c.xy).SequenceEqual(result.info.contours.Select(c=>c.xy)))return;
                }
                previous.Push(current);following.Clear();
                ShowFrame(result,sync);
            } catch(Exception ex) {
                if(IsDisposed)return;
                view.LoadLines(job,current.info);problem=ex.Message;
            } finally {EndCheck();}
        }
        static Task<Result> CheckPreview(Job check) {
            return Task.Run(()=>Engine.Run(check,check.Key(true),CancellationToken.None,delegate{},true));
        }
        async void ApplyChanges() {
            if(Checking || leaving || IsDisposed || view.Capture)return;
            // Enter and closing the host can invoke Apply before the last
            // numeric edit loses focus. Commit its text before checking Dirty.
            if(onSheet && !layoutEditor.ValidateChildren(ValidationConstraints.Enabled|ValidationConstraints.Visible))return;
            if(onSheet ? !layoutEditor.Dirty : !Dirty && !HasPending){Discard();return;}
            BeginCheck(onSheet?"Checking the sheet layout.":"Checking the cut lines.");
            try {
                if(onSheet)await layoutEditor.ApplyLayout();
                else CheckedPreview=await CheckPreview(HasPending?RedrawJob(null):job);
                if(IsDisposed)return;
                FinishEditor(DialogResult.OK);
            } catch(Exception ex) {
                if(IsDisposed)return;
                CloseOwner=false;problem=ex.Message;EndCheck();
            }
        }
        protected override void Dispose(bool disposing) {
            if(disposing){ReleaseLayout();tip.Dispose();}
            base.Dispose(disposing);
        }
    }
}
