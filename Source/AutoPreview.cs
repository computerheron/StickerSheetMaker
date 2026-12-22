using System;
using System.Windows.Forms;
using System.Linq;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace StickerSheet {
    internal sealed partial class MainWindow {
        // TrackBar can send a scroll notification during the native button-down
        // dispatch. Hold pending work before letting the trackbar handle it.
        sealed class PreviewSlider : TrackBar {
            readonly MainWindow owner;
            public PreviewSlider(MainWindow parent) {owner=parent;}
            protected override void WndProc(ref Message m) {
                const int LeftDown=0x201,LeftUp=0x202,DoubleClick=0x203,CaptureChanged=0x215,CancelMode=0x1f;
                if(m.Msg==LeftDown || m.Msg==DoubleClick) {
                    owner.heldSlider=this;
                    owner.previewDelay.Stop();
                }
                base.WndProc(ref m);
                if(owner.heldSlider==this && (m.Msg==LeftUp || m.Msg==CaptureChanged || m.Msg==CancelMode)) {
                    owner.heldSlider=null;
                    if(owner.pending)owner.ArmPreview(15);
                }
            }
        }
        readonly System.Windows.Forms.Timer previewDelay=new System.Windows.Forms.Timer();
        PreviewSlider heldSlider;
        bool initialized,pending,previewing,sheetMode,readingValues;
        bool balanceOnEntry;
        long revision;
        void UpdateProfiles() {
            foreach(Control item in blueGroup.Controls)
                if(item!=drawBlue)item.Enabled=drawBlue.Checked;
            foreach(Control item in redGroup.Controls)
                if(item!=drawRed)item.Enabled=drawRed.Checked || perimeter.Checked;
        }
        void WatchNumber(NumericUpDown box) {
            box.ValueChanged+=delegate{InvalidateResult();};
            // Wait for a pause before committing typed values. A partial
            // decimal or empty box is left alone until the user finishes.
            foreach(Control c in box.Controls)if(c is TextBox) {
                var field=(TextBox)c;
                field.TextChanged+=delegate{
                    if(!field.Focused || readingValues || !initialized)return;
                    decimal n;
                    bool valid=box is InchNumber ? InchNumber.TryInches(field.Text,out n) : Decimal.TryParse(field.Text,out n);
                    if(!valid || n<box.Minimum || n>box.Maximum || field.Text.EndsWith(".") ||
                        field.Text.EndsWith(System.Globalization.CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator))
                        return;
                    InvalidateResult();
                    if(pending)ArmPreview(320);
                };
                field.KeyDown+=delegate(object o,KeyEventArgs e) {
                    if(e.KeyCode==Keys.Enter) {
                        e.SuppressKeyPress=true;
                        box.Value=Math.Round(box.Value,box.DecimalPlaces,MidpointRounding.AwayFromZero);
                        InvalidateResult();if(pending)ArmPreview(15);
                    }
                };
            }
        }
        void SetSheetMode(bool sheet) {
            if(rearVisible)current=null; // The cached front and its rear share a Result, but display different images.
            rearVisible=false;
            sheetMode=sheet;
            if(!sheet)balanceOnEntry=false;
            RefreshMix();
            whole.Text=sheet?"Show stic&ker":"Preview s&heet";
            tips.SetToolTip(whole,sheet?"Return to automatic single-sticker preview.":
                "Show the sheet using the current sticker quantities.");
        }
        void SwitchView(object sender,EventArgs e) {
            if(Busy && !previewing)return;
            if(InputText.Length==0)PickFile(this,EventArgs.Empty);
            if((Busy && !previewing) || InputText.Length==0)return;
            if(!Busy)RefreshRegistration();
            if(previewing)cancelSource.Cancel();
            SetSheetMode(!sheetMode);
            balanceOnEntry=sheetMode && AutomaticSheet;
            InvalidateResult();ArmPreview(15);
        }
        void NewInput() {
            SetSheetMode(false);
            UpdateResetButtons();
            current=null;surface.ShowImage(null);surface.HasInput=InputText.Length!=0;
            preview.Text="Preview";surface.Cursor=Cursors.Hand;
            edit.Enabled=!Busy && surface.HasInput;
            progress.Value=0;
            if(!surface.HasInput) {
                ClearQueue();status.Text="No image selected";return;
            }
            InvalidateResult();
            if(editing || !input.Focused)ArmPreview(30);
            else ArmPreview(300);
        }
        void ClearQueue() {
            previewDelay.Stop();pending=false;balanceOnEntry=false;revision++;
        }
        void ArmPreview(int ms) {
            previewDelay.Stop();
            if(!initialized || closing || !pending || heldSlider!=null)return;
            previewDelay.Interval=ms;previewDelay.Start();
        }
        void InvalidateResult() {
            if(!initialized || readingValues || closing || InputText.Length==0)return;
            // Superseded full-page sorts can take seconds. Release the
            // worker now so the latest settings can be drawn promptly.
            if(previewing && balanceOnEntry && cancelSource!=null)cancelSource.Cancel();
            revision++;
            pending=true;
            status.Text=heldSlider!=null?"Release slider to update…":"Updating preview…";
            ArmPreview(110);
        }
        void MarkPreviewStale() {
            // A failed update may be for a different view or geometry. Keep the
            // last picture visible, but never treat it as the active result.
            current=null;
            surface.Cursor=Cursors.Hand;
            preview.Text=surface.image==null?"Preview":"Previous preview (click to retry)";
            progress.Value=0;
        }
        async void PreviewTick(object sender,EventArgs e) {
            previewDelay.Stop();
            if(!pending || heldSlider!=null || closing)return;
            if(Busy) {ArmPreview(70);return;}
            pending=false;
            long stamp=revision;
            bool single=!sheetMode;
            var clock=Stopwatch.StartNew();
            string source=null;
            try {
                source=SelectedSource();
                Job job;
                readingValues=true;
                try { job=single?NewJob(source):SheetJob(source); } finally {readingValues=false;}
                string key=job.Key(single);
                Result result=single?stickerResult:sheetResult;
                job.balance=!single && job.stickers==null && !job.manual && balanceOnEntry &&
                    (result==null || result.key!=key);
                bool cached=result!=null && result.Matches(key,job.balance) && (!rearVisible || result.info.shapes!=null);
                bool reuse=cached && (!rearVisible || CanReuseRear(result));
                if(!reuse) {
                    previewing=true;
                    cancelSource=new CancellationTokenSource();
                    UpdateResetButtons();
                    var token=cancelSource.Token;
                    edit.Enabled=saveSheet.Enabled=openStudio.Enabled=printCut.Enabled=false;
                    cancel.Enabled=true;
                    surface.Generating=true;surface.Single=single;
                    surface.Invalidate();
                    progress.Value=250;
                    status.Text=single?"Drawing sticker…":"Arranging sheet…";
                    IProgress<string> phases=new Progress<string>(delegate(string phase){
                        if(stamp!=revision || closing || cancelSource==null || cancelSource.Token!=token ||
                           token.IsCancellationRequested || !job.balance)return;
                        status.Text=phase.StartsWith("Hard sort")?"Hard sorting\u2026":phase;
                        progress.Value=Math.Min(930,progress.Value+60);
                    });
                    if(!cached)result=await Task.Run(()=>Engine.Run(job,key,token,phases.Report,single),token);
                    token.ThrowIfCancellationRequested();
                    if(single)stickerResult=result;
                }
                // Keep the last valid picture on screen during a drag. Even
                // a slow job that finishes mid-drag must wait for release.
                if(stamp!=revision || closing)return;
                if(heldSlider!=null) {pending=true;return;}
                if(!single && !cached){RememberLayout(result);sheetResult=result;}
                if(current!=result)Write((single?"Previewing sticker":"Previewing sheet")+"   ·   "+Path.GetFileName(source));
                if(rearVisible) {
                    if(reuse)DisplayRear(result,surface.RearImage);
                    else await ShowRear(result,stamp,cancelSource.Token);
                    if(stamp!=revision || closing)return;
                }
                else if(current!=result)ShowResult(result);
                else UpdateSummary(result);
                progress.Value=1000;
                clock.Stop();
                Write(String.Format("{0} {1} in {2:0.0} ms",single?"Preview":rearVisible?"Rear preview":"Sheet preview",
                    reuse?"reused":"generated",clock.Elapsed.TotalMilliseconds));
            } catch(OperationCanceledException) {
                if(!pending && !closing) {
                    MarkPreviewStale();
                    status.Text="Preview canceled";
                }
            } catch(Exception ex) {
                if(stamp!=revision || closing)return;
                MarkPreviewStale();
                status.Text="Check processing log";
                Write("Could not preview"+(source==null?"":" "+Path.GetFileName(source))+". "+ex.Message);
            } finally {
                if(stamp==revision && !pending)balanceOnEntry=false;
                if(previewing) {
                    previewing=false;
                    cancelSource.Dispose();cancelSource=null;
                    UpdateResetButtons();
                    surface.Generating=false;surface.Invalidate();
                    saveSheet.Enabled=openStudio.Enabled=printCut.Enabled=true;cancel.Enabled=false;
                    if(closing)BeginInvoke((Action)Close);
                }
                edit.Enabled=InputText.Length!=0;
                if(pending && !previewDelay.Enabled)ArmPreview(15);
                ResumeOpen();
            }
        }
        void UpdateSummary(Result result) {
            bool single=result.sheet==null;
            preview.Text=single?"Sticker preview":rearVisible?"Rear preview":"Sheet preview";
            RefreshMix();
            string description=single?result.info.SizeLabel+"   ·   "+result.info.ppi+" ppi":
                result.info.copies+" per sheet   \u00b7   "+Job.PageLabel(result.design.paper);
            status.Text=single && Mixed?result.info.SizeLabel:description;
            if(!single && !Batch && TextRenderer.MeasureText(description,status.Font).Width>status.Width)
                status.Text=result.info.copies+" per sheet";
            Tip(status,description);
        }
    }
}
