using System;
using System.Drawing;
using System.Windows.Forms;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace StickerSheet {
    internal sealed partial class MainWindow {
        readonly InchNumber trim=new InchNumber();
        readonly Button addSticker=new Button(), backSticker=new Button(), nextSticker=new Button(),
            removeSticker=new Button(), fewer=new Button(), more=new Button(), quantity=new Button(), hardSort=new Button();
        readonly Panel navigation=new Panel(), quantities=new Panel();
        Label designName,dimensionNote;

        // Until quantities are edited, a single input lives in the main controls.
        // Folder and separate-sheet batches retain their automatic fill behavior.
        Job[] designs;
        bool autoFillSingle;
        bool AutomaticSheet {get{return designs==null && (autoFillSingle || Batch);}}
        int selected;
        double[][] poses;
        bool Mixed {get{return designs!=null && designs.Length>1;}}

        readonly ComboBox sheetPicker=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,
            AccessibleName="Sticker on this sheet",IntegralHeight=true,MaxDropDownItems=12};
        readonly Button maximum=new Button(),equalFill=new Button();
        bool loadingPicker;

        void BuildMixControls() {
            int rowWidth=preview.Width-24;
            Place(preview,navigation,12,21,rowWidth,32).Anchor=Wide;
            ButtonAt(navigation,backSticker,"\u2039",0,0,31,delegate{Cycle(-1);},"Previous sticker");
            ButtonAt(navigation,nextSticker,"\u203a",rowWidth-31,0,31,delegate{Cycle(1);},"Next sticker");
            backSticker.AccessibleName="Previous sticker";nextSticker.AccessibleName="Next sticker";
            backSticker.Font=nextSticker.Font=new Font("Segoe UI",12,FontStyle.Bold);
            nextSticker.Anchor=TopRight;
            designName=Caption(navigation,"",35,0,rowWidth-70,30,Ink);
            designName.TextAlign=ContentAlignment.MiddleCenter;designName.AutoEllipsis=true;
            designName.Font=strong;designName.Anchor=Wide;
            ButtonAt(preview,removeSticker,"Remove",edit.Left-92,307,86,delegate{ChangeMix(null,false,-1,0,true,false);},
                "Remove this design and its copies from this sheet. Saved edits are kept.");
            ButtonAt(preview,hardSort,"Hard Sort",edit.Left-92,307,86,delegate{ChangeMix(null,false,-1,0,false,true);},
                "Try many rotations and placement orders while keeping the counts and sheet gap.");
            hardSort.Anchor=removeSticker.Anchor=BottomRight;
            hardSort.ForeColor=Blue;
            Place(preview,quantities,12,21,rowWidth,32).Anchor=Wide;
            Place(quantities,sheetPicker,0,3,rowWidth-292,26,"Choose the design to adjust or edit.").Anchor=Wide;
            sheetPicker.SelectedIndexChanged+=ChooseOnSheet;
            ButtonAt(quantities,fewer,"\u2212",sheetPicker.Right+6,0,32,delegate{RequestCopies(-1);},"Remove one copy");
            ButtonAt(quantities,quantity,"Auto",fewer.Right+6,0,50,SetQuantity,"Set copies per page");
            ButtonAt(quantities,more,"+",quantity.Right+6,0,32,delegate{RequestCopies(1);},"Add one copy");
            ButtonAt(quantities,maximum,"Max",more.Right+6,0,56,delegate{RequestCopies(0,true);},
                "Fit as many of this sticker as possible, keeping the other quantities and sheet gap.");
            ButtonAt(quantities,equalFill,"Equal Fill",maximum.Right+6,0,92,
                delegate{ChangeMix(null,false,-1,0,false,hard:true,equal:true);},
                "Hard Sort, then add equal numbers of each design. Use any last space while keeping the sheet gap.");
            equalFill.ForeColor=Blue;
            foreach(Button b in new[]{fewer,quantity,more,maximum,equalFill})b.Anchor=TopRight;
            quantity.AccessibleName="Copies per page";fewer.AccessibleName="Decrease copies";more.AccessibleName="Increase copies";
            maximum.AccessibleName="Maximum copies of selected sticker";quantity.Font=strong;
            RefreshMix();
        }
        void EnableMix(bool enabled) {
            bool can=InputText.Length>0 && !Batch;
            rearButton.Enabled=enabled;
            addLogo.Enabled=addText.Enabled=enabled && rearVisible && current!=null && !pending;
            navigation.Enabled=removeSticker.Enabled=hardSort.Enabled=enabled && can;
            quantities.Enabled=can && (enabled || counting);
            quantity.Enabled=equalFill.Enabled=enabled;
            addSticker.Enabled=enabled && !Batch;
            DrawCount();
        }
        void ChooseOnSheet(object sender,EventArgs args) {
            int index=sheetPicker.SelectedIndex;
            if(loadingPicker || !sheetMode || !Mixed || index<0 || index==selected || (Busy && !counting))return;
            try {
                designs[selected]=ActiveDesign();
                SelectDesign(index);
            } catch(Exception ex) {
                Write("Cannot switch stickers. "+ex.Message);
                RefreshPicker();
            }
        }
        string[] StickerNames() {
            return designs==null?new[]{Path.GetFileName(InputText)}:
                designs.Select((d,i)=>(i+1)+"  "+Path.GetFileName(d.source)).ToArray();
        }
        void RefreshPicker() {
            if(!sheetMode || Batch || InputText.Length==0)return;
            loadingPicker=true;
            try {
                var names=StickerNames();
                if(!sheetPicker.Items.Cast<string>().SequenceEqual(names)) {
                    sheetPicker.BeginUpdate();
                    try {
                        sheetPicker.Items.Clear();sheetPicker.Items.AddRange(names);
                        sheetPicker.DropDownWidth=Math.Max(sheetPicker.Width,Math.Min(600,
                            names.Max(n=>TextRenderer.MeasureText(n,sheetPicker.Font).Width)+32));
                    } finally {sheetPicker.EndUpdate();}
                }
                if(sheetPicker.SelectedIndex!=selected)sheetPicker.SelectedIndex=selected;
                Tip(sheetPicker,InputText);
            } finally {loadingPicker=false;}
        }
        void RefreshMix() {
            if(dimensionNote==null)return;
            bool mixed=Mixed,showCounts=sheetMode && !rearVisible && InputText.Length>0 && !Batch;
            addLogo.Visible=addText.Visible=rearVisible;
            rearButton.Text=rearVisible?"Front sheet":"Rear Logos";
            tips.SetToolTip(edit,rearVisible?"Edit rear logos, alignment and back cuts.":sheetMode?
                "Select, move and rotate stickers on this sheet.":"Edit the sticker or switch to Sheet or Back.");
            navigation.Visible=removeSticker.Visible=mixed && !sheetMode;
            quantities.Visible=hardSort.Visible=showCounts;
            int top=showCounts || (mixed && !sheetMode)?navigation.Bottom+5:navigation.Top+3;
            int bottom=status.Top-10;
            surface.SetBounds(surface.Left,top,surface.Width,Math.Max(1,bottom-top));
            status.Width=Math.Max(1,(rearVisible?addLogo.Left:mixed || showCounts?hardSort.Left:edit.Left)-status.Left-5);
            if(mixed) {
                designName.Text=(selected+1)+" / "+designs.Length+"   "+Path.GetFileName(designs[selected].source);
                Tip(designName,designs[selected].source);
            }
            RefreshPicker();
            input.ReadOnly=mixed;
            if(mixed) {
                Tip(drawRed,"Red inner cut for this design. Force, speed and passes are shared by all red cuts.");
                Tip(drawBlue,"Blue outer cut for this design. Force, speed and passes are shared by all blue cuts.");
            }
            EnableMix(!Busy);
        }

        void ClearMix() {
            ForgetProject();
            designs=null;selected=0;poses=null;autoFillSingle=false;
        }
        void UsePage(Job item) {
            item.paper=CurrentPaper;item.registration=CurrentRegistration;
            item.gap=gap.Thousandths;item.draw_perimeter=perimeter.Checked;item.draw_dot=dot.Checked;
            item.blue=blue.Select(c=>(int)c.Value).ToArray();item.red=red.Select(c=>(int)c.Value).ToArray();
        }
        void LoadDesign(Job item) {
            bool reading=readingValues;
            readingValues=true;
            try {
                size.Value=item.size;inner.Thousandths=item.inner;outer.Thousandths=item.outer;
                trim.Thousandths=item.trim;join.Value=item.join;smooth.Value=item.smoothness;
                drawRed.Checked=item.draw_red;drawBlue.Checked=item.draw_blue;
            } finally {readingValues=reading;}
        }
        Job ActiveDesign() {
            Job value=NewJob(SelectedSource());
            if(designs!=null) {
                value.count=designs[selected].count;
                value.beforeFill=designs[selected].beforeFill;
            }
            return value;
        }
        List<Job> Snapshot() {
            if(designs==null)return new List<Job>{ActiveDesign()};
            var list=designs.Select(j=>j.Copy()).ToList();
            list[selected]=ActiveDesign();
            foreach(Job item in list) {
                UsePage(item);
                item.edits=editStore.Get(item.source,item.border,item.aggression);
            }
            return list;
        }
        Job Compose(IList<Job> list,double[][] previous,bool hard) {
            Job sheet=list[0].Copy();
            sheet.stickers=list.ToArray();
            sheet.previous=previous;sheet.hard=hard;
            return sheet;
        }
        Job SheetJob(string source) {
            if(AutomaticSheet)return RespectPlacement(NewJob(source));
            if(designs==null)return RespectPlacement(Compose(new[]{NewJob(source)},poses,false));
            var job=Compose(Snapshot(),poses,false);
            // When paper or outlines change, only copies added by automatic
            // filling may be released. Exact trials never carry this hint.
            if(job.stickers.Any(d=>d.beforeFill.HasValue))
                job.minimum_counts=job.stickers.Select(d=>d.beforeFill??d.count).ToArray();
            return RespectPlacement(job);
        }
        static string MixSummary(Job job) {
            return job.stickers.Sum(d=>d.count)+" per sheet   \u00b7   "+
                String.Join(", ",job.stickers.Select(d=>d.count+" \u00d7 "+Path.GetFileName(d.source)));
        }
        void RememberLayout(Result result) {
            if(result.design.balance && !result.info.balanced)
                throw new InvalidDataException("The sheet was not checked for spare room.");
            if(result.info.balanced)result.design.balance=true;
            if(result.design.stickers!=null) {
                if(result.design.balance)AcceptQuantities(result);
                result.design.previous=result.info.placements;
                result.design.hard=false;
                result.key=result.design.Key();
                poses=result.info.placements;
                if(result.design.balance)designs=result.design.stickers.ToArray();
            }
            FollowFrontLayout(result);
        }
        void SelectDesign(int index) {
            selected=index;
            loadedEdge=designs[selected].border;
            loadedAggression=designs[selected].aggression;
            editing=true;
            try {
                input.Text=designs[selected].source;
                input.SelectionStart=input.TextLength;input.ScrollToCaret();
                LoadDesign(designs[selected]);
            } finally {editing=false;}
            RefreshMix();
        }
        void Cycle(int direction) {
            if(Busy || sheetMode || !Mixed)return;
            try {
                designs[selected]=ActiveDesign();
                SelectDesign((selected+direction+designs.Length)%designs.Length);
                NewInput();
            } catch(Exception ex){Write("Cannot switch stickers. "+ex.Message);}
        }
        void SetQuantity(object sender,EventArgs args) {
            if(Busy || Batch || InputText.Length==0)return;
            previewDelay.Stop();
            using(var form=new Form {Text="Copies per sheet",Font=body,FormBorderStyle=FormBorderStyle.FixedDialog,
                MinimizeBox=false,MaximizeBox=false,ShowInTaskbar=false,StartPosition=FormStartPosition.CenterParent,
                AutoScaleMode=AutoScaleMode.Dpi,AutoScaleDimensions=new SizeF(96,96),ClientSize=new Size(322,131)}) {
                var name=Caption(form,Path.GetFileName(InputText),14,9,296,24,Ink);
                name.AutoEllipsis=true;
                Caption(form,"Copies",14,43,64,26,Sub);
                var value=Place(form,new NumericUpDown {Minimum=1,Maximum=4096,
                    Value=Math.Max(1,CurrentCount(selected)),AccessibleName="Copies per sheet"},85,43,91,26);
                var apply=new Button {DialogResult=DialogResult.OK};
                var stop=new Button {DialogResult=DialogResult.Cancel};
                var auto=new Button {DialogResult=DialogResult.Retry};
                ButtonAt(form,apply,"Apply",145,87,78,delegate{});
                ButtonAt(form,stop,"Cancel",230,87,78,delegate{});
                ButtonAt(form,auto,"Auto-fill",14,87,91,delegate{});
                auto.Visible=!Mixed;
                form.AcceptButton=apply;form.CancelButton=stop;
                form.Shown+=delegate {value.Focus();value.Select(0,value.Text.Length);};
                var answer=form.ShowDialog(this);
                if(answer==DialogResult.OK)ChangeMix(null,false,(int)value.Value,0,false,false);
                else if(answer==DialogResult.Retry && !Mixed)EnableAutoFill();
                else if(pending)ArmPreview(15);
            }
        }
        void EnableAutoFill() {
            designs=null;poses=null;selected=0;autoFillSingle=true;
            ReleaseLayout();RefreshMix();InvalidateResult();Write("Automatic fill enabled.");
        }
        void PickMore(object sender,EventArgs e) {
            if(Busy || Batch)return;
            previewDelay.Stop();
            using(var dlg=new OpenFileDialog{Title="Add stickers to this sheet",
                Filter=Engine.ArtworkFilter,Multiselect=true}) {
                if(File.Exists(InputText))dlg.InitialDirectory=Path.GetDirectoryName(Path.GetFullPath(InputText));
                if(dlg.ShowDialog(this)==DialogResult.OK) {
                    if(InputText.Length==0)OpenArtwork(dlg.FileNames,false);
                    else ChangeMix(dlg.FileNames,false,-1,0,false,false);
                } else if(pending)ArmPreview(15);
            }
        }
        void OpenArtwork(string[] paths,bool batchSelection) {
            if(paths==null || paths.Length==0)return;
            paths=paths.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if(paths.Length==1 || batchSelection){SetInput(paths);return;}
            if(Busy && previewing) {
                // An automatic preview can finish while a file dialog is open.
                // Let it release the worker before starting a new sheet.
                queuedArtwork=paths;
                cancelSource.Cancel();
                return;
            }
            ChangeMix(paths,true,-1,0,false,false);
        }
        string[] queuedArtwork;
        void ResumeOpen() {
            var paths=queuedArtwork;queuedArtwork=null;
            if(paths!=null && !closing)OpenArtwork(paths,false);
        }

        int AppendArtwork(List<Job> list,string raw,bool replace) {
            string file=Path.GetFullPath(raw);
            if(!File.Exists(file) || !Engine.IsInput(file))throw new IOException("Choose PNG, WebP or JPEG images.");
            int index=list.FindIndex(d=>String.Equals(d.source,file,StringComparison.OrdinalIgnoreCase));
            if(index>=0) {list[index].count++;list[index].beforeFill=null;return index;}
            // A new design needs a place even after the last preview filled
            // the page. Release only automatic copies on this private trial.
            foreach(var d in list)if(d.beforeFill.HasValue) {
                d.count=d.beforeFill.Value;d.beforeFill=null;
            }
            var item=replace && list.Count==0?NewJob(file):DefaultJob(file);
            item.border=EdgeForNewFiles;item.aggression=AggressionForNewFiles;
            UsePage(item);
            item.edits=editStore.Get(file,item.border,item.aggression);
            list.Add(item);
            return list.Count-1;
        }
        async Task<Result> Trial(Job job,bool withSheet,CancellationToken token) {
            string key=job.Key();
            IProgress<string> report=new Progress<string>(delegate(string phase) {
                if(cancelSource==null || cancelSource.Token!=token || token.IsCancellationRequested)return;
                progress.Value=Math.Min(920,progress.Value+80);
                if(phase.StartsWith("Hard sort")) {
                    Write(phase+".");status.Text="Hard sorting\u2026";
                } else if(phase.StartsWith("Balancing")) {
                    Write(phase+".");status.Text="Filling sheet\u2026";
                } else status.Text=phase;
            });
            var test=await Task.Run(()=>Engine.Run(job,key,token,report.Report,false,withSheet?"sheet":"layout"),token);
            token.ThrowIfCancellationRequested();
            if(job.stickers!=null && !job.balance && !PlacementCounts(test).SequenceEqual(job.stickers.Select(d=>d.count)))
                throw new InvalidDataException("The sheet did not contain the requested copies.");
            return test;
        }
        // All changes are made to a private candidate. A failed pack, a
        // canceled sort or an unreadable image leaves the live layout alone.
        async void ChangeMix(string[] paths,bool replace,int exact,int delta,bool remove,bool hard,bool equal=false) {
            if(Busy || (!replace && (Batch || InputText.Length==0)))return;
            RefreshRegistration();
            bool restorePending=pending;
            int oldProgress=progress.Value;
            ClearQueue();
            cancelSource=new CancellationTokenSource();
            var token=cancelSource.Token;
            SetBusy(true);
            status.Text=hard?"Hard sorting\u2026":"Checking fit\u2026";
            progress.Value=60;
            try {
                var list=replace?new List<Job>():Snapshot();
                var prior=replace?null:poses;
                int index=replace?0:selected;
                bool wasMixed=Mixed;
                if(paths!=null) {
                    // Selection is tried as a group for speed. If it overflows,
                    // replay one file at a time so a rejected item never removes
                    // an earlier valid addition from the same picker selection.
                    foreach(string raw in paths)index=AppendArtwork(list,raw,replace);
                    if(replace)index=0;
                } else if(remove) {
                    if(list.Count<2)throw new IOException("Keep at least one design.");
                    int removed=index;
                    list.RemoveAt(index);
                    index=Math.Min(index,list.Count-1);
                    if(prior!=null)prior=prior.Where(p=>p[0]!=removed).Select(p=>{
                        var row=(double[])p.Clone();
                        if(row[0]>removed)row[0]--;
                        return row;
                    }).ToArray();
                } else {
                    if(AutomaticSheet && exact<0) {
                        // Auto has no explicit quantity until the normal sheet
                        // has been packed. Start +/- from that actual count.
                        var first=list[0];
                        try {
                            var auto=sheetResult!=null && sheetResult.key==RespectPlacement(first.Copy()).Key() ? sheetResult :
                                await Trial(first,true,token);
                            first.count=auto.info.copies;
                            if(equal)first.beforeFill=1;
                            prior=auto.info.placements;
                        } catch(IOException ex) {
                            if(!ex.Message.StartsWith("No copy fits") || delta<0)throw;
                            // A diagonal fit may be possible even when no quarter turn works.
                            first.count=hard?1:0;
                        }
                    }
                    list[index].count=exact>0?exact:list[index].count+delta;
                    if(exact>0 || delta!=0)list[index].beforeFill=null;
                    if(list[index].count<1)throw new IOException("One copy remains. Use Remove to drop a design.");
                }
                bool showSheet=hard || (!replace && paths==null && sheetMode);
                var candidate=Compose(list,prior,hard);
                candidate.balance=equal;
                if(equal)Write("Equal Fill is sorting "+list.Sum(d=>d.count)+" existing copies before filling the sheet.");
                Result result=null;
                try {
                    result=await Trial(candidate,showSheet,token);
                } catch(IOException) {
                    if(paths==null || paths.Length<2)throw;
                }
                if(result==null) {
                    token.ThrowIfCancellationRequested();
                    list=replace?new List<Job>():Snapshot();
                    result=null;
                    foreach(string path in paths) {
                        token.ThrowIfCancellationRequested();
                        var trialList=list.Select(d=>d.Copy()).ToList();
                        try {
                            int added=AppendArtwork(trialList,path,replace);
                            var trial=Compose(trialList,prior,false);
                            var tested=await Trial(trial,false,token);
                            prior=tested.info.placements;
                            result=tested;candidate=trial;
                            index=replace?0:added;
                            list=trialList;
                        } catch(IOException ex) {
                            token.ThrowIfCancellationRequested();
                            Write("Skipped "+Path.GetFileName(path)+". "+ex.Message);
                        }
                    }
                    if(result==null)throw new IOException("No new stickers could be placed.");
                }
                token.ThrowIfCancellationRequested();
                if(replace)ForgetProject();else ReleaseLayout();
                RememberLayout(result);
                designs=list.ToArray();
                multiple=null;
                SelectDesign(index);
                if(replace || (!chosenOutput && (Mixed!=wasMixed || remove)))AutoPath();
                sheetResult=showSheet?result:null;
                surface.HasInput=true;
                restorePending=false;
                if(showSheet) {
                    SetSheetMode(true);ShowResult(result);progress.Value=1000;
                } else {
                    Write(MixSummary(candidate));
                    if(!replace && paths==null && !remove && current!=null && current.sheet==null &&
                       current.key==designs[selected].Key(true)) {
                        UpdateSummary(current);progress.Value=1000;
                    } else NewInput();
                }
            } catch(OperationCanceledException) {
                status.Text="Canceled";progress.Value=oldProgress;
                Write("Canceled. The previous copies and positions were kept.");
            } catch(Exception ex) {
                status.Text="Unchanged \u00b7 see log";progress.Value=oldProgress;
                Write(ex.Message+" The previous sheet and quantities were kept.");
            } finally {
                cancelSource.Dispose();cancelSource=null;SetBusy(false);
                if(closing)BeginInvoke((Action)Close);
                else if(restorePending)InvalidateResult();
                else if(pending)ArmPreview(15);
            }
        }
    }
}
