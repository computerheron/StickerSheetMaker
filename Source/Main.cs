using System;
using System.Windows.Forms;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Collections.Generic;
using System.Reflection;

[assembly:AssemblyTitle("Sticker Sheet Maker")]
[assembly:AssemblyDescription("Sticker sheets for Silhouette Studio")]
[assembly:AssemblyProduct("Sticker Sheet Maker")]
[assembly:AssemblyVersion("0.9.17.0")]

namespace StickerSheet {
    internal static class Program {
        [STAThread]
        public static void Main(string[] args) {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainWindow(args));
        }
    }
    internal sealed partial class MainWindow : MotionForm {
        static readonly Color Ink=Color.FromArgb(28,44,62), Sub=Color.FromArgb(74,92,112),
            Blue=Color.FromArgb(25,78,195), Red=Color.FromArgb(190,40,46);
        readonly Font body=new Font("Segoe UI",9.5f),
            strong=new Font("Segoe UI Semibold",9.5f), small=new Font("Segoe UI",9f);
        readonly ToolTip tips=new ToolTip {ShowAlways=true,InitialDelay=350, ReshowDelay=100, AutoPopDelay=10000};
        readonly TextBox input=new TextBox(), output=new TextBox(), log=new TextBox();
        readonly ProgressBar progress=new ProgressBar {Maximum=1000,Style=ProgressBarStyle.Continuous};
        readonly GroupBox files=new GroupBox(), dims=new GroupBox(), layout=new GroupBox(), preview=new GroupBox();
        readonly CheckBox proof=new CheckBox {Text="Save a PNG sheet preview",Checked=true};
        readonly ComboBox edge=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="Edge Detection"};
        readonly TrackBar aggression;
        readonly ComboBox pageSize=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="Paper size"},
            markStyle=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="Registration marks"};
        readonly Label sheetSummary;
        readonly System.Windows.Forms.Timer connectionDelay=new System.Windows.Forms.Timer{Interval=350};
        string detectedRegistration="5a",detectionError;
        bool updatingMarks;
        readonly Surface surface=new Surface();
        readonly NumericUpDown size=new NumericUpDown(), join=new NumericUpDown();
        readonly InchNumber inner=new InchNumber(), outer=new InchNumber(), gap=new InchNumber();
        readonly Button defaults=new Button(), reload=new Button(), browse=new Button(), chooseFolder=new Button(), outBrowse=new Button(),
            resetOutput=new Button(), showFolder=new Button(), open=new Button(), cancel=new Button(),
            saveSheet=new Button(), openStudio=new Button(), printCut=new Button();
        readonly Button edit=new Button(), whole=new Button();
        readonly CheckBox drawBlue=new CheckBox {Checked=true}, drawRed=new CheckBox {Checked=true};
        readonly NumericUpDown smooth=new NumericUpDown();
        readonly EditStore editStore=new EditStore();
        readonly GroupBox blueGroup=new GroupBox(),redGroup=new GroupBox();
        readonly NumericUpDown[] blue={new NumericUpDown(),new NumericUpDown(),new NumericUpDown()};
        readonly NumericUpDown[] red={new NumericUpDown(),new NumericUpDown(),new NumericUpDown()};
        readonly CheckBox perimeter=new CheckBox {Text="Cut perimeter",Checked=true},
            dot=new CheckBox {Text="Alignment dot",Checked=true};
        readonly Label status=new Label { TextAlign=ContentAlignment.MiddleLeft, AutoEllipsis=true };
        string[] multiple;
        bool editing, chosenOutput, closing;
        string lastSaved;
        Result current, stickerResult, sheetResult;
        CancellationTokenSource cancelSource;
        bool Busy {get{return cancelSource!=null;}}
        const AnchorStyles TopRight=AnchorStyles.Top|AnchorStyles.Right;
        const AnchorStyles BottomRight=AnchorStyles.Bottom|AnchorStyles.Right;
        const AnchorStyles Wide=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
        const int PreviewExtra=200;

        T Place<T>(Control parent,T control,int x,int y,int w,int h,string tip=null) where T:Control {
            control.Font=body;control.ForeColor=Ink;
            control.SetBounds(x,y,w,h);
            parent.Controls.Add(control);
            if(tip!=null) tips.SetToolTip(control,tip);
            return control;
        }
        void Group(GroupBox g,string text,int x,int y,int w,int h) {
            g.Text=text;Place(this,g,x,y,w,h);g.Font=strong;
        }
        Label Caption(Control parent,string text,int x,int y,int width,int height,Color color) {
            var label=new Label{Text=text,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false};
            Place(parent,label,x,y,width,height);label.ForeColor=color;return label;
        }
        void ButtonAt(Control parent,Button button,string text,int x,int y,int w,EventHandler handler,string tip=null) {
            button.Text=text;button.UseVisualStyleBackColor=true;
            Place(parent,button,x,y,w,30,tip);
            button.Click+=handler;
        }
        void Number(Control parent,NumericUpDown box,string title,string units,int x,int y,int width,
                    decimal min,decimal max,decimal step,decimal value,int dp,string tip) {
            box.DecimalPlaces=dp;box.Minimum=min;box.Maximum=max;box.Increment=step;box.Value=value;
            box.TextAlign=HorizontalAlignment.Right;
            box.AccessibleName=title;box.AccessibleDescription=tip;
            Place(parent,box,x,y,width,26,tip);
            Tip(box,tip);
            if(!String.IsNullOrEmpty(units)) {
                var note=Caption(parent,units,x+width+7,y-1,43,26,Sub);note.Font=small;
                if(parent==dims)note.Anchor=TopRight;
                Tip(note,tip);
            }
            WatchNumber(box);
            box.Validated+=delegate {
                box.Value=Math.Round(box.Value,box.DecimalPlaces,MidpointRounding.AwayFromZero);
            };
            box.Enter+=delegate { BeginInvoke((Action)delegate{if(!box.IsDisposed) box.Select(0,box.Text.Length);}); };
        }
        void Dimension(string title,Color color,NumericUpDown box,int y,string unit,decimal min,decimal max,
                       decimal step,decimal value,int decimals,string tip) {
            var label=Caption(dims,title,16,y,100,25,color); label.Font=strong;
            tips.SetToolTip(label,tip);
            var rail=new PreviewSlider(this){AutoSize=false,TickStyle=TickStyle.None,Minimum=0,Maximum=(int)((max-min)/step),
                SmallChange=1,LargeChange=1,Value=(int)((value-min)/step),AccessibleName=title+" slider"};
            Place(dims,rail,117,y,122,27,tip).Anchor=Wide;
            Number(dims,box,title,unit,245,y,68,min,max,step,value,decimals,tip);
            box.Anchor=TopRight;
            rail.Scroll+=delegate { box.Value=min+step*rail.Value; };
            box.ValueChanged+=delegate{rail.Value=(int)Math.Round((box.Value-min)/step);};
        }
        void Tip(Control control,string tip) {
            tips.SetToolTip(control,tip);
            foreach(Control child in control.Controls)tips.SetToolTip(child,tip);
            control.AccessibleDescription=tip;
        }
        string AutoLabel {
            get { return detectedRegistration=="classic"?"Auto   \u00b7   CAMEO 3 / 4 / 5":"Auto   \u00b7   CAMEO 5a"; }
        }
        void ShowSheetSettings() {
            if(CurrentRegistration=="none") {
                sheetSummary.Text=Job.PageLabel(CurrentPaper)+"   \u00b7   No registration marks";
                sheetSummary.ForeColor=Sub;
                Tip(sheetSummary,"Direct cutting requires registration marks. The alignment dot is independent.");
                return;
            }
            var marks=CurrentRegistration=="classic"?"3 marks":"4 marks";
            sheetSummary.Text=detectionError==null?
                Job.PageLabel(CurrentPaper)+"   \u00b7   "+marks+"   \u00b7   Carriage 1":"Cutter error   \u00b7   See log";
            sheetSummary.ForeColor=detectionError==null?Sub:Red;
            Tip(sheetSummary,detectionError??"Sheet size, registration pattern and cutting carriage for the next sheet.");
        }
        void RefreshRegistration() {
            if(!initialized || closing)return;
            // The inventory reads device paths only. Never open a USB handle
            // from Sheet Maker or change an in-flight batch's mark style.
            string before=CurrentRegistration,issue=null,detected="5a";
            try {detected=CameoUsb.AutoStyle();}
            catch(Exception ex) {issue=ex.Message;}
            if(issue!=detectionError) {
                if(issue!=null)Write("Cutter error. "+issue+" Auto uses CAMEO 5a marks until a supported cutter is found.");
                else Write("Cutter detection restored.");
                detectionError=issue;
            }
            if(detectedRegistration!=detected) {
                detectedRegistration=detected;
                int choice=markStyle.SelectedIndex;
                updatingMarks=true;
                try {markStyle.Items[0]=AutoLabel;markStyle.SelectedIndex=choice;}
                finally {updatingMarks=false;}
            }
            ShowSheetSettings();
            if(CurrentRegistration!=before)InvalidateResult();
        }
        void QueueDetection() {
            if(!initialized || closing)return;
            connectionDelay.Stop();connectionDelay.Start();
        }
        protected override void WndProc(ref Message m) {
            base.WndProc(ref m);
            // Let Windows finish enumerating a hot-plug before checking again.
            if(m.Msg==0x219)QueueDetection(); // WM_DEVICECHANGE
        }
        void Profile(GroupBox g,int x,string color,Color ink,string purpose,NumericUpDown[] values,int initialForce) {
            Group(g,"",x,353,312,137);
            g.AccessibleName=color+" cut settings";
            var toggle=g==blueGroup?drawBlue:drawRed;
            toggle.Text=color+"   ·   "+purpose;
            toggle.AccessibleName=color+" "+purpose;
            toggle.BackColor=BackColor;
            toggle.AutoSize=true;
            Place(g,toggle,11,0,195,20);
            toggle.Font=strong;toggle.ForeColor=ink;
            Tip(toggle, g==redGroup ?
                "Draw the red inner cut around each sticker. The sheet perimeter has its own switch and shares the red profile." :
                "Draw blue outer cuts around each sticker. Hiding this line preserves size and placement.");
            toggle.CheckedChanged+=delegate{
                UpdateProfiles();
                InvalidateResult();
            };
            g.ForeColor=ink;
            string[] names={"Force","Speed","Passes"};
            string[] descriptions={"Blade pressure","Cutting speed","Number of passes over the same path"};
            int[] limits={40,30,10},initial={initialForce,8,1};
            for(int i=0;i<3;i++) {
                int y=26+35*i;
                string tip=descriptions[i]+" for all "+color.ToLowerInvariant()+" lines on the sheet.";
                string name=color+" "+names[i];
                Tip(Caption(g,names[i],16,y,60,25,Ink),tip);
                var slider=new PreviewSlider(this){AutoSize=false,TickStyle=TickStyle.None,Minimum=1,
                    Maximum=limits[i],SmallChange=1,LargeChange=1,Value=initial[i],AccessibleName=name+" slider"};
                Place(g,slider,77,y,147,28,tip).Anchor=Wide;
                var value=values[i];
                Number(g,value,name,null,232,y,63,1,limits[i],1,initial[i],0,tip);
                value.Anchor=TopRight;
                slider.Scroll+=delegate { value.Value=slider.Value; };
                value.ValueChanged+=delegate {slider.Value=(int)value.Value;};
            }
        }
        Func<Size,Size> editorMinimum;
        // Capture the compact layout after Windows has scaled it for DPI.
        // Always lay out from that baseline so repeated resizes cannot drift.
        void FitWorkspace() {
            var groups=new[]{dims,layout,redGroup,blueGroup};
            var buttons=new[]{settingsButton,defaults,reload,showFolder,open,saveSheet,cancel,openStudio,printCut};
            var alignedRight=new[]{cancel,openStudio,printCut};
            var viewButtons=new[]{whole,rearButton};
            var original=Controls.Cast<Control>().ToDictionary(c=>c,c=>c.Bounds);
            int viewGap=rearButton.Left-whole.Right;
            var rows=groups.SelectMany(g=>g.Controls.Cast<Control>()).ToDictionary(c=>c,c=>c.Top);
            int width=files.Right+files.Left,height=log.Bottom+log.Left;
            int gutter=preview.Left-layout.Right;
            int columnGrowth=files.Right-layout.Right;
            // Keep the full quantity row available at the minimum width,
            // including when a small display needs a horizontal scrollbar.
            int reserve=preview.Right-files.Right;
            int bottomMargin=height-log.Bottom;
            int wideFrom=2*columnGrowth+reserve;
            // Keep the reserved width in the preview so the rear actions and
            // status fit beside both view buttons at the wide breakpoint.
            Func<int,int> extraWidth=dx=>Math.Min(width/3,(dx-wideFrom)/3);
            // The left column grows with the window. Find the smallest wide
            // layout that fits this editor once, when it opens, using exactly
            // the same DPI-scaled geometry as the live layout below.
            editorMinimum=delegate(Size editor) {
                int lo=wideFrom,hi=ClientSize.Width-width;
                while(lo<hi) {
                    int mid=lo+(hi-lo)/2;
                    int left=original[layout].Right+columnGrowth+extraWidth(mid)+gutter;
                    if(original[files].Right+mid-left<editor.Width)lo=mid+1;
                    else hi=mid;
                }
                return SizeFromClientSize(new Size(width+lo,editor.Height+original[files].Top+bottomMargin));
            };
            edge.Anchor=sheetSummary.Anchor=Wide;
            Action arrange=delegate {
                if(WindowState==FormWindowState.Minimized || closing)return;
                int dx=Math.Max(reserve,ClientSize.Width-width),dy=Math.Max(0,ClientSize.Height-height);
                // Once a complete controls column and a generous preview fit
                // side by side, give the preview the full height of the window.
                bool wide=dx>=wideFrom;
                int extra=wide?extraWidth(dx):0;
                int leftGrowth=wide?columnGrowth+extra:
                    (dx-reserve)*columnGrowth/(2*columnGrowth);
                int panelGrowth=wide?extra:dx;
                int panelHeight=wide?Math.Min(height/2,dy*3/5):
                    Math.Min(Math.Max(dy*4/5,dy-height/6),Math.Max(height/3,dx-leftGrowth+gutter*6));
                int spread=Math.Min(height/2,panelHeight);
                int topGrowth=spread*3/5;
                int dimsGrowth=leftGrowth*3/4;
                SuspendLayout();
                try {
                    files.Width=original[files].Width+panelGrowth;
                    dims.Size=new Size(original[dims].Width+dimsGrowth,original[dims].Height+topGrowth);
                    layout.SetBounds(original[layout].X+dimsGrowth,dims.Top,
                        original[layout].Width+leftGrowth-dimsGrowth,dims.Height);
                    redGroup.SetBounds(original[redGroup].X,original[redGroup].Y+topGrowth,
                        original[redGroup].Width+leftGrowth/2,original[redGroup].Height+spread-topGrowth);
                    blueGroup.SetBounds(original[blueGroup].X+leftGrowth/2,redGroup.Top,
                        original[blueGroup].Width+leftGrowth-leftGrowth/2,redGroup.Height);
                    foreach(var group in groups) {
                        int gain=group.Height-original[group].Height;
                        // Complete width anchoring first, then move the entire
                        // column without running layout after every row.
                        group.SuspendLayout();
                        try {
                            foreach(Control c in group.Controls) {
                                int y=rows[c];
                                c.Top=y+gain*y/original[group].Height;
                            }
                        } finally {group.ResumeLayout(true);}
                    }
                    int x=layout.Right+gutter;
                    int y0=wide?files.Top:dims.Top;
                    int bottom=wide?height+dy-bottomMargin:original[preview].Bottom+panelHeight;
                    preview.SetBounds(x,y0,original[files].Right+dx-x,bottom-y0);
                    // Move the same switches only when crossing the breakpoint.
                    // The footer then anchors them while resizing, and hides them
                    // together with the preview during an inline edit.
                    if(wide!=(whole.Parent==preview)) {
                        preview.SuspendLayout();
                        try {
                            foreach(var b in viewButtons) {
                                b.Parent=wide?(Control)preview:this;
                                b.Anchor=AnchorStyles.Left|(wide?AnchorStyles.Bottom:AnchorStyles.Top);
                            }
                            if(wide) {
                                whole.Location=new Point(surface.Left,edit.Top);
                                rearButton.Location=new Point(whole.Right+viewGap,edit.Top);
                            }
                            int start=wide?rearButton.Right+surface.Left:surface.Left;
                            status.SetBounds(start,status.Top,status.Right-start,status.Height);
                            status.TextAlign=wide?ContentAlignment.MiddleCenter:ContentAlignment.MiddleLeft;
                        } finally {preview.ResumeLayout(true);}
                    }
                    if(!wide)foreach(var b in viewButtons) {
                        var p=original[b].Location;
                        b.Location=new Point(p.X+panelGrowth,p.Y+panelHeight);
                    }
                    foreach(var button in buttons) {
                        var p=original[button].Location;
                        button.Location=new Point(p.X+(alignedRight.Contains(button)?panelGrowth:0),p.Y+panelHeight);
                    }
                    progress.SetBounds(progress.Left,original[progress].Y+panelHeight,
                        original[progress].Width+panelGrowth,original[progress].Height);
                    log.SetBounds(log.Left,original[log].Y+panelHeight,progress.Width,
                        original[log].Height+dy-panelHeight);
                } finally {ResumeLayout(true);}
            };
            ClientSizeChanged+=delegate{arrange();};
            arrange();
        }
        void SetWorkspaceSize(Rectangle area) {
            FitWorkspace();
            if(Width>area.Width || Height>area.Height) {
                AutoScroll=true;AutoScrollMinSize=ClientSize;
                Size=new Size(Math.Min(Width,area.Width),Math.Min(Height,area.Height));
                CenterToScreen();
            }
            MinimumSize=Size;
        }
        public MainWindow(string[] args) {
            SuspendLayout();
            Font=body; Text="Sticker Sheet Maker 0.9.17";
            Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            AutoScaleDimensions=new SizeF(96f,96f);AutoScaleMode=AutoScaleMode.Dpi;
            ClientSize=new Size(989+PreviewExtra,669); StartPosition=FormStartPosition.CenterScreen;
            BackColor=Color.FromArgb(245,247,250);ForeColor=Ink;
            AllowDrop=true;
            Group(files,"Input / Output",14,9,961,122);
            Caption(files,"Input path",15,24,93,25,Ink);
            Place(files,input,112,24,533,25,"Choose a PNG, WebP or JPEG file, or a folder of images.").Anchor=Wide;
            input.AccessibleName="Input path";
            ButtonAt(files,addSticker,"+ &Add sticker",654,21,108,PickMore,"Add one or more designs to this sheet. Each new design starts with one copy.");
            addSticker.Anchor=TopRight;
            ButtonAt(files,browse,"&Browse…",770,21,84,PickFile,"Open new artwork. Select several files for one sheet, or hold Shift when clicking Browse for separate sheets.");
            ButtonAt(files,chooseFolder,"&Folder…",860,21,86,PickFolder,"Make one sheet per image in a folder.");
            Caption(files,"Output path",15,57,93,25,Ink);
            Place(files,output,112,57,649,25,"A .studio3 project, or the destination folder for a batch.").Anchor=Wide;
            output.AccessibleName="Output path";
            ButtonAt(files,outBrowse,"Browse…",770,54,84,PickOutput);
            ButtonAt(files,resetOutput,"Auto path",860,54,86,delegate{ AutoPath(); },"Use the input location and a new name.");
            foreach(Button b in new[]{browse,chooseFolder,outBrowse,resetOutput}) b.Anchor=TopRight;
            Place(files,proof,112,87,218,25,"Save a PNG next to the Studio file. Existing files are kept and new sheets get numbered names.");
            const string pageTip="Choose the sheet size for previews and exported projects.";
            const string styleTip="Auto follows the connected CAMEO and defaults to four CAMEO 5a marks. Choose a model for another cutter or None for an unmarked sheet. Direct cutting requires registration marks.";
            Tip(Caption(files,"Paper",344,87,53,25,Ink),pageTip);
            pageSize.Items.AddRange(new object[]{Job.PageLabel("12x12"),"Letter   "+Job.PageLabel("letter")});
            pageSize.SelectedIndex=0;
            Place(files,pageSize,400,87,162,26,pageTip);
            Tip(Caption(files,"Registration marks",580,87,134,25,Ink),styleTip);
            markStyle.Items.AddRange(new object[]{AutoLabel,"CAMEO 5a   \u00b7   4 marks","CAMEO 3 / 4 / 5   \u00b7   3 marks","None"});
            markStyle.SelectedIndex=0;
            Place(files,markStyle,718,87,228,26,styleTip);
            Group(dims,"Sticker dimensions",14,141,371,202);
            Dimension("Overall size",Ink,size,21,"in",.5m,11m,.1m,2.5m,1,"Longest side of the finished outer cut, including both outlines. Steps of 0.1 inch.");
            string stepHint=String.Format(" Steps of {0:0.000} in.",.005m);
            Dimension("Inner outline",Red,inner,50,"in",.005m,.250m,.005m,.030m,3,"Distance from the artwork to the red inner cut."+stepHint);
            Dimension("Outer outline",Blue,outer,79,"in",.005m,.250m,.005m,.025m,3,"Distance from the red line to the blue outer cut."+stepHint);
            Dimension("Smoothness",Ink,smooth,108,"",0m,100m,1m,100m,0,"Higher values soften small details and round corners.");
            var edgeLabel=Caption(dims,"Edge Detection",16,137,113,25,Ink);
            edgeLabel.Font=strong;
            edge.Items.AddRange(MakerSettings.EdgeLabels);edge.SelectedIndex=0;
            Place(dims,edge,130,137,225,26,MakerSettings.EdgeHelp);
            Tip(edgeLabel,MakerSettings.EdgeHelp);
            dimensionNote=Caption(dims,"Aggression",16,166,100,25,Ink);dimensionNote.Font=strong;
            var edgeValue=Caption(dims,"",313,166,42,25,Ink);edgeValue.Anchor=TopRight;
            aggression=Place(dims,new AggressionSlider(edge,dimensionNote,edgeValue),117,166,193,27,MakerSettings.AggressionHelp);
            aggression.Anchor=Wide;
            Tip(dimensionNote,MakerSettings.AggressionHelp);Tip(edgeValue,MakerSettings.AggressionHelp);
            Group(layout,"Sheet settings",395,141,254,202);
            string gapTip="Minimum gap between stickers and from the outer cut to the sheet perimeter."+stepHint;
            const string joinTip="Minimum width in inches for automatically generated joins. You can narrow them in Edit.";
            Tip(Caption(layout,"Sheet gap",14,24,106,25,Ink),gapTip);
            Number(layout,gap,"Sheet gap","in",121,24,72,.050m,1m,.005m,.050m,3,gapTip);
            Tip(Caption(layout,"Join width",14,58,106,25,Ink),joinTip);
            Number(layout,join,"Join width","in",121,58,72,.08m,.60m,.01m,.18m,2,joinTip);
            const string trimTip="Merge close returns along the same cut. Set 0 to turn trimming off. Steps of 0.001 in.";
            Tip(Caption(layout,"Trim distance",14,92,106,25,Ink),trimTip);
            Number(layout,trim,"Trim distance","in",121,92,72,0m,.100m,.001m,.025m,3,trimTip);
            sheetSummary=Caption(layout,"",14,162,233,21,Sub);
            sheetSummary.Font=small;sheetSummary.AutoEllipsis=true;
            ShowSheetSettings();
            pageSize.SelectedIndexChanged+=delegate{ShowSheetSettings();InvalidateResult();};
            markStyle.SelectedIndexChanged+=delegate{if(!updatingMarks){ShowSheetSettings();InvalidateResult();}};
            connectionDelay.Tick+=delegate{
                if(Busy || surface.Frame.Moving)return;
                connectionDelay.Stop();
                RefreshRegistration();
            };
            Activated+=delegate{QueueDetection();};
            Place(layout,perimeter,12,126,115,24,"Include the red inner-cut profile around the sheet. The placement area stays the same.");
            Place(layout,dot,128,126,125,24,"Include the small print-only red dot independently of registration marks.");
            perimeter.Font=dot.Font=small;
            perimeter.ForeColor=Red;dot.ForeColor=Red;
            perimeter.CheckedChanged+=delegate {UpdateProfiles();InvalidateResult();};
            dot.CheckedChanged+=delegate {InvalidateResult();};
            Profile(redGroup,14,"Red",Red,"Cut 1",red,38);
            Profile(blueGroup,337,"Blue",Blue,"Cut 2",blue,16);
            Group(preview,"Preview",659,141,316+PreviewExtra,349);
            Place(preview,surface,12,24,preview.Width-24,274).Anchor=Wide|AnchorStyles.Bottom;
            surface.Frame.Track(this,surface);
            surface.AccessibleName="Current preview";
            surface.Click+=delegate{
                if(Busy || current!=null)return;
                if(InputText.Length==0) PickFile(this,EventArgs.Empty); else InvalidateResult();
            };
            Place(preview,status,12,308,preview.Width-113,29);status.Font=small;
            status.Anchor=AnchorStyles.Left|BottomRight;
            ButtonAt(preview,edit,"&Edit",preview.Width-98,307,86,EditSticker,"Fine-tune the cut lines on one sticker. Edits follow all its copies.");
            edit.Anchor=BottomRight;
            BuildMixControls();
            ButtonAt(preview,addText,"Add Text",edit.Left-80,307,74,PickRearLogo,"Add or edit text below the logo, or use text by itself.");
            ButtonAt(preview,addLogo,"Add logo",addText.Left-80,307,74,PickRearLogo,"Choose a logo for all backs. Use Edit to change selected copies.");
            addLogo.Anchor=addText.Anchor=BottomRight;addLogo.Visible=addText.Visible=false;
            ButtonAt(this,settingsButton,"Settings",14,502,84,OpenSettings,"Choose the defaults to use on this computer.");
            ButtonAt(this,defaults,"&Defaults",104,502,82,ResetAll,"Restore default settings and keep your outline and paint edits.");
            ButtonAt(this,reload,"&Reload",192,502,76,ReloadFile,"Read this image from disk, discard its saved edits and restore all defaults, including the automatic output path.");
            ButtonAt(this,showFolder,"Open folder",274,502,94,delegate{OpenOutput(true);});
            ButtonAt(this,open,"Open last",374,502,85,delegate{OpenOutput(false);},"Open the last saved project, even if settings have changed.");
            ButtonAt(this,saveSheet,"&Save sheet",465,502,96,delegate{SaveSheets(NextStep.Save);},"Save the sheet, its optional PNG and any matching rear project.");
            ButtonAt(this,whole,"Preview s&heet",373,502,114,SwitchView,"Start with one copy per file. Use Max or Equal Fill in the sheet preview to add more.");
            ButtonAt(this,rearButton,"Rear Logos",493,502,104,SwitchRear,"Preview logo positions on the back. The red guides never print.");
            ButtonAt(this,cancel,"&Cancel",603,502,78,Stop);
            ButtonAt(this,openStudio,"&Open in Studio",687,502,137,delegate{SaveSheets(NextStep.Studio);},
                "Build the current sticker sheet if needed and open it in Silhouette Studio. For a batch, open only the displayed image.");
            ButtonAt(this,printCut,"&Print and Cut",830,502,145,delegate{SaveSheets(NextStep.Preview);},
                "Open the current sheet in Sticker Print and Cut for review. Your copy counts are kept.");
            printCut.UseVisualStyleBackColor=false;printCut.FlatStyle=FlatStyle.Flat;
            printCut.FlatAppearance.BorderSize=0;printCut.ForeColor=Color.White;printCut.BackColor=Color.FromArgb(29,95,171);
            printCut.Font=openStudio.Font=strong;
            Place(this,progress,15,543,959,15);
            log.Multiline=true;log.ReadOnly=true;log.BackColor=Color.White;
            log.BorderStyle=BorderStyle.FixedSingle;log.ScrollBars=ScrollBars.Vertical;log.TabStop=false;
            log.AccessibleName="Processing log";Place(this,log,15,569,959,85);
            log.Font=small;
            input.TextChanged+=delegate{ if(!editing){if(Busy && !previewing)cancelSource.Cancel();multiple=null;ClearMix();CaptureImportEdge();AutoPath();NewInput();} };
            output.TextChanged+=delegate{ if(!editing) chosenOutput=true; };
            proof.CheckedChanged+=delegate{if(!chosenOutput)AutoPath();InvalidateResult();};
            DragEnter+=delegate(object o,DragEventArgs e) {
                e.Effect=((!Busy || previewing) && e.Data.GetDataPresent(DataFormats.FileDrop))?DragDropEffects.Copy:DragDropEffects.None; };
            DragDrop+=delegate(object o,DragEventArgs e) {if(!Busy || previewing)OpenArtwork((string[])e.Data.GetData(DataFormats.FileDrop),false);};
            FormClosing+=delegate(object o,FormClosingEventArgs e) {
                if(HandleEditorClose(e))return;
                closing=true;previewDelay.Stop();if(Busy){e.Cancel=true;Stop(o,e);}
            };
            FormClosed+=delegate{connectionDelay.Dispose();previewDelay.Dispose();Engine.Shutdown();tips.Dispose();};
            CancelButton=cancel;cancel.DialogResult=DialogResult.None;
            ResumeLayout(true);
            Load+=delegate{SetWorkspaceSize(Screen.FromControl(this).WorkingArea);};
            Shown+=delegate{RefreshRegistration();Task.Run((Action)Engine.Warm);};
            previewDelay.Tick+=PreviewTick;
            LoadSavedDefaults();
            initialized=true;
            NewInput();SetBusy(false);
            Write("Preview updates automatically. Release a slider to redraw. Preview sheet shows the full layout.");
            Write("Save sheet exports your project. Open in Studio and Print and Cut build it if needed. Print and Cut opens a preview for review before cutting.");
            if(args.Length>0)OpenArtwork(args,false);
        }
    }
}
