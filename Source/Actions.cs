using System;
using System.Drawing;
using System.Windows.Forms;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;

namespace StickerSheet {
    internal sealed partial class MainWindow {
        string CurrentPaper { get {return pageSize.SelectedIndex==1?"letter":"12x12";} }
        string CurrentRegistration {
            get {
                switch(markStyle.SelectedIndex) {
                    case 1:return "5a";
                    case 2:return "classic";
                    case 3:return "none";
                    default:return detectedRegistration;
                }
            }
        }
        string InputText { get {return input.Text.Trim().Trim('"');} }
        string OutputText { get {return output.Text.Trim().Trim('"');} }
        bool Batch { get {return multiple!=null || Directory.Exists(InputText);} }
        void Write(string message) {
            if(log.TextLength>150000) log.Clear();
            log.AppendText(message+Environment.NewLine);
            log.SelectionStart=log.TextLength;log.ScrollToCaret();
        }
        void SetBusy(bool busy) {
            EnableMix(!busy);
            surface.Generating=busy;
            surface.Invalidate();
            files.Enabled=dims.Enabled=layout.Enabled=blueGroup.Enabled=redGroup.Enabled=!busy;
            UpdateResetButtons();
            saveSheet.Enabled=openStudio.Enabled=printCut.Enabled=whole.Enabled=!busy;
            cancel.Enabled=busy;
            open.Enabled=showFolder.Enabled=!busy && lastSaved!=null && File.Exists(lastSaved);
            edit.Enabled=!busy && InputText.Length!=0;
        }
        void UpdateResetButtons() {
            EnableMix(!Busy);
            settingsButton.Enabled=defaults.Enabled=!Busy;
            reload.Enabled=!Busy && InputText.Length!=0;
        }
        bool ConfirmReset(string title,string message,MessageBoxIcon icon) {
            // The modal message loop can dispatch a pending preview timer.
            previewDelay.Stop();
            if(MessageBox.Show(this,message,title,MessageBoxButtons.YesNo,icon,
                MessageBoxDefaultButton.Button2)==DialogResult.Yes) return true;
            if(pending)ArmPreview(15);
            return false;
        }
        void ResetAll(object sender,EventArgs e) {
            if(Busy || !ConfirmReset("Restore defaults?",
                Mixed?"Restore the selected sticker’s settings and keep its edits?":
                "Restore the default dimensions, sheet settings and cut profiles?\n\nYour outline and paint edits will be kept.",
                MessageBoxIcon.Question))return;
            if(Mixed)LoadDesign(DefaultJob(null));else RestoreSettings(DefaultJob(null));
            InvalidateResult();
        }
        async void ReloadFile(object sender,EventArgs e) {
            if(Busy || InputText.Length==0)return;
            string source;
            try { source=SelectedSource(); }
            catch(Exception ex) { Write("Cannot reload. "+ex.Message);return; }
            if(!ConfirmReset("Reload and discard edits?",
                "Reload "+Path.GetFileName(source)+" from disk?\n\n"+
                "This will discard all outline and paint edits for this image, including saved edits. "+
                (Mixed?"Only this design will be reset.\n\n":"All settings and the output path will return to their defaults.\n\n")+
                "The original image, existing sheets and other stickers' edits will stay unchanged.",
                MessageBoxIcon.Warning))return;

            var job=DefaultJob(source);
            ReadLoadedEdge(job);
            if(Mixed)UsePage(job);
            var clock=Stopwatch.StartNew();
            var previous=status.Text;
            int previousProgress=progress.Value;
            cancelSource=new CancellationTokenSource();
            var token=cancelSource.Token;
            SetBusy(true);
            status.Text="Reloading artwork…";progress.Value=250;
            try {
                // Bypass both the preview cache and the worker's decoded image
                // cache, even for a replacement with the same timestamp and size.
                var key=job.Key(true);
                var fresh=await Task.Run(delegate {
                    token.ThrowIfCancellationRequested();
                    Engine.Shutdown();
                    return Engine.Run(job,key,token,delegate{},true);
                },token);
                token.ThrowIfCancellationRequested();
                if(job.Key(true)!=key)throw new IOException("The image changed while reloading. Try again.");
                // Commit only after the fresh image and default cuts are ready.
                editStore.Discard(source,job.border,job.aggression);
                ClearQueue();
                sheetResult=null;
                savedSheets.Forget(source);
                if(Mixed)LoadDesign(job);else {RestoreSettings(job);AutoPath();}
                SetSheetMode(false);
                stickerResult=fresh;
                ShowResult(fresh);
                progress.Value=1000;
                Write("Reloaded "+Path.GetFileName(source)+" and discarded its edits.");
                Write(String.Format("Preview generated in {0:0.0} ms",clock.Elapsed.TotalMilliseconds));
            } catch(OperationCanceledException) {
                status.Text=previous;progress.Value=previousProgress;
                Write("Reload canceled.");
            } catch(Exception ex) {
                status.Text=previous;progress.Value=previousProgress;
                Write("Could not reload "+Path.GetFileName(source)+". "+ex.Message);
            } finally {
                cancelSource.Dispose();cancelSource=null;SetBusy(false);
                if(closing)BeginInvoke((Action)Close);
                else if(pending)ArmPreview(15);
            }
        }
        void AutoPath() {
            editing=true;
            try {
                chosenOutput=false;
                if(Mixed)output.Text=Engine.FreeName(Path.Combine(Path.GetDirectoryName(designs[0].source),"Mixed-Sheet.studio3"),proof.Checked);
                else if(multiple!=null) output.Text=Path.Combine(Path.GetDirectoryName(multiple[0]),"Sticker Sheets");
                else if(InputText.Length==0) output.Clear();
                else if(Directory.Exists(InputText)) output.Text=Path.Combine(Path.GetFullPath(InputText),"Sticker Sheets");
                else {
                    string src=Path.GetFullPath(InputText);
                    output.Text=Engine.FreeName(Engine.Suggested(src,Path.GetDirectoryName(src)),proof.Checked);
                }
            } catch(Exception) {output.Clear();}
            finally {editing=false;}
        }
        void SetInput(string[] paths) {
            if(paths==null || paths.Length==0) return;
            if(Busy && !previewing)cancelSource.Cancel();
            try {
                paths=paths.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                if(paths.Length>1 && paths.Any(p=>!Engine.IsInput(p)||!File.Exists(p)))
                    throw new ArgumentException("Choose PNG, WebP or JPEG files or one folder.");
                editing=true;
                ClearMix();
                CaptureImportEdge();
                multiple=paths.Length>1?paths:null;
                input.Text=multiple==null?paths[0]:paths.Length+" images selected  •  "+Path.GetFileName(paths[0])+" and "+(paths.Length-1)+" more";
                input.SelectionStart=input.TextLength;input.ScrollToCaret();
                AutoPath(); NewInput();
                if(multiple!=null) Write("Preview uses the first image. Save sheet and Print and Cut prepare one project per image.");
            } catch(Exception ex) {Write(ex.Message);}
            finally {editing=false;}
        }
        void PickFile(object sender,EventArgs args) {
            previewDelay.Stop();
            bool batchSelection=(Control.ModifierKeys & Keys.Shift)!=0;
            using(var dlg=new OpenFileDialog{Title=batchSelection?"Choose images for separate sheets":"Choose sticker artwork",Filter=Engine.ArtworkFilter,Multiselect=true}) {
                if(File.Exists(InputText))dlg.InitialDirectory=Path.GetDirectoryName(Path.GetFullPath(InputText));
                if(dlg.ShowDialog(this)==DialogResult.OK)OpenArtwork(dlg.FileNames,batchSelection);
                else if(pending)ArmPreview(15);
            }
        }
        static string ChooseDirectory(string title,string initial) {
            using(var dlg=new FolderBrowserDialog{Description=title,ShowNewFolderButton=true}) {
                if(Directory.Exists(initial)) dlg.SelectedPath=initial;
                return dlg.ShowDialog()==DialogResult.OK?dlg.SelectedPath:null;
            }
        }
        void PickFolder(object sender,EventArgs args) {
            var dir=ChooseDirectory("Choose a folder of PNG, WebP or JPEG images",InputText);
            if(dir!=null)SetInput(new[]{dir});
        }
        void PickOutput(object sender,EventArgs args) {
            if(Batch) {
                string dir=ChooseDirectory("Save sticker sheets in this folder",OutputText);
                if(dir!=null)output.Text=dir;
            } else {
                using(var dlg=new SaveFileDialog{Title="Choose a project name",DefaultExt="studio3",AddExtension=true,
                      OverwritePrompt=false,Filter="Silhouette Studio project (*.studio3)|*.studio3"}) {
                    try {
                        dlg.FileName=Path.GetFileName(OutputText);
                        var dir=Path.GetDirectoryName(OutputText);
                        if(Directory.Exists(dir)) dlg.InitialDirectory=dir;
                    } catch(ArgumentException) {}
                    if(dlg.ShowDialog(this)==DialogResult.OK)output.Text=Engine.FreeName(dlg.FileName,proof.Checked);
                }
            }
        }
        void OpenOutput(bool folder) {
            if(String.IsNullOrEmpty(lastSaved))return;
            try {
                string path=folder?Path.GetDirectoryName(lastSaved):lastSaved;
                if(!folder && !File.Exists(path))throw new FileNotFoundException("The saved sheet has moved.");
                Process.Start(new ProcessStartInfo(path){UseShellExecute=true});
            } catch(Exception ex){Write("Could not open the last result. "+ex.Message);}
        }
        void Stop(object sender,EventArgs args) {
            ClearQueue();
            if(cancelSource==null) return;
            cancel.Enabled=false;cancelSource.Cancel();status.Text="Stopping…";
        }
        void ShowResult(Result result) {
            bool single=result.sheet==null;
            bool changed=current!=result;
            surface.Single=single;
            if(changed)surface.ShowImage(single?result.detail:result.sheet);
            current=result;
            surface.Cursor=Cursors.Default;
            UpdateSummary(result);
            if(changed)surface.Update();
            if(result.design!=null && result.design.stickers!=null)Write(MixSummary(result.design));
            else Write(result.info.Summary());
            if(single && result.info.removed_white_pixels>0)
                Write(String.Format("Edge Detection cleared {0:N0} pixels.",result.info.removed_white_pixels));
            if(result.info.missing_insets>0)Write(result.info.SpacingHint());
            if(result.design!=null && result.design.stickers==null && result.design.edits.Length>0) {
                int count=result.design.edits.Count(m=>!m.guard && (
                    (result.design.draw_red && m.line!=Role.Outer) || (result.design.draw_blue && m.line!=Role.Inner)));
                if(count!=0)Write(count+(count==1?" outline adjustment applied.":" outline adjustments applied."));
                if(count<result.design.edits.Count(m=>!m.guard)) Write("Edits for hidden lines are preserved.");
            }
        }
        // Single and batch inputs share their import mode. Each mixed design
        // carries its own mode in Job.border and restores it on selection.
        string loadedEdge="none";
        int loadedAggression=50;
        readonly Dictionary<string,Tuple<string,int>> batchEdges=new Dictionary<string,Tuple<string,int>>(StringComparer.OrdinalIgnoreCase);
        string EdgeForNewFiles {get{return MakerSettings.EdgeModes[edge.SelectedIndex];}}
        void CaptureImportEdge() {
            loadedEdge=EdgeForNewFiles;loadedAggression=AggressionForNewFiles;
            batchEdges.Clear();
        }
        void ReadLoadedEdge(Job item) {
            Tuple<string,int> saved;
            if(Batch && batchEdges.TryGetValue(item.source,out saved)) {
                item.border=saved.Item1;item.aggression=saved.Item2;
            } else {
                item.border=loadedEdge;item.aggression=loadedAggression;
            }
        }
        Job NewJob(string source) {
            var item=new Job {source=source,trim=trim.Thousandths,size=size.Value,inner=inner.Thousandths,outer=outer.Thousandths,
                gap=gap.Thousandths,join=join.Value,
                blue=blue.Select(b=>(int)b.Value).ToArray(),red=red.Select(b=>(int)b.Value).ToArray(),
                paper=CurrentPaper,registration=CurrentRegistration,
                draw_perimeter=perimeter.Checked,draw_dot=dot.Checked,
                draw_blue=drawBlue.Checked,draw_red=drawRed.Checked,smoothness=(int)smooth.Value};
            ReadLoadedEdge(item);
            item.edits=editStore.Get(source,item.border,item.aggression);
            return item;
        }
        enum NextStep {Save, Studio, Preview}
        readonly SavedSheets savedSheets=new SavedSheets();
        async void SaveSheets(NextStep next) {
            if(Busy) return;
            if(InputText.Length==0) PickFile(this,EventArgs.Empty);
            if(Busy || InputText.Length==0) return;
            RefreshRegistration();
            var watch=Stopwatch.StartNew();
            if(OutputText.Length==0)AutoPath();
            string[] list;
            bool batch=Batch;
            string dest=OutputText;
            try {
                list=next==NextStep.Studio?new[]{SelectedSource()}:multiple??Engine.Scan(InputText);
                if(batch && next==NextStep.Studio)Write("Opening the current image only. Use Save sheet to export the whole batch.");
                if(size.Value<=2*(inner.Value+outer.Value))
                    throw new ArgumentException("Increase overall size or reduce the two outline offsets.");
                {
                    if(!batch && !chosenOutput && !Mixed)dest=Engine.Suggested(list[0],Path.GetDirectoryName(list[0]));
                    if(String.IsNullOrWhiteSpace(dest))throw new IOException("Choose an output path.");
                    dest=Path.GetFullPath(dest);
                    if(batch && File.Exists(dest))throw new IOException("Choose an output folder for a batch.");
                    if(!batch && !dest.EndsWith(".studio3",StringComparison.OrdinalIgnoreCase)) {
                        if(Directory.Exists(dest))dest=Engine.Suggested(list[0],dest);
                        else if(!Path.HasExtension(dest))dest+=".studio3";
                        else throw new IOException("Choose a .studio3 output file.");
                    }
                }
            } catch(Exception ex) {
                Write(ex.Message);status.Text="Check settings";return;
            }
            var ready=new List<string>();
            int saved=0,failed=0;
            bool reused=false,restorePreview=false;
            cancelSource=new CancellationTokenSource();
            CancellationToken token=cancelSource.Token;
            SetBusy(true);progress.Value=0;
            try {
                for(int i=0;i<list.Length;i++) {
                    token.ThrowIfCancellationRequested();
                    string source=list[i];
                    string label=list.Length>1?String.Format("[{0}/{1}] ",i+1,list.Length):"";
                    Write(label+"Processing "+Path.GetFileName(source));
                    try {
                        Job job=SheetJob(source);
                        string key=job.Key();
                        job.balance=job.stickers==null && !job.manual && (next==NextStep.Preview ||
                            (sheetResult!=null && sheetResult.Matches(key,true)));
                        string path=batch?Engine.Suggested(source,dest):dest;
                        string existing=next==NextStep.Save?null:savedSheets.Find(job,key,path);
                        // Use a free pair of filenames when the rear changes or is cleared.
                        bool pair=next!=NextStep.Studio && RearOutput;
                        // Print and Cut normally performs a final packing pass.
                        // Once backs have been assigned, keep their exact front
                        // positions, including a fast auto-fill preview.
                        if(pair && job.balance && rearPlan!=null && rearPlan.Copies.Length!=0 &&
                            sheetResult!=null && sheetResult.key==key && sheetResult.project!=null)
                            job.balance=sheetResult.design.balance;
                        if(pair || (existing!=null && File.Exists(Engine.RearPath(existing))))existing=null;
                        if(existing!=null) {
                            lastSaved=existing;
                            ready.Add(existing);
                            Write("Reusing "+existing);
                            if(!batch) {
                                editing=true;output.Text=existing;editing=false;
                                output.SelectionStart=output.TextLength;output.ScrollToCaret();
                            }
                            progress.Value=(int)(1000.0*(i+1)/list.Length);
                            status.Text="Sheet ready";
                            continue;
                        }
                        // Suspend a queued settings change while Save generates
                        // the same preview. Resume it if no replacement arrives.
                        if(pending){restorePreview=true;ClearQueue();}
                        Result result=sheetResult;
                        Write(Job.PageLabel(job.paper)+"   \u00b7   "+
                            (job.registration=="none"?"No registration marks":job.registration=="classic"?"3 registration marks":"4 registration marks"));
                        var inputs=job.stickers??new[]{job};
                        Write("Red Cut 1  "+(inputs.Any(d=>d.draw_red) || job.draw_perimeter?String.Join(" / ",job.red):"off")+
                            "     Blue Cut 2  "+(inputs.Any(d=>d.draw_blue)?String.Join(" / ",job.blue):"off")+"     (force / speed / passes)");
                        Write("Sheet perimeter "+(job.draw_perimeter?"on":"off")+"     Alignment dot "+(job.draw_dot?"on":"off"));
                        reused=result!=null && result.project!=null && result.Matches(key,job.balance);
                        if(!reused) {
                            // Keep the last verified bitmap and layout throughout
                            // generation. Only ShowResult swaps in the new sheet.
                            if(current==null)surface.Single=false;
                            surface.Cursor=Cursors.WaitCursor;
                            status.Text="Preparing sheet…";

                            int index=i,stage=0;
                            bool building=true;
                            var report=new Progress<string>(delegate(string name){
                                if(!building || cancelSource==null || cancelSource.Token!=token || token.IsCancellationRequested)return;
                                stage=Math.Min(6,stage+1);
                                progress.Value=Math.Min(999,(int)(1000.0*(index+stage/7.0)/list.Length));
                                status.Text=name+"…";
                                if(list.Length==1)Write(name+"…");
                            });
                            try {
                                result=await Task.Run(()=> Engine.Run(job,key,token,((IProgress<string>)report).Report),token);
                            } finally {building=false;}
                            token.ThrowIfCancellationRequested();
                            RememberLayout(result);key=result.key;
                            sheetResult=result;
                        }
                        SetSheetMode(true);ShowResult(result);
                        restorePreview=false;
                        {
                            bool savePreview=proof.Checked;
                            string warning=null;
                            token.ThrowIfCancellationRequested();
                            status.Text="Saving…";
                            lastSaved=await Task.Run(()=>Engine.Save(result,path,savePreview,out warning));
                            if(pair) {
                                Write("Saved front "+lastSaved);
                                await SaveRear(result,lastSaved,token);
                            }
                            savedSheets.Remember(result.design,key,path,lastSaved,result.project);
                            ready.Add(lastSaved);
                            saved++;
                            Write("Saved "+lastSaved);
                            if(warning!=null)Write(warning);
                            if(!batch) {
                                editing=true;output.Text=lastSaved;editing=false;
                                output.SelectionStart=output.Text.Length;output.ScrollToCaret();
                            }
                            status.Text=result.info.copies+" per sheet   \u00b7   "+Job.PageLabel(result.design.paper);
                        }
                    } catch(Exception ex) {
                        token.ThrowIfCancellationRequested();
                        failed++;Write("Could not finish "+Path.GetFileName(source)+". "+ex.Message);
                        status.Text="Check processing log";
                    }
                    progress.Value=(int)(1000.0*(i+1)/list.Length);
                }
                if(failed!=0) progress.Value=0;
                Write(String.Format("{0} saved   •   {1} reused   •   {2} skipped   •   {3:0.0} s",saved,ready.Count-saved,failed,watch.Elapsed.TotalSeconds));
                token.ThrowIfCancellationRequested();
                if(ready.Count>0 && next!=NextStep.Save) {
                    try {
                        if(next==NextStep.Studio) {
                            StudioLauncher.Open(ready[0]);
                            Write("Opening in Silhouette Studio   ·   "+Path.GetFileName(ready[0]));
                        } else {
                            await CompanionLauncher.Open(ready);
                            Write("Opened Sticker Print and Cut   ·   Ready for review");
                        }
                    } catch(Exception ex) {
                        status.Text="Sheet saved   ·   Could not open";
                        Write("Your project is saved. "+ex.Message);
                        MessageBox.Show(this,ex.Message+"\n\nYour project is saved at\n"+ready[0],
                            next==NextStep.Studio?"Cannot open Silhouette Studio":"Cannot open Sticker Print and Cut",
                            MessageBoxButtons.OK,MessageBoxIcon.Warning);
                    }
                }
            } catch(OperationCanceledException) {
                Write("Canceled. "+saved+" project(s) already saved.");progress.Value=0;status.Text="Canceled";
            } catch(Exception ex) {
                Write("Could not finish. "+ex.Message);progress.Value=0;status.Text="Check processing log";
            } finally {
                cancelSource.Dispose();cancelSource=null;SetBusy(false);
                surface.Cursor=current==null?Cursors.Hand:Cursors.Default;
                if(closing) BeginInvoke((Action)Close);
                else if(restorePreview)InvalidateResult();
            }
        }
    }
}
