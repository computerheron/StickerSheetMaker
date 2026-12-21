using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly:AssemblyTitle("Sticker Print and Cut")]
[assembly:AssemblyDescription("Actual-size sheet printing and USB cutting for CAMEO 3, 4, 5 and 5 Alpha")]
[assembly:AssemblyProduct("Sticker Print and Cut")]
[assembly:AssemblyVersion("0.8.2.0")]

namespace StickerSheet {
    internal static class PrintProgram {
        [STAThread] static void Main(string[] args) {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if(args.Length==1 && args[0]=="--sheet-list") {
                try {
                    using(var input=new StreamReader(Console.OpenStandardInput(),Encoding.UTF8))
                        args=new JavaScriptSerializer{MaxJsonLength=16*1024*1024}.Deserialize<string[]>(input.ReadLine());
                } catch(Exception ex) {
                    MessageBox.Show("Use the + button to select your projects.\n\n"+ex.Message,
                        "Could not load the sheet list",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                    args=new string[0];
                }
            }
            using(var instance=new PreviewInstance()) {
                var queue=new Queue<string[]>();
                ProofWindow host=null;
                bool stopping=false;
                try {
                    args=(args??new string[0]).Where(p=>!String.IsNullOrWhiteSpace(p)).Select(Path.GetFullPath).ToArray();
                    if(!instance.Start(args,delegate(string[] files) {
                        lock(queue) {
                            if(stopping)throw new InvalidOperationException("The preview window is closing.");
                            if(host==null)queue.Enqueue(files);
                            else host.BeginInvoke((Action)delegate{host.Receive(files);});
                        }
                    }))return;
                } catch(Exception ex) {
                    MessageBox.Show(ex.Message,"Unable to open Sticker Print and Cut",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                    return;
                }
                var main=new ProofWindow(args,Path.Combine(Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData),"StickerPrintAndCut","RecentSheets.txt"));
                main.Shown+=delegate{
                    lock(queue) {
                        host=main;
                        while(queue.Count>0)main.Receive(queue.Dequeue());
                    }
                };
                main.FormClosing+=delegate{lock(queue)stopping=true;};
                Application.Run(main);
            }
        }
    }

    internal sealed partial class ProofWindow : MotionForm {
        internal static readonly Color Muted=Color.FromArgb(75,94,115);
        static readonly Color Navy=Color.FromArgb(29,48,72),
            Red=Color.FromArgb(181,35,48), Blue=Color.FromArgb(24,83,184);
        readonly Font strong=new Font("Segoe UI Semibold",9.75f),
            heading=new Font("Segoe UI Semibold",11f), small=new Font("Segoe UI",9f);
        readonly ToolTip tips=new ToolTip{InitialDelay=300,ReshowDelay=100,AutoPopDelay=10000,ShowAlways=true};
        readonly ProofCanvas canvas=new ProofCanvas();
        readonly ComboBox printers=ListBoxFor("Printer"), cutters=ListBoxFor("Connected Silhouette CAMEO");
        readonly CheckBox redVisible=new CheckBox(), blueVisible=new CheckBox();
        readonly CheckBox dotVisible=new CheckBox(), marksVisible=new CheckBox();
        readonly CheckBox artVisible=new CheckBox();
        const int MinimumClientWidth=1090;
        readonly Label zoom,summary,viewTitle;
        string NoticeText {
            get {return viewTitle==null?String.Empty:(viewTitle.AccessibleDescription??String.Empty);}
        }
        void SetNotice(string text) {
            if(viewTitle==null || closed)return;
            viewTitle.AccessibleDescription=text??String.Empty;
            tips.SetToolTip(viewTitle,viewTitle.AccessibleDescription);
        }
        readonly Button fit,minus,plus,switchSide,refresh,reset,printSettings;
        partial void AddCutControls(Control side);
        partial void EnableCuts();
        readonly WindowsPrintSettings profiles=new WindowsPrintSettings();
        readonly CutCard red,blue;
        readonly NumericUpDown copies=new NumericUpDown{Minimum=1,Maximum=WindowsPrintSettings.MaxCopies,Value=1,TextAlign=HorizontalAlignment.Right,AccessibleName="Sheet copies"};
        readonly SheetTabs tabs=new SheetTabs();
        readonly List<ProofTab> pages=new List<ProofTab>();
        ProofTab selected;
        string activePath;
        PrintProject active;
        readonly ContextMenuStrip tabMenu=new ContextMenuStrip();
        bool closed;
        const AnchorStyles Wide=AnchorStyles.Top|AnchorStyles.Left|AnchorStyles.Right;
        const AnchorStyles RightTop=AnchorStyles.Top|AnchorStyles.Right;
        static ComboBox ListBoxFor(string label) {
            return new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName=label,MaxDropDownItems=12};
        }
        T Put<T>(Control parent,T item,int x,int y,int w,int h,AnchorStyles align=AnchorStyles.Left|AnchorStyles.Top) where T:Control {
            item.SetBounds(x,y,w,h);parent.Controls.Add(item);item.Anchor=align;return item;
        }
        Label Caption(Control host,string text,int x,int y,int w,int h,Font face,Color color,
                      AnchorStyles align=AnchorStyles.Top|AnchorStyles.Left) {
            return Put(host,new Label{Text=text,Font=face,ForeColor=color,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false},
                x,y,w,h,align);
        }
        Button Clicker(Control host,string text,int x,int y,int w,Action run,string hint,AnchorStyles align=AnchorStyles.Top|AnchorStyles.Left) {
            var button=Put(host,new Button{Text=text,UseVisualStyleBackColor=true,AccessibleDescription=hint},x,y,w,32,align);
            button.Click+=delegate{run();};tips.SetToolTip(button,hint);return button;
        }
        void Overlay(Control host,CheckBox toggle,string text,int x,Color color) {
            toggle.ForeColor=color;toggle.Text=text;toggle.Font=strong;
            LayerToggle(host,toggle,text,x,86,"Show this cut layer on the preview. Use the test option in Print sheet to print visible paths once.");
        }
        void LayerToggle(Control host,CheckBox toggle,string title,int x,int width,string help) {
            toggle.Text=title;toggle.Checked=true;toggle.Enabled=false;
            toggle.AccessibleDescription=help;
            Put(host,toggle,x,host.ClientSize.Height-35,width,30,AnchorStyles.Left|AnchorStyles.Bottom);
            tips.SetToolTip(toggle,help);
            toggle.CheckedChanged+=delegate{RefreshOverlay();};
        }
        public ProofWindow(string[] args,string recentFile=null) {
            recent=new RecentSheets(recentFile);
            SuspendLayout();
            Font=new Font("Segoe UI",9.5f);
            AutoScaleDimensions=new SizeF(96f,96f);AutoScaleMode=AutoScaleMode.Dpi;
            ClientSize=new Size(1136,800);StartPosition=FormStartPosition.CenterScreen;
            Text="Sticker Print and Cut 0.8.2";Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            BackColor=Color.FromArgb(240,244,248);ForeColor=Navy;AllowDrop=true;KeyPreview=true;
            Put(this,tabs,0,0,1136,40,Wide);
            tabs.OpenPage=Choose;
            tabs.SelectPage=LoadSelected;
            tabs.ClosePage=ClosePage;
            BuildTabMenu();
            var view=Put(this,new PreviewPanel{BackColor=Color.White},14,50,730,737,Wide|AnchorStyles.Bottom);
            viewTitle=Caption(view,"Print preview",14,6,114,33,heading,Navy);
            summary=Caption(view,"",138,6,270,33,small,Muted,Wide);
            summary.AutoEllipsis=true;
            switchSide=Clicker(view,"Rear",418,7,78,SwitchSide,"Open the matching rear sheet.",RightTop);
            switchSide.Enabled=false;
            minus=Clicker(view,"−",503,7,35,delegate{canvas.Magnify(.8f);},"Zoom out",RightTop);
            minus.AccessibleName="Zoom out";
            zoom=Caption(view,"100%",538,7,67,32,strong,Muted,RightTop);zoom.TextAlign=ContentAlignment.MiddleCenter;
            plus=Clicker(view,"+",605,7,35,delegate{canvas.Magnify(1.25f);},"Zoom in",RightTop);
            plus.AccessibleName="Zoom in";
            fit=Clicker(view,"Fit",647,7,69,delegate{canvas.Fit();},"Fit the complete sheet in the preview.",RightTop);
            Put(view,canvas,0,46,730,view.ClientSize.Height-46-39,Wide|AnchorStyles.Bottom);
            canvas.ZoomChanged=UpdateZoom;
            canvas.Frame.Track(this,canvas);
            LayerToggle(view,dotVisible,"Alignment dot",138,116,
                "Include the alignment dot in this tab’s preview and print layer. Uncheck to omit it from both.");
            LayerToggle(view,marksVisible,"Registration marks",282,141,
                "Include registration marks in this tab’s preview and print layer. Uncheck to omit them from both.");
            LayerToggle(view,artVisible,"Art",441,56,
                "Show sticker artwork in this preview. Hide it to inspect cut lines. Sheet Maker artwork still prints.");
            Overlay(view,redVisible,"Red cuts",515,Red);
            Overlay(view,blueVisible,"Blue cuts",619,Blue);
            AddLineEditing(view);
            var side=Put(this,new Panel{AutoScroll=true},758,50,378,737,RightTop|AnchorStyles.Bottom);
            var setup=Put(side,new Panel{BackColor=Color.White},0,0,354,198);
            AddToolField(setup);
            Caption(setup,"Devices",15,7,85,31,heading,Navy);
            printSettings=Clicker(setup,"Print settings…",104,7,137,ShowPrinterSettings,
                "Open the Windows print dialog (Ctrl+P). Print sends the current page. Apply saves settings without printing.");
            printSettings.Font=strong;
            refresh=Clicker(setup,"Refresh",248,7,90,RefreshDevices,"Refresh printers and USB CAMEO devices listed by Windows.");
            Caption(setup,"Printer",16,42,211,20,strong,Muted);
            Caption(setup,"Copies",266,42,70,20,strong,Muted);
            Put(setup,printers,16,65,241,27);Put(setup,copies,266,65,71,26);
            printers.DropDownWidth=410;
            printers.SelectionChangeCommitted+=delegate{SelectPrinterProfile();};
            cutterCaption=Caption(setup,"Cutter   \u00b7   5a marks",16,102,319,22,strong,Muted);
            Put(setup,cutters,16,127,321,27);cutters.DropDownWidth=410;
            cutters.SelectionChangeCommitted+=delegate{
                if(selected!=null && cutters.SelectedItem!=null)selected.Cutter=cutters.SelectedItem.ToString();
                SyncRegistration();EnableCuts();RequestTool();
            };
            red=Put(side,new CutCard("Red",Red,Font,strong,tips),0,208,354,190);
            blue=Put(side,new CutCard("Blue",Blue,Font,strong,tips),0,408,354,190);
            reset=Clicker(side,"Reset values",0,612,109,ResetProfiles,"Restore both profiles from the displayed project.");
            AddPrintButton(side);
            AddCutControls(side);
            SetNotice(profiles.Warning??"Print sheet and cut buttons on the main window open a review first. Cut lines print only when selected for a test.");
            DragEnter+=delegate(object s,DragEventArgs e){
                e.Effect=e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;
            };
            DragDrop+=delegate(object s,DragEventArgs e){OpenFiles((string[])e.Data.GetData(DataFormats.FileDrop));};
            ResumeLayout(true);
            Load+=delegate{
                var screen=Screen.FromControl(this).WorkingArea;
                double unit=ClientSize.Width/1136.0;
                int clientWidth=(int)Math.Ceiling(MinimumClientWidth*unit);
                int minimumWidth=SizeFromClientSize(new Size(clientWidth,1)).Width;
                MinimumSize=new Size(Math.Min(screen.Width,minimumWidth),Math.Min(screen.Height,(int)(574*unit)));
                if(Width>screen.Width || Height>screen.Height) {
                    Size=new Size(Math.Min(screen.Width,Width),Math.Min(screen.Height,Height));CenterToScreen();
                }
                if(screen.Width<minimumWidth || screen.Height<574*unit) {
                    AutoScroll=true;AutoScrollMinSize=new Size(clientWidth,(int)(535*unit));
                }
            };
            deviceRefresh.Tick+=delegate {
                if(closed || settingsOpen || !refresh.Enabled || canvas.Frame.Moving)return;
                deviceRefresh.Stop();RefreshDevices();
            };
            Shown+=delegate {
                OpenFiles(args);
                RefreshDevices();
            };
            FormClosed+=delegate{
                closed=true;
                foreach(var tab in pages)tab.Release();
            };
        }
        protected override void Dispose(bool disposing) {
            if(disposing){deviceRefresh.Dispose();toolTimer.Dispose();tabMenu.Dispose();recentMenu.Dispose();tips.Dispose();}
            base.Dispose(disposing);
            if(disposing){strong.Dispose();heading.Dispose();small.Dispose();}
        }
    }
}
