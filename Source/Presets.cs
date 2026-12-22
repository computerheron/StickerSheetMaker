using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace StickerSheet {
    internal sealed partial class MainWindow {
        string SelectedSource() {
            if(designs!=null)return designs[selected].source;
            if(current!=null && current.design!=null)return current.design.source;
            if(multiple!=null)return multiple[0];
            return Engine.Scan(InputText)[0];
        }
        void ApplySticker(Result checkedResult) {
            if(!String.Equals(SelectedSource(),checkedResult.design.source,StringComparison.OrdinalIgnoreCase))
                throw new IOException("The selected sticker changed. Open Edit again.");
            var applied=checkedResult.design;
            string warning=editStore.Save(applied.source,applied.edits,applied.border,applied.aggression);
            if(Batch)batchEdges[applied.source]=Tuple.Create(applied.border,applied.aggression);
            else {
                loadedEdge=applied.border;loadedAggression=applied.aggression;
                if(designs!=null) {
                    designs[selected]=designs[selected].Copy();
                    designs[selected].border=applied.border;
                    designs[selected].aggression=applied.aggression;
                }
            }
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
            else Write("Edits applied to "+Path.GetFileName(applied.source)+". They will follow each copy.");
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
                target.edits=editStore.Get(target.source,target.border,target.aggression);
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
                        },measureHost:editorMinimum,
                        layoutCurrent:()=>sheetResult!=null && sheetResult.key==SheetJob(SelectedSource()).Key());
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
