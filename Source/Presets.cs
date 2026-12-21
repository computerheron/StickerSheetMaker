using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace StickerSheet {
    internal sealed partial class MainWindow {
        string estimateKey;
        int previousCount;
        string SelectedSource() {
            if(designs!=null)return designs[selected].source;
            if(current!=null && current.design!=null)return current.design.source;
            if(multiple!=null)return multiple[0];
            return Engine.Scan(InputText)[0];
        }
        async void EstimateFit(object sender,EventArgs e) {
            if(Busy)return;
            if(InputText.Length==0) PickFile(this,EventArgs.Empty);
            if(Busy || InputText.Length==0)return;
            RefreshRegistration();
            if(designs!=null){SetSheetMode(true);InvalidateResult();ArmPreview(15);return;}
            var clock=Stopwatch.StartNew();
            cancelSource=new CancellationTokenSource();
            UpdateResetButtons();
            var token=cancelSource.Token;
            estimate.Enabled=false;
            saveSheet.Enabled=openStudio.Enabled=printCut.Enabled=false;
            try {
                var job=NewJob(SelectedSource());
                string key=job.Key();
                int count;
                bool exact=sheetResult!=null && sheetResult.key==key;
                if(exact) count=sheetResult.info.copies;
                else if(estimateKey==key)count=previousCount;
                else {
                    var answer=await Task.Run(()=>Engine.Run(job,key,token,delegate{},false,"estimate"),token);
                    count=answer.info.copies;
                }
                token.ThrowIfCancellationRequested();
                if(NewJob(job.source).Key()!=key){Write("Settings changed. Click Estimate fit again.");return;}
                if(!exact){estimateKey=key;previousCount=count;}
                Write(String.Format("{0}   •   {1} sticker{2} per sheet   •   {3:0.0} ms   •   {4}",
                    (exact?"Verified layout":"Estimated fit")+" on "+Job.PageLabel(job.paper),count,count==1?"":"s",clock.Elapsed.TotalMilliseconds,
                    Path.GetFileName(job.source)));
            } catch(OperationCanceledException) {} catch(Exception ex){Write("Estimate unavailable. "+ex.Message);}
            finally {
                cancelSource.Dispose();cancelSource=null;
                UpdateResetButtons();
                saveSheet.Enabled=openStudio.Enabled=printCut.Enabled=estimate.Enabled=true;edit.Enabled=InputText.Length!=0;
                if(closing)BeginInvoke((Action)Close);
            }
        }

        void ApplySticker(Result checkedResult) {
            if(!String.Equals(SelectedSource(),checkedResult.design.source,StringComparison.OrdinalIgnoreCase))
                throw new IOException("The selected sticker changed. Open Edit again.");
            string warning=editStore.Save(checkedResult.design.source,checkedResult.design.edits);
            // Apply only the configuration that produced the checked
            // geometry. Uncommitted slider values never leave the dialog.
            readingValues=true;
            try {
                inner.Thousandths=checkedResult.design.inner;
                outer.Thousandths=checkedResult.design.outer;
                smooth.Value=checkedResult.design.smoothness;
            } finally {readingValues=false;}
            ClearQueue();
            stickerResult=checkedResult;
            sheetResult=null;
            ShowResult(checkedResult);
            if(sheetMode)InvalidateResult();
            progress.Value=1000;
            if(warning!=null)Write(warning);
            else Write(checkedResult.design.edits.Length==0?"Outline adjustments cleared.":"Edits saved for "+Path.GetFileName(checkedResult.design.source)+". They will follow each copy.");
        }

        void RequireEditorSource(Result opened) {
            if(NewJob(SelectedSource()).Key(true)!=opened.key)
                throw new IOException("The source changed while editing. Reopen it before applying.");
        }
        void ConfigureEditor(EditDialog dialog,CancellationToken token) {
            if(!Mixed)return;
            Result next=null;
            dialog.ConfigurePicker(StickerNames(),selected,async index=>{
                // A missing or broken file must leave the working sticker
                // and its undo stack intact.
                var target=designs[index].Copy();
                UsePage(target);
                target.edits=editStore.Get(target.source);
                string key=target.Key(true);
                next=await Task.Run(()=>Engine.Run(target,key,token,delegate{},true,"editor"),token);
                token.ThrowIfCancellationRequested();
                return next;
            },(index,applied)=>{
                token.ThrowIfCancellationRequested();
                if(next==null || next.design.source!=designs[index].source || next.key!=next.design.Key(true))
                    throw new IOException("The selected artwork changed. Choose the sticker again.");
                if(applied!=null) {
                    RequireEditorSource(dialog.OpenedSticker);
                    ApplySticker(applied);
                }
                designs[selected]=ActiveDesign();
                SelectDesign(index);
                next=null;
                // The modal editor owns the worker until it closes.
                InvalidateResult();
                previewDelay.Stop();
            });
        }
        async void EditSticker(object sender,EventArgs e) {
            if(Busy || InputText.Length==0)return;
            // A settings change may still be waiting for its timer. Resume
            // it on Cancel, or replace it with the validated edit on Apply.
            previewDelay.Stop();
            cancelSource=new CancellationTokenSource();
            var token=cancelSource.Token;
            SetBusy(true);
            string previous=status.Text;
            status.Text="Loading outlines…";
            try {
                var job=NewJob(SelectedSource());
                string key=job.Key(true);
                var result=await Task.Run(()=>Engine.Run(job,key,token,delegate{},true,"editor"),token);
                token.ThrowIfCancellationRequested();
                status.Text=previous;
                using(var dialog=new EditDialog(job,result,null)) {
                    ConfigureEditor(dialog,token);
                    dialog.ApplyToolDefaults(preferences);
                    cancel.Enabled=false;
                    activeEditor=dialog;
                    DialogResult outcome;
                    try {
                        var initial=rearVisible?EditSide.Back:sheetMode?EditSide.Sheet:EditSide.Sticker;
                        outcome=await dialog.Present(this,preview,initial,()=>CreateLayoutEditor(token),applied=>{
                            token.ThrowIfCancellationRequested();
                            RequireEditorSource(dialog.OpenedSticker);
                            ApplySticker(applied);
                            previewDelay.Stop();
                        },measureHost:editorMinimum);
                    } finally {activeEditor=null;}
                    if(outcome==DialogResult.OK && dialog.CheckedPreview!=null) {
                        RequireEditorSource(dialog.OpenedSticker);
                        ApplySticker(dialog.CheckedPreview);
                    }
                    if(dialog.CloseOwner)closing=true;
                }
            } catch(OperationCanceledException) {status.Text=previous;}
            catch(Exception ex){status.Text=previous;Write("Could not edit the sticker. "+ex.Message);}
            finally {
                cancelSource.Dispose();cancelSource=null;SetBusy(false);
                if(closing)BeginInvoke((Action)Close);
                else if(pending)ArmPreview(15);
            }
        }
    }
}
