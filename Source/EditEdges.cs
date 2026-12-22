using System;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace StickerSheet {
    internal sealed partial class EditDialog {
        readonly Panel edgeBar=new Panel {BackColor=Color.FromArgb(236,241,248)};
        readonly ComboBox edgeMode=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="Edge Detection"};
        AggressionSlider edgeAggression;
        bool bindingEdge,updatingEdge;
        int edgeRevision;

        void BuildEdgeControls() {
            edgeBar.SetBounds(0,91,ClientSize.Width,43);
            edgeBar.Anchor=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
            toolbar.Controls.Add(edgeBar);
            var label=new Label{Text="Edge Detection",TextAlign=ContentAlignment.MiddleLeft};
            var title=new Label{Text="Aggression",TextAlign=ContentAlignment.MiddleLeft};
            var value=new Label();
            edgeMode.Items.AddRange(Job.EdgeLabels);
            edgeAggression=new AggressionSlider(edgeMode,title,value);
            label.SetBounds(12,6,119,30);
            edgeMode.SetBounds(134,8,258,27);
            title.SetBounds(418,6,94,30);
            edgeAggression.SetBounds(514,8,409,29);
            edgeAggression.Anchor=AnchorStyles.Left|AnchorStyles.Top|AnchorStyles.Right;
            value.SetBounds(926,6,40,30);
            value.Anchor=AnchorStyles.Top|AnchorStyles.Right;
            edgeBar.Controls.AddRange(new Control[]{label,edgeMode,title,edgeAggression,value});
            foreach(var c in new Control[]{title,edgeAggression,value})tip.SetToolTip(c,Job.AggressionHelp);
            foreach(var c in new Control[]{label,edgeMode})tip.SetToolTip(c,
                "Preview this sticker from its original image with the current Smoothness. Apply to keep the changes.");
            RestoreEdgeControls();
            edgeMode.SelectedIndexChanged+=EdgeChanged;
            edgeAggression.ValueChanged+=EdgeChanged;
        }
        void RestoreEdgeControls() {
            bindingEdge=true;
            try {
                edgeMode.SelectedIndex=Math.Max(0,Array.IndexOf(Job.EdgeModes,job.border));
                edgeAggression.Value=job.aggression;
            } finally {bindingEdge=false;}
        }
        // Only one worker request at a time. Keep both edge controls usable,
        // collapse slider drags into one undo step and ignore stale responses.
        async void EdgeChanged(object sender,EventArgs e) {
            if(bindingEdge || edgeMode.SelectedIndex<0 || leaving || IsDisposed || onSheet || view.Capture)return;
            edgeRevision++;
            if(Checking)return;
            updatingEdge=checking=true;
            problem=null;activity="Updating sticker edges and smoothing the cut lines.";
            view.Enabled=false;
            foreach(var button in toolbar.Controls.OfType<Button>())button.Enabled=false;
            UpdateState();
            try {
                while(!IsDisposed && !leaving) {
                    int revision=edgeRevision;
                    await Task.Delay(85);
                    if(IsDisposed || leaving)return;
                    if(revision!=edgeRevision || edgeAggression.Capture)continue;
                    var next=job.Copy();
                    next.border=Job.EdgeModes[edgeMode.SelectedIndex];
                    next.aggression=edgeAggression.Value;
                    if(next.border==job.border && next.aggression==job.aggression)break;
                    settings.ReadInto(next);
                    var prior=current.info.crop_px;
                    try {
                        var frame=await Task.Run(()=>RebuildEdges(next,prior));
                        if(IsDisposed || leaving)return;
                        if(revision!=edgeRevision)continue;
                        previous.Push(current);following.Clear();
                        ShowFrame(frame,true);
                    } catch(Exception ex) {
                        if(IsDisposed || leaving)return;
                        if(revision!=edgeRevision)continue;
                        problem=ex.Message;RestoreEdgeControls();
                    }
                    break;
                }
            } finally {
                updatingEdge=false;
                if(!IsDisposed) {
                    foreach(var button in toolbar.Controls.OfType<Button>())button.Enabled=true;
                    EndCheck(false);
                }
            }
        }
        static Result RebuildEdges(Job next,int[] prior) {
            var edits=next.edits;
            next.edits=new MoveEdit[0];
            var scene=Engine.Run(next,next.Key(true),CancellationToken.None,delegate{},true,"editor");
            if(edits.Length==0)return scene;
            next.edits=MapEdits(edits,prior,scene.info.crop_px);
            scene.key=next.Key(true);
            if(next.edits.All(EditView.ArtworkEdit))return scene;
            var fitted=Engine.Run(next,scene.key,CancellationToken.None,delegate{},true,"redraw");
            fitted.detail=scene.detail;
            fitted.info.crop_px=scene.info.crop_px;
            return fitted;
        }
        // Points are normalized to the longest side of the cropped artwork.
        // Preserve their source-pixel locations without changing undo frames.
        static MoveEdit[] MapEdits(MoveEdit[] edits,int[] before,int[] after) {
            if(before==null || after==null || before.SequenceEqual(after))return edits;
            double span=Math.Max(after[2],after[3]), scale=Math.Max(before[2],before[3])/span;
            double left=(before[0]-after[0])/span, top=(before[1]-after[1])/span;
            Func<PaintStroke,PaintStroke> map=s=>new PaintStroke{
                mode=s.mode,r=s.r*scale,xy=s.xy.Select((v,i)=>v*scale+(i%2==0?left:top)).ToArray()};
            return edits.Select(original=>{
                var move=original.Copy();
                if(!move.redraw) {
                    move.x=move.x*scale+left;move.y=move.y*scale+top;
                    move.dx*=scale;move.dy*=scale;move.r*=scale;
                }
                if(move.brush!=null)move.brush=map(move.brush);
                if(move.paint!=null)move.paint=move.paint.Select(map).ToArray();
                return move;
            }).ToArray();
        }
    }
}
