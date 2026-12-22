using System;
using System.Drawing;
using System.Windows.Forms;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using System.IO;

namespace StickerSheet {
    internal sealed partial class MainWindow {
        readonly Button rearButton=new Button(),addLogo=new Button(),addText=new Button();
        bool rearVisible;
        BackPlan rearPlan;
        WeakReference rearSource;
        string rearKey,rearStatus;
        string manualKey;
        double[][] manualRows;
        // A saved defaults snapshot can predate the first layout. Until it
        // has actual copies, its sheet-wide cut setting controls the handoff.
        bool RearOutput {get{return rearPlan==null?preferences.BackCut:
            rearPlan.Copies.Length==0?rearPlan.Cut:rearPlan.HasOutput;}}
        BackPlan RearState {get{return rearPlan??new BackPlan(preferences);}}
        // Only accepted front layouts advance copy identities. Do this even if
        // the user stays on the front for a sort, removal, or several + clicks.
        // No thumbnails, fitted logos, cut paths or rear pixels are built here.
        void FollowFrontLayout(Result result) {
            if(rearPlan==null || rearPlan.Copies.Length==0 || Batch)return;
            var info=result.info;
            var job=result.design;
            var rows=info.placements;
            var sources=new string[rows.Length];
            var centers=new PointF[rows.Length];
            for(int i=0;i<rows.Length;i++) {
                int d=(int)rows[i][0];
                sources[i]=job.stickers==null?job.source:job.stickers[d].source;
                centers[i]=info.shapes!=null?
                    SheetScene.PlacementCenter(rows[i],info.shapes[d].width,info.shapes[d].height):
                    SheetScene.PlacementCenter(rows[i],info.design_mm[d][0],info.design_mm[d][1]);
            }
            rearPlan=rearPlan.Match(sources,centers);
        }
        partial void ApplyRearDefaults() {
            if(rearPlan==null)return;
            rearPlan.Configure(preferences);
            foreach(var b in rearPlan.Copies) {
                b.Clearance=preferences.RearClearance;b.Tile=preferences.Tiling;
                b.TileAngle=(double)preferences.TileAngle;b.Rotation=preferences.RearRotation;
            }
        }
        void ForgetProject() {
            rearSource=null;rearKey=rearStatus=null;
            rearPlan=null;ReleaseLayout();rearVisible=false;
        }
        void ReleaseLayout(){manualKey=null;manualRows=null;}
        static string GeometryKey(Job job) {
            var members=(job.stickers??new[]{job}).Select(x=>{
                var spec=x.Copy();spec.draw_red=spec.draw_blue=true;
                return new object[]{spec.Key(true),x.count};
            }).ToArray();
            return Job.Serializer().Serialize(new object[]{members,job.paper,job.gap,job.draw_dot});
        }
        Job RespectPlacement(Job job) {
            if(manualRows!=null && manualKey==GeometryKey(job)) {
                job.manual=true;job.previous=manualRows;job.balance=false;job.minimum_counts=null;
            }
            return job;
        }
        void SwitchRear(object sender,EventArgs e) {
            if(Busy)return;
            if(InputText.Length==0)PickFile(this,EventArgs.Empty);
            if(InputText.Length==0 || Busy)return;
            bool back=!rearVisible;
            bool entering=!sheetMode;
            SetSheetMode(true);rearVisible=back;RefreshMix();
            balanceOnEntry=entering && AutomaticSheet && manualRows==null;
            current=null;
            InvalidateResult();ArmPreview(15);
        }
        async void PickRearLogo(object sender,EventArgs e) {
            if(Busy || !rearVisible || current==null || pending)return;
            string source=null,caption=null;
            if(sender==addText) {
                caption=LogoTextDialog.Prompt(this,RearState.Copies);
                if(caption==null)return;
            } else {
                source=RearFiles.Choose(this);
                if(source==null)return;
            }
            if(Busy || pending || current==null || !rearVisible)return;
            cancelSource=new CancellationTokenSource();
            var token=cancelSource.Token;SetBusy(true);
            try {
                using(var scene=new SheetScene(current,RearState)) {
                    var targets=scene.Plan.Copies;
                    var logos=await Task.Run(()=>BackLogo.Prepare(targets,
                        source==null?null:RearFiles.Load(source,token),caption,token),token);
                    token.ThrowIfCancellationRequested();
                    BackLogo.Apply(targets,logos);
                    rearPlan=scene.Plan;
                }
                Write("Updated the backs. Use Edit to adjust individual copies.");
                InvalidateResult();
            } catch(OperationCanceledException){} catch(Exception ex){Write(ex.Message);status.Text="Cannot add this logo";}
            finally {
                cancelSource.Dispose();cancelSource=null;SetBusy(false);
                if(closing)BeginInvoke((Action)Close);else if(pending)ArmPreview(15);
            }
        }
        // The front result fixes the outlines and placement rows. The plan
        // can change in place, so snapshot its values, including logo content.
        static string RearPreviewKey(BackPlan plan) {
            var copies=plan.Copies.Select(c=>new object[]{
                c.Source,c.Anchor.X,c.Anchor.Y,c.Logo==null?null:c.Logo.Id,c.Clearance,c.Tile,c.OmitCut,
                c.LogoScale,c.LogoRotation,c.TileAngle,c.Rotation,c.LogoOffset.X,c.LogoOffset.Y,
                c.CutOffset.X,c.CutOffset.Y
            }).ToArray();
            return Job.Serializer().Serialize(new object[]{plan.Dot,plan.Cut,plan.FlipY,
                plan.Force,plan.Speed,plan.Passes,copies});
        }
        bool CanReuseRear(Result result) {
            return surface.RearImage!=null && rearSource!=null && rearSource.Target==result &&
                rearPlan!=null && rearKey==RearPreviewKey(rearPlan);
        }
        void DisplayRear(Result result,Bitmap page) {
            surface.ShowRearImage(page);surface.Cursor=Cursors.Default;current=result;
            UpdateSummary(result);
            status.Text=rearStatus;
            Tip(status,"Red outlines are guides only. Turn the paper "+(rearPlan.FlipY?"top to bottom.":"left to right."));
        }
        async Task ShowRear(Result result,long stamp,CancellationToken token) {
            using(var scene=new SheetScene(result,RearState)) {
                var page=await Task.Run(()=>scene.Preview(true,120,token),token);
                if(closing || revision!=stamp || !rearVisible || token.IsCancellationRequested) {
                    page.Dispose();token.ThrowIfCancellationRequested();return;
                }
                rearPlan=scene.Plan;
                rearSource=new WeakReference(result);
                rearKey=RearPreviewKey(rearPlan);
                int logos=rearPlan.Copies.Count(c=>c.Logo!=null);
                int strokes=2*rearPlan.CutCount;
                var empty=Enumerable.Range(0,scene.Count).Count(i=>rearPlan.Copies[i].Logo!=null && scene.Fit(i).IsEmpty);
                rearStatus=empty>0?empty+" logo(s) need less clearance in Settings":logos==0 && strokes==0?"Add a logo or edit back cuts":
                    logos+" logos   \u00b7   "+(strokes>0?strokes+" back cuts":"Print only");
                DisplayRear(result,page);
                if(scene.DotOnSticker)Write("Rear alignment dot touches a sticker. Turn off Rear alignment dot in Edit > Back if needed.");
            }
        }
        async Task SaveRear(Result result,string front,CancellationToken token) {
            string path=Engine.RearPath(front);
            using(var scene=new SheetScene(result,RearState)) {
                if(!scene.Plan.HasOutput)return;
                status.Text="Saving rear sheet.";
                await Task.Run(()=>RearFiles.Export(scene,path,front,false,token),token);
                if(!Batch)rearPlan=scene.Plan;
            }
            Write("Saved "+path);
        }
        async Task<SheetScene> OpenScene(CancellationToken token) {
            var job=SheetJob(SelectedSource());
            var key=job.Key();
            var result=sheetResult;
            if(result==null || result.key!=key || result.info.shapes==null) {
                // Use the same automatic fill as the full front preview before
                // assigning logos. Never repack a matching cached layout.
                job.balance=job.stickers==null && !job.manual;
                job.shapes=true;
                result=await Task.Run(()=>Engine.Run(job,key,token,delegate{},false,job.stickers==null?"sheet":"live"),token);
                token.ThrowIfCancellationRequested();
                RememberLayout(result);
                sheetResult=result;
            }
            token.ThrowIfCancellationRequested();
            return new SheetScene(result,RearState);
        }
        async Task CommitScene(SheetScene scene,CancellationToken token) {
            token.ThrowIfCancellationRequested();
            var source=SelectedSource();
            var job=SheetJob(source);
            if(job.Key()!=scene.Result.key)throw new IOException("The front changed. Reopen the editor to refresh the sheet.");
            if(scene.Moved) {
                if(Batch)throw new IOException("Open one sheet to save individual sticker positions.");
                var editor=activeEditor!=null && activeEditor.ReturningToSticker?activeEditor:null;
                if(scene.Count==0) {
                    // Empty is a valid draft, but there is no project to
                    // export. Leave source artwork and saved edits alone.
                    ClearMix();multiple=null;sheetResult=stickerResult=null;
                    editing=true;
                    try {input.Clear();}
                    finally {editing=false;}
                    AutoPath();NewInput();
                    if(editor!=null)editor.RefreshAfterDeletion(new string[0],0,null);
                    Write("Cleared the sheet. Your artwork and saved files are unchanged.");
                    return;
                }
                job=scene.ManualJob(job);
                string key=job.Key();
                var checkedSheet=await Task.Run(()=>Engine.Run(job,key,token,delegate{}),token);
                token.ThrowIfCancellationRequested();
                if(checkedSheet.info.copies!=scene.Count)throw new IOException("Position check failed. No changes were saved.");
                int index=selected;
                Result replacement=null;
                if(scene.Removed) {
                    index=Array.FindIndex(job.stickers,d=>String.Equals(d.source,source,StringComparison.OrdinalIgnoreCase));
                    if(index<0) {
                        index=Math.Min(selected,job.stickers.Length-1);
                        if(editor!=null) {
                            var target=job.stickers[index].Copy();
                            replacement=await Task.Run(()=>Engine.Run(target,target.Key(true),token,delegate{},true,"editor"),token);
                            token.ThrowIfCancellationRequested();
                        }
                    }
                }
                manualKey=GeometryKey(job);manualRows=checkedSheet.info.placements;
                RememberLayout(checkedSheet);sheetResult=checkedSheet;
                if(scene.Removed) {
                    designs=job.stickers.ToArray();
                    SelectDesign(index);
                    if(!chosenOutput)AutoPath();
                    if(editor!=null)editor.RefreshAfterDeletion(StickerNames(),index,replacement);
                }
                Write("Manual positions saved. Hard Sort or a new quantity can rearrange this sheet.");
            } else if(scene.Result.sheet!=null)sheetResult=scene.Result;
            scene.SyncAnchors();rearPlan=scene.Plan.Copy();
            if(sheetMode || scene.Removed){InvalidateResult();previewDelay.Stop();}
        }
        LayoutEditor CreateLayoutEditor(CancellationToken token) {
            return new LayoutEditor(()=>OpenScene(token),scene=>CommitScene(scene,token),token,preferences,
                String.IsNullOrWhiteSpace(OutputText) || Batch?"Sheet":Path.GetFileNameWithoutExtension(OutputText));
        }
    }
}
