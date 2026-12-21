using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace StickerSheet {
    internal sealed partial class ProofWindow {
        Button cutBoth,checkUsb,scanMarks,calibrate;
        Label registrationStatus;
        Label loadedTool;
        readonly System.Windows.Forms.Timer toolTimer=new System.Windows.Forms.Timer{Interval=60000};
        Task<string> readingTool;
        string readingDevice;
        bool toolQueued;
        void AddToolField(Control setup) {
            loadedTool=Caption(setup,"Carriage 1   ·   Waiting for cutter",16,154,321,22,Font,Muted);
            registrationStatus=Caption(setup,"Registration",16,176,321,20,small,Muted);
            registrationStatus.AutoEllipsis=true;
            loadedTool.AutoEllipsis=true;
            loadedTool.AccessibleName="Loaded tool";
            tips.SetToolTip(loadedTool,"Reported by carriage 1. A custom holder can report another tool or no tool. Use Refresh after a swap. All IDs allow cutting.");
            toolTimer.Tick+=delegate{
                if(ContainsFocus && WindowState!=FormWindowState.Minimized)RequestTool();
            };
            Shown+=delegate{toolTimer.Start();};
            FormClosed+=delegate{toolTimer.Stop();};
        }
        // Coalesce selection events while Windows replaces the device list.
        // Inspection is read-only. Any open review waits for this USB handle
        // to close, then does its own fresh check before allowing motion.
        void RequestTool() {
            if(toolQueued || closed || settingsOpen || !refresh.Enabled || !IsHandleCreated || !Visible)return;
            toolQueued=true;
            BeginInvoke((Action)delegate{
                toolQueued=false;
                if(!closed && !settingsOpen && Visible)InspectTool();
            });
        }
        static string ReadTool(string device) {
            try {
                CutDialog.RequireFreeDevice();
                using(var link=new CameoUsb(device)){
                    var state=new CameoProtocol(link,CancellationToken.None,null,device).Inspect();
                    return state.Tool==-1?"Carriage 1   ·   "+state.StatusName:state.ToolDisplay;
                }
            } catch(Exception){return "Carriage 1   ·   Unavailable — Check cutter";}
        }
        string ToolDevice() {
            if(!cutters.Enabled || cutters.SelectedItem==null)return null;
            if(selected!=null && selected.Cutter!=null && selected.Cutter!=cutters.Text)return null;
            return cutters.Text;
        }
        async void InspectTool() {
            string name=ToolDevice();
            if(name==null){loadedTool.Text="Carriage 1   ·   No cutter selected";return;}
            if(readingTool!=null) {
                if(name!=readingDevice)loadedTool.Text="Carriage 1   ·   Reading…";
                return;
            }
            if(name!=readingDevice)loadedTool.Text="Carriage 1   ·   Reading…";
            readingDevice=name;
            readingTool=Task.Run(()=>ReadTool(name));
            string value=await readingTool;
            readingTool=null;
            if(closed || settingsOpen || IsDisposed)return;
            if(name!=ToolDevice()){RequestTool();return;}
            loadedTool.Text=value;
        }
        partial void AddCutControls(Control side) {
            cutBoth=Clicker(side,"Cut both",234,612,120,delegate{Review(3);},
                "Review both visible colors. Cut inner contours first and the perimeter last.");
            cutBoth.BackColor=Color.FromArgb(30,96,164);
            cutBoth.UseVisualStyleBackColor=false;cutBoth.Font=strong;cutBoth.ForeColor=Color.White;
            checkUsb=Clicker(side,"Check cutter",0,654,109,delegate{Review(0);},
                "Read the USB connection, media state and carriage 1 tool without moving the machine.");
            scanMarks=Clicker(side,"Scan marks",115,654,113,delegate{Review(4);},
                "Scan the marks on the loaded print without sending any cut paths.");
            calibrate=Clicker(side,"Calibrate",234,654,120,CalibrateRegistration,
                "Choose a test sheet size or adjust the cut position for this USB cutter. No automatic print or cut.");
            SetupToolDisplay();
            red.Cut.Click+=delegate{Review(1);};
            blue.Cut.Click+=delegate{Review(2);};
            cutters.SelectedIndexChanged+=delegate{EnableCuts();RequestTool();};
            foreach(var c in new[]{redVisible,blueVisible})
                tips.SetToolTip(c,"Show this cut color and enable its cut button. Hidden paths cannot be sent. Cut colors print only in a test.");
            tips.SetToolTip(marksVisible,"Include the marks in the preview and print layer. Direct cuts require a matching marked sheet.");
            EnableCuts();
        }
        partial void EnableCuts() {
            EnablePrint();UpdateLineEditing();UpdateSideButton();
            if(cutBoth==null)return;
            bool mismatched=selected!=null && selected.Cutter!=null && selected.Cutter!=cutters.Text;
            bool connected=!checkingCutters && cutters.Enabled && cutters.SelectedItem!=null && !settingsOpen && !mismatched;
            calibrate.Enabled=!checkingCutters && !settingsOpen && !closed;
            ShowCalibration(ToolDevice());
            bool readyPage=active!=null && active.HasMarks && RegistrationReady && marksVisible.Checked && (!active.studioOnly || active.StudioCut);
            bool scanPage=active==null?selected==null:active.HasMarks && RegistrationReady && marksVisible.Checked && selected!=null &&
                selected.Request==null && (!active.studioOnly || (active.registered && active.HasMarks &&
                CutJob.Supported(active.width_in,active.height_in)));
            bool loaded=connected && readyPage && selected!=null && selected.Request==null;
            bool test=HasCrosses;
            canvas.ShowCross(test,selectedCross,displayedOffset.X,displayedOffset.Y);
            red.Cut.Enabled=loaded && active.hasRed && redVisible.Checked && (!test || active.TargetUses(selectedCross,"red"));
            blue.Cut.Enabled=loaded && active.hasBlue && blueVisible.Checked && (!test || active.TargetUses(selectedCross,"blue"));
            cutBoth.Enabled=red.Cut.Enabled && blue.Cut.Enabled;
            checkUsb.Enabled=connected;
            scanMarks.Enabled=connected && scanPage;
            if(active!=null && active.studioOnly) {StudioNotice();return;}
            if(!settingsOpen && cutters.Enabled && mismatched)
                SetNotice("The selected cutter is missing. Choose a connected CAMEO in the cutter list.");
            else if(!settingsOpen && active!=null && !marksVisible.Checked)
                SetNotice(active.HasMarks?
                    "Direct cutting needs printed registration marks. Check Registration marks to enable cutting.":
                    active.IsRear?"Direct cutting needs printed registration marks. Turn on Back cut in Sheet Maker and export the rear again.":
                    "Direct cutting needs printed registration marks. Choose a mark style in Sheet Maker and regenerate this sheet.");
            else if(NoticeText.StartsWith("Studio ",StringComparison.Ordinal) ||
                    NoticeText.StartsWith("Direct cutting needs",StringComparison.Ordinal) ||
                    NoticeText.StartsWith("The selected cutter is missing",StringComparison.Ordinal))
                SetNotice("Only visible cut colors can be sent. Review the matching printed sheet before starting.");
        }
        void Review(int mode) {
            if(settingsOpen || closed || !cutters.Enabled || cutters.SelectedItem==null)return;
            if(selected!=null && selected.Cutter!=null && selected.Cutter!=cutters.Text)return;
            if(active!=null && active.studioOnly && (!active.StudioCut || !marksVisible.Checked) && mode>0 && mode<4)return;
            if((mode&1)!=0 && !red.Cut.Enabled || (mode&2)!=0 && !blue.Cut.Enabled)return;
            if(mode==4 && !scanMarks.Enabled)return;
            string device=cutters.Text;
            int target=HasCrosses && mode>0 && mode<4?selectedCross:-1;
            if(HasCrosses && mode>0 && mode<4 && target<0)return;
            settingsOpen=true;EnableCuts();
            try {
                using(var dialog=new CutDialog(mode,device,activePath,active==null?null:active.sha256,
                        red.ReadValues(),blue.ReadValues(),readingTool,registration,target,
                        active!=null && (active.StudioCut || active.EditedLines) && mode>=1 && mode<=3?new StudioSelection(active,mode):null)) {
                    dialog.ExpectedSheet=active;
                    dialog.ShowDialog(this);
                    if(!closed && ToolDevice()==device && dialog.ReportedTool!=null)
                        loadedTool.Text=dialog.ReportedTool;
                    if(dialog.ResultText!=null)SetNotice(dialog.ResultText);
                    if(active!=null && active.studioOnly && active.HasLines && selected!=null && dialog.ResultText!=null)
                        selected.StudioResult=dialog.ResultText;
                }
            } finally {
                FinishDialog();
            }
        }
    }

    internal sealed class CutDialog : Form {
        readonly int mode,targetIndex;
        readonly StudioSelection studio;
        readonly bool startCalibration;
        readonly string device,path,digest;
        readonly int[] red,blue;
        readonly Label machine,details,status,tool;
        readonly CheckBox adjustDepth;
        readonly Label applied;
        readonly RegistrationStore registration;
        RegistrationOffset offset;
        internal PrintProject ExpectedSheet {get;set;}
        string MarkLabel {get{return CameoUsb.Style(device)=="classic"?"Three":"Four";}}
        string PageLabel {
            get {
                if(ExpectedSheet!=null)return ExpectedSheet.SizeLabel;
                if(job==null || job.WidthSteps==6096)return "12 \u00d7 12 in";
                return job.WidthSteps==4318?"Letter 8.5 \u00d7 11 in":"Letter 11 \u00d7 8.5 in";
            }
        }
        internal RegistrationOffset? ExpectedCorrection {get;set;}
        internal RegistrationOffset? SentCorrection {get;private set;}
        readonly Task priorRead;
        internal string ReportedTool {get;private set;}
        readonly NumericUpDown depth;
        readonly Button primary,secondary;
        readonly ProgressBar progress;
        readonly Font titleFont=new Font("Segoe UI Semibold",12f), bold=new Font("Segoe UI Semibold",9.5f);
        readonly Color navy=Color.FromArgb(29,48,72),accent=Color.FromArgb(30,96,164),error=Color.FromArgb(158,45,28);
        bool attempted,prepared,retryAvailable;
        CancellationTokenSource operation;
        CutJob job;
        CameoState state;
        internal string ResultText {get;private set;}
        bool IsCut {get{return mode>0 && mode<4;}}
        Label Line(string caption,int y,int height,Font font,int width=520) {
            var line=new Label{Text=caption,Bounds=new Rectangle(20,y,width,height),UseMnemonic=false,Font=font,
                TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
            Controls.Add(line);return line;
        }
        internal CutDialog(int mode,string device,string file,string sha,int[] red,int[] blue,Task priorRead=null,RegistrationStore registration=null,int targetIndex=-1,StudioSelection studio=null,bool startCalibration=false) {
            if(startCalibration && (mode!=2 || targetIndex<0 || targetIndex>=CrossPicker.Names.Length || (studio!=null && !studio.Test)))
                throw new ArgumentException("Immediate cutting requires a blue registration cross.");
            this.startCalibration=startCalibration;
            this.studio=studio;
            this.targetIndex=targetIndex;
            this.registration=registration??new RegistrationStore();
            this.priorRead=priorRead;
            this.mode=mode;this.device=device;path=file;digest=sha;this.red=red;this.blue=blue;
            SuspendLayout();
            AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
            Font=new Font("Segoe UI",9.5f);BackColor=Color.White;ForeColor=navy;
            Text=IsCut?"Review cut":mode==4?"Scan registration marks":"Check cutter";
            ShowIcon=false;ShowInTaskbar=false;MinimizeBox=MaximizeBox=false;
            FormBorderStyle=FormBorderStyle.FixedDialog;StartPosition=FormStartPosition.CenterParent;
            ClientSize=new Size(560,480);
            Line(device,11,32,titleFont);
            machine=Line("Reading the cutter…",44,26,bold);
            tool=Line("Carriage 1",70,29,Font,268);
            adjustDepth=new CheckBox{Text="Set AutoBlade depth",Bounds=new Rectangle(293,70,160,29),Visible=false};
            Controls.Add(adjustDepth);
            depth=new NumericUpDown{Minimum=1,Maximum=10,Value=3,Bounds=new Rectangle(459,72,78,25),AccessibleName="AutoBlade depth"};
            Controls.Add(depth);depth.Visible=depth.Enabled=false;
            var caption=Line(IsCut?Path.GetFileName(path):mode==4?MarkLabel+"-point registration only":"USB connection",110,24,bold);
            caption.ForeColor=accent;
            details=Line("",135,85,Font);details.TextAlign=ContentAlignment.TopLeft;
            applied=Line("",219,46,bold);applied.ForeColor=accent;
            adjustDepth.CheckedChanged+=delegate {
                depth.Enabled=adjustDepth.Checked && operation==null && !attempted;
                if(prepared && IsCut && !retryAvailable)ShowDepthStatus();
            };
            var safety=Line(mode==0?"This check reads the firmware, media state and tool. It sends no motion commands.":
                "Keep the mat path clear. Stop sending cannot stop a queued contour. For an emergency stop, press the cutter’s power button once.",268,52,bold);
            safety.ForeColor=mode==0?navy:error;
            progress=new ProgressBar{Bounds=new Rectangle(20,324,519,12),Maximum=100};
            Controls.Add(progress);
            status=Line("Checking the connection…",341,79,Font);
            status.TextAlign=ContentAlignment.TopLeft;
            primary=new Button{Text="Check again",Bounds=new Rectangle(224,430,158,34),Enabled=false,
                BackColor=accent,ForeColor=Color.White,FlatStyle=FlatStyle.Flat,Font=bold};
            primary.FlatAppearance.BorderSize=0;
            secondary=new Button{Text="Close",Bounds=new Rectangle(392,430,147,34)};
            Controls.Add(primary);Controls.Add(secondary);
            if(startCalibration) {
                Text="Calibrating registration";
                primary.Visible=false;
            }
            primary.Click+=delegate{if(prepared)StartJob();else if(!attempted)Prepare();};
            secondary.Click+=delegate{if(operation!=null)Stop();else Close();};
            CancelButton=secondary;
            FormClosing+=delegate(object sender,FormClosingEventArgs e) {
                if(operation!=null){e.Cancel=true;Stop();}
            };
            Shown+=delegate{Prepare();};
            Load+=delegate {
                var screen=Screen.FromControl(this).WorkingArea;
                if(Height>screen.Height || Width>screen.Width) {
                    AutoScroll=true;AutoScrollMinSize=ClientSize;
                    Size=new Size(Math.Min(Width,screen.Width),Math.Min(Height,screen.Height));
                }
            };
            ResumeLayout(true);
        }
        void Stop() {
            if(operation==null || operation.IsCancellationRequested)return;
            secondary.Enabled=false;
            status.ForeColor=error;
            status.Text="Stopping transmission. The cutter may finish buffered moves.";
            operation.Cancel();
        }
        void CanStart() {
            primary.Visible=!attempted && (!startCalibration || retryAvailable);
            primary.Enabled=operation==null && !attempted && (!startCalibration || retryAvailable);
        }
        void BeginWork(bool running) {
            retryAvailable=false;ResultText=null;
            operation=new CancellationTokenSource();
            primary.Visible=!running && !startCalibration;
            secondary.Text=running?"Stop sending":"Cancel check";secondary.Enabled=true;
            primary.Enabled=adjustDepth.Enabled=depth.Enabled=false;
            progress.Value=0;status.ForeColor=navy;
        }
        void EndWork() {
            operation.Dispose();operation=null;
            secondary.Text="Close";secondary.Enabled=true;
            adjustDepth.Enabled=!attempted;
            depth.Enabled=adjustDepth.Checked && !attempted;
            CanStart();
        }
        void OfferRetry(string message,bool repeatJob=false) {
            // Preserve an already reviewed job only if its checks failed before
            // any stroke was submitted. Initial checks return to normal review.
            attempted=false;prepared=repeatJob;retryAvailable=true;
            primary.Text="Try again";
            status.ForeColor=error;
            ResultText=message;
            string action=repeatJob || startCalibration?
                (IsCut?"Try again will recheck and start the cut.":"Try again will repeat the scan."):
                "Choose Try again to repeat the checks.";
            status.Text=message+Environment.NewLine+action;
        }
        void Fail(Exception ex,CameoProtocol protocol=null) {
            prepared=false;
            bool cancelled=ex is OperationCanceledException;
            string msg=cancelled?"Transmission stopped.":ex.Message;
            if(protocol==null || !protocol.MotionStarted) {
                OfferRetry(msg,protocol!=null && !startCalibration && !cancelled);
                return;
            }
            // A failed write can still have reached the cutter. Never replay it.
            status.ForeColor=error;
            status.Text=msg+Environment.NewLine+"A cut may have started. Check the sheet before starting a new job.";
            ResultText="Operation interrupted. Check the CAMEO and sheet before starting a new job.";
        }
        internal static void RequireFreeDevice() {
            // Studio polls the interface between calls. This was observed to
            // interleave tool and status replies, even with an exclusive handle.
            var processes=Process.GetProcessesByName("Silhouette Studio");
            foreach(var process in processes)process.Dispose();
            if(processes.Length!=0)
                throw new IOException("Close Silhouette Studio first. It polls the USB cutter and can mix replies with this job.");
        }
        void ShowDepthStatus() {
            status.Text=adjustDepth.Checked?"The CAMEO will set the AutoBlade depth before registration.":
                state.Tool==0?"No tool detected. The carriage will still follow the paths. Check your custom holder or leave it empty for a dry run.":
                "Tool detection is informational. Check the physical setup. The app will leave the current depth unchanged.";
        }
        async void Prepare() {
            if(operation!=null || attempted)return;
            prepared=false;job=null;state=null;ReportedTool=null;
            BeginWork(false);var token=operation.Token;
            primary.Text="Check again";applied.Text="";
            adjustDepth.Checked=false;depth.Visible=adjustDepth.Visible=false;details.Text="";
            machine.Text="Checking USB…";tool.Text="Carriage 1";
            status.Text=IsCut?"Checking the project and original vector paths…":"Reading the CAMEO…";
            try {
                if(priorRead!=null)await priorRead;
                token.ThrowIfCancellationRequested();
                await Task.Run(delegate {
                    if(IsCut) {
                        offset=registration.Read(device);
                        if(ExpectedCorrection.HasValue && !offset.Equals(ExpectedCorrection.Value))
                            throw new IOException("The saved correction changed. Reopen Calibrate to use the latest values.");
                        var paths=CutPaths.Load(path,digest,token,studio==null?null:studio.WorkerCodes,
                            studio!=null && !studio.External && !studio.Test,CameoUsb.Style(device));
                        if(ExpectedSheet!=null)ExpectedSheet.VerifyPage(paths);
                        if(studio!=null)studio.Verify(paths);
                        job=CutJob.Create(paths,(mode&1)!=0,(mode&2)!=0,red,blue,offset.X,offset.Y,targetIndex,
                            studio!=null && studio.External,studio!=null && studio.Test?studio.Choices:null);
                    }
                    if(mode==4 && ExpectedSheet!=null) {
                        if(ExpectedSheet.registration!=CameoUsb.Style(device))
                            throw new IOException("The cutter has changed. Refresh the marks before scanning.");
                        job=ExpectedSheet.CheckedPage();
                    }
                    token.ThrowIfCancellationRequested();RequireFreeDevice();
                    using(var link=new CameoUsb(device))state=new CameoProtocol(link,token,null,device).Inspect();
                },token);
                token.ThrowIfCancellationRequested();
                machine.Text=(state.Firmware??"CAMEO")+"   ·   "+state.StatusName;
                tool.Text=ReportedTool=state.ToolDisplay;
                if(IsCut) {
                    details.Text=String.Join(Environment.NewLine,job.Layers.Select(l=>String.Format(
                        "{0}   ·   {1} {2}   ·   force {3}   speed {4}   passes {5}",l.Name,l.Paths.Length,l.Paths.Length==1?"path":"paths",l.Force,l.Speed,l.Passes)))+
                        Environment.NewLine+PageLabel+" at the top left of the mat. "+MarkLabel+" marks.";
                    if(studio!=null && !startCalibration)Text="Review cut assignments";
                    if(targetIndex>=0)details.Text=CrossPicker.Names[targetIndex]+" only   ·   Selected strokes"+Environment.NewLine+details.Text;
                    applied.ForeColor=job.PerimeterLimited?error:accent;
                    applied.Text="Registration    "+offset.Description;
                    if(job.PerimeterLimited)applied.Text+=Environment.NewLine+"Perimeter limited to    "+
                        new RegistrationOffset(job.PerimeterX,job.PerimeterY).Description;
                } else if(mode==4) {
                    details.Text="Load the "+PageLabel+" print at the top left of the mat, top edge first. "+
                        MarkLabel+" marks will be scanned. No outlines will be cut.";
                } else {
                    details.Text="USB connection established. "+(state.Status==2?"Load the printed sheet on the mat before cutting.":"Check both the tool and the loaded sheet before cutting.");
                }
                if(mode==0) {
                    if(state.Status!=0)OfferRetry(state.StatusName+". Check the cutter and mat.");
                    else {
                        status.Text=state.StatusName+"   \u00b7   "+state.ToolName;
                        ResultText=machine.Text+"   \u00b7   "+state.ToolName;
                    }
                    return;
                }
                if(state.Status!=0) {
                    OfferRetry(state.Status==2?
                        (startCalibration?"Load the test sheet on the cutting mat.":"Load the matching sheet on the cutting mat."):
                        "Cutter not ready. Check the machine.");
                    return;
                }
                depth.Visible=adjustDepth.Visible=!startCalibration && IsCut && state.Tool==2;
                if(IsCut)depth.Value=job.Depth;
                if(IsCut)ShowDepthStatus();
                else status.Text="This scan moves the mat. A cut job always scans its own sheet again.";
                primary.Text=IsCut?"Start cut":"Start scan";
                prepared=true;
            } catch(Exception ex) {
                machine.Text="Check incomplete";
                Fail(ex);
            } finally {EndWork();}
            // Only the explicit Cut blue action inside Calibrate enters here.
            // StartJob still rechecks the project, saved correction and cutter.
            if(startCalibration && prepared && !IsDisposed)StartJob();
        }
        async void StartJob() {
            if(!prepared || attempted || operation!=null)return;
            int? chosenDepth=adjustDepth.Checked?(int?)depth.Value:null;
            var elapsed=Stopwatch.StartNew();
            TimeSpan cutting=TimeSpan.Zero;
            bool completed=false;
            CameoProtocol protocol=null;
            attempted=true;prepared=false;BeginWork(true);
            secondary.Focus();
            status.Text="Rechecking the CAMEO…";
            var token=operation.Token;
            var ui=new Progress<Tuple<string,int>>(p=>{
                if(operation==null || operation.Token!=token || token.IsCancellationRequested || IsDisposed)return;
                status.Text=p.Item1;progress.Value=p.Item2;
            });
            var reporter=(IProgress<Tuple<string,int>>)ui;
            try {
                await Task.Run(delegate {
                    RequireFreeDevice();
                    if(IsCut) {
                        CutPaths.CheckFile(path,digest);
                        if(!registration.Read(device).Equals(offset))
                            throw new IOException("The calibration changed. Review this cut again.");
                    }
                    token.ThrowIfCancellationRequested();
                    using(var link=new CameoUsb(device)) {
                        protocol=new CameoProtocol(link,token,(s,n)=>reporter.Report(Tuple.Create(s,n)),device);
                        if(IsCut) {
                            protocol.Run(job,chosenDepth);
                            cutting=protocol.CuttingTime;
                        } else if(job==null)protocol.Scan();
                        else protocol.Scan(job.WidthSteps,job.HeightSteps,job.OriginX,job.OriginY,
                            job.SpanX,job.SpanY,job.ArmSteps,job.StrokeSteps);
                    }
                },token);
                token.ThrowIfCancellationRequested();
                completed=true;progress.Value=100;
                if(IsCut && targetIndex>=0)SentCorrection=offset;
                status.Text=ResultText=IsCut?String.Format(
                    "CAMEO ready. {0:0.0} s cutting, {1:0.0} s total. Check the sheet before unloading.",
                    cutting.TotalSeconds,elapsed.Elapsed.TotalSeconds):MarkLabel+" marks confirmed. No paths sent.";
            } catch(Exception ex) {Fail(ex,protocol);}
            finally {EndWork();}
            if(startCalibration && completed)Close();
        }
        protected override void Dispose(bool disposing) {
            base.Dispose(disposing);
            if(disposing){titleFont.Dispose();bold.Dispose();}
        }
    }
}
