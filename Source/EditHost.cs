using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace StickerSheet {
    internal enum EditSide { Sticker, Sheet, Back }

    internal sealed partial class EditDialog {
        readonly Panel viewBar=new Panel {Dock=DockStyle.Top,Height=44,BackColor=Color.FromArgb(229,237,247)};
        readonly Label viewCaption=new Label {AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft};
        readonly Button[] viewButtons=new Button[3];
        Button popOut;
        EditSide side;
        LayoutEditor layoutEditor;
        Func<LayoutEditor> createLayout;
        Func<bool> isLayoutCurrent;
        Action<Result> saveSticker;
        internal bool ReturningToSticker {get;private set;}
        bool onSheet {get{return side!=EditSide.Sticker;}}
        bool Checking {get{return checking || (layoutEditor!=null && layoutEditor.Busy);}}
        void BuildNavigation() {
            viewBar.Width=ClientSize.Width;
            var descriptions=new[]{
                "Edit the outline and paint for one design.",
                "Move and rotate stickers on the front of the sheet.",
                "Edit the rear logos, alignment dot and back cuts."
            };
            for(int i=0;i<viewButtons.Length;i++) {
                var target=(EditSide)i;
                var button=AddButton(viewBar,target.ToString(),12+i*88,86,delegate{ChangeSide(target);},descriptions[i]);
                viewButtons[i]=button;
                button.Top=6;button.FlatStyle=FlatStyle.Flat;button.FlatAppearance.BorderSize=0;
                button.AccessibleName=target+" view";button.UseVisualStyleBackColor=false;
            }
            viewCaption.SetBounds(292,6,ClientSize.Width-414,31);
            viewCaption.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top;
            viewBar.Controls.Add(viewCaption);
            popOut=AddButton(viewBar,"Pop out",ClientSize.Width-104,92,delegate{PopOut();},
                "Continue editing in a separate window with the same selections and changes.");
            popOut.Anchor=AnchorStyles.Right|AnchorStyles.Top;popOut.Top=6;
            hint.AutoEllipsis=true;
            SelectPage(EditSide.Sticker);
        }
        void SelectPage(EditSide next) {
            side=next;
            toolbar.Visible=view.Visible=viewCaption.Visible=!onSheet;
            bool picker=!onSheet && stickerPicker.Items.Count>1;
            pickerPanel.Visible=picker;
            int left=picker?pickerPanel.Right+pickerPanel.Left:pickerPanel.Left;
            hint.SetBounds(left,hint.Top,Math.Max(1,hint.Right-left),hint.Height);
            if(layoutEditor!=null)layoutEditor.Visible=onSheet;
            for(int i=0;i<viewButtons.Length;i++) {
                var button=viewButtons[i];bool selected=i==(int)side;
                button.BackColor=selected?Color.FromArgb(27,89,174):Color.White;
                button.ForeColor=selected?Color.White:text;
                button.AccessibleDescription=(selected?"Selected. ":"")+tip.GetToolTip(button);
            }
            tip.SetToolTip(apply,onSheet?"Apply the current sheet and rear layout.":"Validate and save adjustments for this artwork.");
            tip.SetToolTip(cancel,onSheet?"Discard unapplied sheet and rear changes.":"Discard unapplied changes to the working sticker.");
        }
        void UpdateNavigation() {
            viewBar.Enabled=cancel.Enabled=!Checking;
            if(layoutEditor!=null)layoutEditor.Enabled=!checking;
            popOut.Visible=inline!=null;
            viewButtons[1].Enabled=viewButtons[2].Enabled=createLayout!=null;
        }
        void FocusSide() {
            if(!onSheet)view.Focus();
            else if(!layoutEditor.SelectNextControl(null,true,true,true,false))layoutEditor.Focus();
        }
        void LayoutChanged() {
            if(IsDisposed || Disposing || leaving)return;
            if(!checking)problem=null;
            UpdateState();FinishPendingClose();
        }
        void ReleaseLayout() {
            var editor=layoutEditor;
            if(editor==null)return;
            layoutEditor=null;
            editor.Changed-=LayoutChanged;
            editor.Dispose();
        }
        async void ChangeSide(EditSide target) {
            if(target==side || Checking || leaving || view.Capture || createLayout==null)return;
            bool changeEditor=(target==EditSide.Sticker || !onSheet);
            DialogResult answer=DialogResult.No;
            if(changeEditor && (onSheet?layoutEditor.Dirty:Dirty || HasPending)) {
                string what=onSheet?"the sheet and rear layout":System.IO.Path.GetFileName(job.source);
                answer=MessageBox.Show(this,"Apply changes to "+what+" before switching views?\n\n"+
                    "Choose No to discard these changes or Cancel to keep editing.",
                    "Unsaved changes",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button3);
            }
            await SwitchSide(target,answer);
        }
        // Keep a clean layout, its selection and its zoom while inspecting a
        // sticker. A committed outline can change every copy's footprint.
        internal async Task SwitchSide(EditSide target,DialogResult answer) {
            if(target==side || answer==DialogResult.Cancel || Checking || leaving || IsDisposed ||
                view.Capture || createLayout==null)return;
            EditSide from=side;
            BeginCheck(target==EditSide.Sticker?"Returning to the sticker.":target==EditSide.Sheet?
                "Loading the sheet layout.":"Preparing the rear layout.");
            try {
                await OpenSide(target,answer);
            } catch(Exception ex) {
                if(IsDisposed)return;
                problem=ex.Message;
                if(from==EditSide.Sticker) {
                    SelectPage(from);ReleaseLayout();
                }
            }
            if(!IsDisposed && problem!=null && from!=EditSide.Sticker && side!=from) {
                SelectPage(from);
                try {await layoutEditor.ShowSide(from==EditSide.Back);}
                catch(Exception restore){problem+=" "+restore.Message;}
            }
            EndCheck();
        }
        async Task OpenSide(EditSide target,DialogResult answer) {
            if(target==EditSide.Sticker) {
                bool changed=layoutEditor.Dirty;
                if(answer==DialogResult.Yes && changed) {
                    ReturningToSticker=true;
                    try {await layoutEditor.ApplyLayout();}
                    finally {ReturningToSticker=false;}
                }
                if(IsDisposed || leaving)return;
                SelectPage(target);
                if(changed)ReleaseLayout();
                if(view.ZoomPercent==100)view.Fit();
                return;
            }
            if(!onSheet && (Dirty || HasPending)) {
                Result frame=original;
                if(answer==DialogResult.Yes) {
                    bool pending=HasPending;
                    var check=pending?RedrawJob(null):job;
                    var validated=await CheckPreview(check);
                    if(IsDisposed)return;
                    // Load the actual editor contours before committing staged
                    // spacing changes. The preview raster alone cannot
                    // restore the outlines when returning to Sticker.
                    frame=pending?await Task.Run(()=>Engine.Run(check,check.Key(true),
                        System.Threading.CancellationToken.None,delegate{},true,"editor")):current;
                    if(IsDisposed)return;
                    saveSticker(validated);
                    // A local erasure reuses the existing contours. Remember
                    // the now-validated key for the next sticker edit.
                    if(frame.key==null)frame.key=validated.key;
                    ReleaseLayout();
                }
                previous.Clear();following.Clear();
                original=frame;ShowFrame(frame,true);
            }
            // A picker switch can also have saved another design, or its
            // source file may have been replaced while this view was hidden.
            if(!onSheet && layoutEditor!=null && isLayoutCurrent!=null && !isLayoutCurrent())ReleaseLayout();
            if(layoutEditor==null) {
                layoutEditor=createLayout();layoutEditor.Visible=false;layoutEditor.Dock=DockStyle.Fill;
                Controls.Add(layoutEditor);layoutEditor.BringToFront();
                layoutEditor.Changed+=LayoutChanged;
            }
            SelectPage(target);UpdateState();
            await layoutEditor.ShowSide(target==EditSide.Back);
        }

        // Keep one editor instance through the transition. Reparenting its
        // borderless child preserves the active view, draft, selection and zoom.
        TaskCompletionSource<DialogResult> inline;
        Form popup;
        internal bool CloseOwner {get;private set;}
        internal void RequestClose(bool owner) {
            if(leaving)return;
            CloseOwner=owner;
            if(Checking){closeRequested=true;return;}
            BeginInvoke((Action)ApplyChanges);
        }
        void FinishPendingClose() {
            if(!closeRequested || Checking)return;
            closeRequested=false;
            if(problem==null)RequestClose(CloseOwner);
            else CloseOwner=false;
        }
        void FinishEditor(DialogResult result) {
            leaving=true;
            if(inline!=null) {
                var source=inline;
                BeginInvoke((Action)delegate{source.TrySetResult(result);});
            } else if(popup!=null)popup.DialogResult=result;
            else DialogResult=result;
        }
        void PopOut() {
            if(inline!=null && !leaving)inline.TrySetResult(DialogResult.Retry);
        }
        internal static bool Fits(Size pane,Size desired) {
            return pane.Width>=desired.Width && pane.Height>=desired.Height;
        }
        // WM_ENTERSIZEMOVE also fires for a title-bar drag. Keep the cached
        // rendering at full quality until the window actually changes size.
        void BeginHostResize(object sender,EventArgs e) {
            SizeChanged+=StretchDuringResize;
        }
        void StretchDuringResize(object sender,EventArgs e) {
            view.StretchPreview=true;
            if(layoutEditor!=null)layoutEditor.StretchPreview=true;
        }
        void EndHostResize(object sender,EventArgs e) {
            SizeChanged-=StretchDuringResize;
            if(view.StretchPreview){view.StretchPreview=false;view.Invalidate();}
            if(layoutEditor!=null && layoutEditor.StretchPreview) {
                layoutEditor.StretchPreview=false;layoutEditor.Invalidate(true);
            }
        }
        internal async Task<DialogResult> Present(Form owner,Control pane,EditSide initial,
            Func<LayoutEditor> makeLayout,Action<Result> commit,Func<Form,DialogResult> presentPopup=null,
            Func<Size,Size> measureHost=null,Func<bool> layoutCurrent=null) {
            createLayout=makeLayout;saveSticker=commit;isLayoutCurrent=layoutCurrent;
            PerformAutoScale();
            Size desired=ClientSize;
            var minimum=new Size(desired.Width,Math.Min(desired.Height,
                viewBar.Height+apply.Parent.Height+(int)Math.Round(desired.Height*500.0/748)));
            MinimumSize=Size.Empty;TopLevel=false;FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.Manual;
            bool first=true;
            Action start=delegate{
                UpdateState();
                if(first) {
                    first=false;
                    view.Fit();
                    ChangeSide(initial);
                }
                FocusSide();
            };
            if(Fits(pane.Size,desired)) {
                var priorMinimum=owner.MinimumSize;
                var required=measureHost!=null?measureHost(minimum):owner.Size-pane.Size+minimum;
                inline=new TaskCompletionSource<DialogResult>();
                EventHandler arrange=delegate{
                    if(leaving || owner.WindowState==FormWindowState.Minimized || inline==null)return;
                    Bounds=pane.Bounds;
                };
                try {
                    owner.MinimumSize=new Size(Math.Max(priorMinimum.Width,required.Width),
                        Math.Max(priorMinimum.Height,required.Height));
                    pane.Visible=false;
                    owner.Controls.Add(this);Bounds=pane.Bounds;BringToFront();
                    pane.SizeChanged+=arrange;pane.LocationChanged+=arrange;
                    owner.ResizeBegin+=BeginHostResize;owner.ResizeEnd+=EndHostResize;
                    Show();start();
                    DialogResult outcome=await inline.Task;
                    if(outcome!=DialogResult.Retry)return outcome;
                } finally {
                    owner.ResizeBegin-=BeginHostResize;owner.ResizeEnd-=EndHostResize;
                    EndHostResize(owner,EventArgs.Empty);
                    pane.SizeChanged-=arrange;pane.LocationChanged-=arrange;
                    inline=null;
                    Hide();owner.Controls.Remove(this);pane.Visible=true;
                    if(!owner.IsDisposed)owner.MinimumSize=priorMinimum;
                }
            }
            using(popup=new MotionForm {Text=Text,StartPosition=FormStartPosition.CenterParent,
                ShowInTaskbar=false,ShowIcon=false,AutoScaleMode=AutoScaleMode.None,
                AutoScroll=true,AutoScrollMinSize=minimum,ClientSize=desired}) {
                var area=Screen.FromControl(owner).WorkingArea.Size;
                var frame=popup.Size-popup.ClientSize;
                popup.MinimumSize=new Size(Math.Min(area.Width,minimum.Width+frame.Width),
                    Math.Min(area.Height,minimum.Height+frame.Height));
                popup.Size=new Size(Math.Min(area.Width,popup.Width),Math.Min(area.Height,popup.Height));
                Dock=DockStyle.Fill;
                popup.Controls.Add(this);
                popup.ResizeBegin+=BeginHostResize;popup.ResizeEnd+=EndHostResize;
                popup.FormClosing+=delegate(object sender,FormClosingEventArgs args) {
                    if(!leaving && args.CloseReason==CloseReason.UserClosing) {
                        args.Cancel=true;RequestClose(false);
                    }
                };
                popup.Shown+=delegate{Show();start();};
                try {return presentPopup==null?popup.ShowDialog(owner):presentPopup(popup);}
                finally {popup.Controls.Remove(this);}
            }
        }
    }

    internal sealed partial class MainWindow {
        EditDialog activeEditor;
        bool HandleEditorClose(FormClosingEventArgs e) {
            if(activeEditor==null || e.CloseReason!=CloseReason.UserClosing)return false;
            e.Cancel=true;activeEditor.RequestClose(true);return true;
        }
    }
}
