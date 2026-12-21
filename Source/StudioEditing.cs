using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace StickerSheet {
    internal sealed partial class ProofWindow {
        Button editLines,savedPreview;
        sealed class PreviewPanel : Panel {
            internal Action<Control> ArrangeTools;
            protected override void OnLayout(LayoutEventArgs e) {
                // Bottom anchoring must finish before changing horizontal spacing.
                base.OnLayout(e);
                if(ArrangeTools!=null)ArrangeTools(this);
            }
        }
        void AddLineEditing(PreviewPanel view) {
            editLines=Clicker(view,"Edit lines...",14,view.ClientSize.Height-36,96,EditStudioLines,
                "Edit individual cut colors or detect inner and outer lines (Ctrl+E). Changes stay in this tab.",
                AnchorStyles.Bottom|AnchorStyles.Left);
            editLines.Font=strong;editLines.ForeColor=Color.FromArgb(30,96,164);
            editLines.Enabled=false;
            savedPreview=Clicker(view,"Saved preview",138,view.ClientSize.Height-36,116,ShowSavedPreview,
                "See Studio's original thumbnail. It may contain old colors and use a different scale.",
                AnchorStyles.Bottom|AnchorStyles.Left);
            savedPreview.Visible=false;
            view.ArrangeTools=ArrangePreviewTools;
            ArrangePreviewTools(view);
        }
        bool arrangingLayers;
        void ArrangePreviewTools(Control view) {
            if(arrangingLayers)return;
            arrangingLayers=true;
            try {
                // Some Studio imports offer only a saved thumbnail. Leave Art
                // in its usual spot, and count only the controls in this row.
                bool studio=active!=null && active.studioOnly && active.HasLines;
                bool saved=studio && active.SavedImage!=null;
                bool dot=!studio || active.dot;
                int normalDot=savedPreview.Width, normalMarks=(141*editLines.Width+48)/96;
                int available=view.ClientSize.Width-editLines.Width-artVisible.Width-redVisible.Width-blueVisible.Width
                    -(saved?savedPreview.Width:0);
                int spaces=6+(saved?1:0)+(dot?1:0);
                bool compact=saved && dot && available-normalDot-normalMarks<spaces*viewTitle.Left/2;
                dotVisible.Text=compact?"Dot":"Alignment dot";
                marksVisible.Text=compact?"Marks":"Registration marks";
                dotVisible.Width=compact?editLines.Width*55/96:normalDot;
                marksVisible.Width=compact?editLines.Width*75/96:normalMarks;
                int spare=available-(dot?dotVisible.Width:0)-marksVisible.Width;
                int gap=Math.Max(0,Math.Min(viewTitle.Left*2,spare/spaces));
                editLines.Left=Math.Min(viewTitle.Left,gap);
                savedPreview.Left=editLines.Right+gap;
                dotVisible.Left=saved?savedPreview.Right+gap:savedPreview.Left;
                marksVisible.Left=dot?dotVisible.Right+gap:dotVisible.Left;
                artVisible.Left=marksVisible.Right+gap;
                redVisible.Left=artVisible.Right+gap;
                blueVisible.Left=redVisible.Right+gap;
            } finally {arrangingLayers=false;}
        }
        void ShowSavedPreview() {
            if(settingsOpen || active==null || active.SavedImage==null || selected.Request!=null)return;
            settingsOpen=true;EnableCuts();
            try {
                using(var dialog=new Form{Text="Studio's saved preview",ShowIcon=false,ShowInTaskbar=false,
                    StartPosition=FormStartPosition.CenterParent,ClientSize=new Size(660,686)}) {
                    var image=new PictureBox{Dock=DockStyle.Fill,BackColor=Color.White,
                        Image=active.SavedImage,SizeMode=PictureBoxSizeMode.Zoom};
                    dialog.Controls.Add(image);
                    dialog.Controls.Add(new Label{Dock=DockStyle.Bottom,Height=36,Font=Font,
                        Text="Original Studio image. Your cut assignments appear on the main preview.",
                        TextAlign=ContentAlignment.MiddleCenter});
                    dialog.ShowDialog(this);
                }
            } finally {FinishDialog();}
        }
        void UpdateLineEditing() {
            if(editLines==null)return;
            bool has=active!=null && active.HasLines;
            bool external=has && active.studioOnly;
            dotVisible.Visible=!external || active.dot;
            savedPreview.Visible=external && active.SavedImage!=null;
            savedPreview.Enabled=has && selected!=null && selected.Request==null && !settingsOpen;
            artVisible.Enabled=active!=null && active.Paper!=null;
            ArrangePreviewTools(editLines.Parent);
            editLines.Enabled=has && selected!=null && selected.Request==null && !settingsOpen && !closed;
        }
        void EditStudioLines() {
            if(settingsOpen || closed || selected==null || selected.Request!=null || active==null || !active.HasLines)return;
            settingsOpen=true;EnableCuts();
            try {
                using(var dialog=new LineEditor(active)) {
                    if(dialog.ShowDialog(this)==DialogResult.OK && !closed)
                        SaveLineChoices(dialog.Colors);
                }
            } catch(Exception ex) {
                MessageBox.Show(this,ex.Message,"Edit cut lines",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            } finally {FinishDialog();}
        }
        void SaveLineChoices(string[] colors) {
            CaptureTab();
            bool hadRed=active.hasRed,hadBlue=active.hasBlue;
            active.ApplyColors(colors);
            selected.Colors=(string[])colors.Clone();
            selected.ColorDigest=active.sha256;
            selected.StudioResult=null;
            // A newly created layer starts visible. Honor an explicit hide
            // on any existing layer.
            if(!hadRed && active.hasRed)selected.ShowRed=true;
            if(!hadBlue && active.hasBlue)selected.ShowBlue=true;
            Bind(selected);
        }
        void StudioNotice() {
            string next;
            if(selected!=null && !String.IsNullOrEmpty(selected.StudioResult))
                next="Studio lines   \u00b7   "+selected.StudioResult;
            else if(!active.HasLines)next="Studio preview   \u00b7   "+active.note;
            else {
                next=active.StudioCut && !marksVisible.Checked?
                    "Studio lines   \u00b7   Show Registration marks to enable cutting.":
                    active.StudioCut?
                    "Studio lines   \u00b7   Choose No color to ignore a line when cutting.":
                    "Studio lines   \u00b7   Edit colors here. Direct cutting requires a supported registered page.";
                if(!active.studio_printable)next+="   Print this artwork in Studio.";
                if(!String.IsNullOrEmpty(active.line_note))next+="   "+active.line_note;
            }
            SetNotice(next);
        }
    }
}
