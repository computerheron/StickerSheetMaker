using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace StickerSheet {
    // Store only the explicit opens. Selecting, reloading or refreshing a
    // cached tab must not change the order.
    internal sealed class RecentSheets {
        const int Capacity=10;
        readonly string file;
        readonly List<string> paths=new List<string>();
        internal string[] Paths {get{return paths.ToArray();}}
        internal RecentSheets(string file) {
            this.file=file;
            if(file==null)return;
            try {
                if(!File.Exists(file) || new FileInfo(file).Length>65536)return;
                foreach(var path in File.ReadLines(file)) {
                    if(!path.EndsWith(".studio3",StringComparison.OrdinalIgnoreCase) ||
                        paths.Contains(path,StringComparer.OrdinalIgnoreCase))continue;
                    try {
                        if(!String.Equals(path,Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase) ||
                            String.IsNullOrEmpty(Path.GetDirectoryName(path)))continue;
                    } catch(ArgumentException) {continue;}
                      catch(NotSupportedException) {continue;}
                      catch(PathTooLongException) {continue;}
                    paths.Add(path);
                    if(paths.Count==Capacity)break;
                }
            } catch(IOException) {} catch(UnauthorizedAccessException) {} catch(System.Security.SecurityException) {}
        }
        internal void Remember(string[] opened) {
            if(opened.Length==0)return;
            // Batches add their own tabs before all previews are loaded.
            var next=opened.Reverse().Where(File.Exists).Concat(paths).Distinct(StringComparer.OrdinalIgnoreCase).Take(Capacity).ToArray();
            if(paths.SequenceEqual(next))return;
            paths.Clear();paths.AddRange(next);
            if(file==null)return;
            // If settings cannot be written, keep history for this session.
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                var temp=file+".tmp";
                File.WriteAllLines(temp,paths);
                if(File.Exists(file))File.Replace(temp,file,null);
                else File.Move(temp,file);
            } catch(IOException) {} catch(UnauthorizedAccessException) {} catch(System.Security.SecurityException) {}
        }
    }

    internal sealed partial class ProofWindow {
        readonly RecentSheets recent;
        readonly ContextMenuStrip recentMenu=new ContextMenuStrip{ShowImageMargin=false,ShowItemToolTips=true};
        // Each open request owns its own controls, even for the same file.
        sealed class ProofTab {
            public string Path,Key,Printer,Cutter;
            public string[] Colors;
            public string ColorDigest;
            public string StudioResult;
            public bool ShowArt=true;
            public int[] Red,Blue;
            public decimal Copies;
            public bool ShowRed=true,ShowBlue=true,ShowDot=true,ShowMarks=true;
            public CancellationTokenSource Request;
            public bool Reloading;
            public float[] Position;
            public long LastUse;
            public PrintProject Sheet;
            // Only a visible side owns its counterpart. SwitchSide reverses
            // the link, so releasing a tab can never follow a cycle.
            public ProofTab Other;
            public string PairHint;
            public bool Rear {get{return Sheet!=null && Sheet.IsRear;}}
            public void CancelRead() {
                var request=Request;Request=null;Reloading=false;
                if(request!=null)request.Cancel();
            }
            public void Release(){
                CancelRead();
                if(Sheet!=null)Sheet.Dispose();
                Sheet=null;
                if(Other!=null)Other.Release();
            }
        }
        readonly System.Windows.Forms.Timer deviceRefresh=new System.Windows.Forms.Timer{Interval=550};
        Label cutterCaption;
        string deviceError;
        bool checkingCutters;
        string ChosenDevice {get{return cutters.Enabled?cutters.SelectedItem as string:null;}}
        string ChosenStyle {get{return CameoUsb.Style(ChosenDevice);}}
        bool RegistrationReady {
            get {return !checkingCutters && (active==null || !active.HasMarks || active.registration==ChosenStyle);}
        }
        protected override void WndProc(ref Message m) {
            base.WndProc(ref m);
            if(m.Msg==0x219 && deviceRefresh!=null && !closed && Visible) {
                long kind=m.WParam.ToInt64();
                // Coalesce arrival, removal and device-tree changes outside modal jobs.
                if(kind==7 || kind==0x8000 || kind==0x8004){deviceRefresh.Stop();deviceRefresh.Start();}
            }
        }
        void SyncRegistration() {
            if(closed || cutterCaption==null)return;
            string device=ChosenDevice;
            string style=CameoUsb.Style(device);
            bool unmarked=active!=null && active.registration=="none";
            cutterCaption.Text=unmarked?"Cutter   \u00b7   No registration marks":
                style=="classic"?"Cutter   \u00b7   3 registration marks":"Cutter   \u00b7   5a  /  4 registration marks";
            tips.SetToolTip(cutterCaption,unmarked?"This sheet has no registration marks. Direct cutting is unavailable.":
                "The selected cutter determines the marks used in preview, print and cut. Use a matching print.");
            red.UseDevice(device);blue.UseDevice(device);
            if(checkingCutters || active==null || selected==null || selected.Request!=null ||
               !active.HasMarks || active.registration==style)return;
            // Re-read only for a change of guide style. Preserve colors, position,
            // cut settings and copies, just as when returning to a cached tab.
            CaptureTab();
            summary.Text="Updating registration marks\u2026";
            ReadTab(selected,false);
        }
        long use;
        public void Receive(string[] files) {
            if(closed)return;
            if(settingsOpen){afterSettings.Enqueue(files);return;}
            if(files!=null && files.Length>0)OpenFiles(files);
            if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
            BringToFront();Activate();
        }
        void ClosePage(int i) {
            if(i<0 || i>=pages.Count)return;
            var old=pages[i];pages.RemoveAt(i);
            int chosen=pages.IndexOf(selected);
            if(chosen<0)chosen=Math.Min(i,pages.Count-1);
            LoadSelected(chosen);
            old.Release();
        }
        void CaptureTab() {
            CaptureDevices();
            if(active==null || selected==null)return;
            selected.Red=red.RequestedValues();selected.Blue=blue.RequestedValues();
            selected.Position=canvas.Position;
            if(active.hasRed)selected.ShowRed=redVisible.Checked;
            if(active.hasBlue)selected.ShowBlue=blueVisible.Checked;
            if(active.dot)selected.ShowDot=dotVisible.Checked;
            if(active.HasMarks)selected.ShowMarks=marksVisible.Checked;
            if(active.Paper!=null)selected.ShowArt=artVisible.Checked;
        }
        void Bind(ProofTab tab) {
            tab.LastUse=++use;
            active=tab.Sheet;activePath=tab.Path;
            if(active.HasLines) {
                if(tab.Colors!=null && tab.ColorDigest==active.sha256 && tab.Colors.Length==active.lines.Length)
                    active.ApplyColors(tab.Colors);
                else {tab.Colors=null;tab.ColorDigest=null;}
            }
            artVisible.Checked=tab.ShowArt && active.Paper!=null;
            tips.SetToolTip(artVisible,active.studioOnly?
                "Show embedded artwork. Turn Art on before printing an imported Studio sheet.":
                artVisible.AccessibleDescription);
            red.LoadValues(active,tab.Red??active.red);
            blue.LoadValues(active,tab.Blue??active.blue);
            canvas.Display(active,null);canvas.Position=tab.Position;
            redVisible.Enabled=active.hasRed;blueVisible.Enabled=active.hasBlue;
            redVisible.Checked=tab.ShowRed && active.hasRed;
            blueVisible.Checked=tab.ShowBlue && active.hasBlue;
            dotVisible.Enabled=active.dot;
            dotVisible.Checked=tab.ShowDot && active.dot;
            marksVisible.Enabled=active.HasMarks;marksVisible.Checked=tab.ShowMarks && active.HasMarks;
            tips.SetToolTip(marksVisible,active.IsRear && !active.HasMarks?
                "Turn on Back cut in Sheet Maker to add registration marks to the rear.":
                active.registration=="none"?
                "Registration marks were set to None in Sheet Maker. Choose a mark style there to enable direct cutting.":active.studioOnly?
                (active.HasMarks?"Show and print the registration marks for the selected cutter.":
                    "This file has no supported registration marks enabled."):
                "Show and print the registration marks for the selected cutter. Direct cutting requires them.");
            RestoreDevices(tab);
            reset.Enabled=active.hasRed || active.hasBlue;
            summary.Text=SheetSummary(active);
            tips.SetToolTip(summary,summary.Text);
            RefreshOverlay();
            tips.SetToolTip(canvas,"Scroll to zoom. Drag to pan. Double-click to switch between fit and 200%.");
            TrimCache();
        }
        string SheetSummary(PrintProject sheet) {
            string size=sheet.SizeLabel+"   \u00b7   ";
            if(sheet.HasLines && sheet.studioOnly)return size+String.Format("{0} lines   \u00b7   {1} ignored",
                sheet.lines.Length,sheet.lines.Count(v=>v.color=="none"));
            if(sheet.studioOnly)return size+(sheet.studio_printable?"Artwork":"Preview only");
            if(sheet.registration_crosses)return size+CrossPicker.Names[selectedCross];
            return size+String.Format("{0} sticker{1}",sheet.copies,sheet.copies==1?"":"s")+
                (sheet.registration=="none"?"   \u00b7   No marks":"");
        }
        void TrimCache() {
            // Always retain the visible sheet, even during background reloads.
            foreach(var old in pages.Where(t=>t!=selected && t.Sheet!=null && t.Request==null)
                .OrderByDescending(t=>t.LastUse).Skip(2))old.Release();
        }
        void Choose() {
            using(var dialog=new OpenFileDialog{Title="Open sticker sheets",Multiselect=true,
                  Filter="Silhouette Studio projects (*.studio3)|*.studio3",CheckFileExists=true}) {
                if(!String.IsNullOrEmpty(activePath))dialog.InitialDirectory=Path.GetDirectoryName(activePath);
                if(dialog.ShowDialog(this)==DialogResult.OK)OpenFiles(dialog.FileNames);
            }
        }
        void OpenFiles(string[] files) {
            if(files==null)return;
            try {
                var items=files.Where(f=>!String.IsNullOrWhiteSpace(f) &&
                    String.Equals(Path.GetExtension(f),".studio3",StringComparison.OrdinalIgnoreCase))
                    .Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                if(files.Length!=0 && items.Length==0)throw new IOException("Choose a .studio3 file.");
                int start=pages.Count;
                foreach(var file in items)pages.Add(new ProofTab{Path=file});
                LoadSelected(items.Length>0?start:pages.Count-1);
                recent.Remember(items);
            } catch(Exception ex) {
                MessageBox.Show(this,ex.Message,"Cannot open sheets",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
        }
        void Step(int delta) {
            int i=pages.IndexOf(selected)+delta;
            if(i>=0 && i<pages.Count)LoadSelected(i);
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key) {
            if(key==(Keys.Control|Keys.W)){ClosePage(pages.IndexOf(selected));return true;}
            if(key==(Keys.Control|Keys.R) || key==Keys.F5){if(selected!=null)ReadTab(selected,true);return true;}
            if(key==(Keys.Control|Keys.Tab) || key==(Keys.Control|Keys.Shift|Keys.Tab)){
                if(pages.Count>1)LoadSelected((pages.IndexOf(selected)+pages.Count+(((key&Keys.Shift)!=0)?-1:1))%pages.Count);
                return true;
            }
            if(key==Keys.PageDown){Step(1);return true;}
            if(key==Keys.PageUp){Step(-1);return true;}
            if(key==(Keys.Control|Keys.O) || key==(Keys.Control|Keys.T)){Choose();return true;}
            if(key==(Keys.Control|Keys.E) && editLines.Enabled && active!=null && active.HasLines){EditStudioLines();return true;}
            if(key==(Keys.Control|Keys.P)){ShowPrinterSettings();return true;}
            if(key==(Keys.Control|Keys.D0)){canvas.Fit();return true;}
            return base.ProcessCmdKey(ref msg,key);
        }
        void RefreshOverlay() {
            canvas.ShowRed=redVisible.Checked && redVisible.Enabled;
            canvas.ShowBlue=blueVisible.Checked && blueVisible.Enabled;
            if(active!=null) {
                active.IncludeDot=active.dot && dotVisible.Checked;
                active.IncludeMarks=marksVisible.Checked;
                active.ShowArt=artVisible.Checked;
            }
            UpdateLineEditing();
            viewTitle.Text=active!=null && active.IsRear?"Rear preview":
                active!=null && active.studioOnly?"Studio file":
                canvas.ShowRed || canvas.ShowBlue?"Cut preview":
                active!=null && !active.ShowArt?"Art hidden":"Print preview";
            EnableCuts();
            canvas.Invalidate();
        }
        void UpdateZoom() {
            zoom.Text=canvas.Percent+"%";
            minus.Enabled=active!=null && canvas.Percent>100;
            plus.Enabled=active!=null && canvas.Percent<600;
            fit.Enabled=active!=null;
        }
        void ResetProfiles() {
            if(active==null)return;
            selected.Red=selected.Blue=null;
            red.LoadValues(active,active.red);
            blue.LoadValues(active,active.blue);
        }
        static string Identity(string path) {
            var file=new FileInfo(path);
            return file.FullName+"\n"+file.Length+"-"+file.LastWriteTimeUtc.Ticks;
        }
        static string PairedPath(ProofTab tab) {
            const string suffix="_rear";
            string name=Path.GetFileNameWithoutExtension(tab.Path);
            if(tab.Rear) {
                if(name.Length<=suffix.Length || !name.EndsWith(suffix,StringComparison.OrdinalIgnoreCase))return null;
                name=name.Substring(0,name.Length-suffix.Length);
            } else name+=suffix;
            return Path.Combine(Path.GetDirectoryName(tab.Path),name+".studio3");
        }
        static void ValidatePair(PrintProject front,PrintProject rear) {
            if(front.IsRear || !rear.IsRear || front.registration_crosses ||
                Math.Abs(front.width_in-rear.width_in)>.0001 || Math.Abs(front.height_in-rear.height_in)>.0001)
                throw new InvalidDataException("Choose matching front and rear sheets of the same size.");
            if(!String.IsNullOrEmpty(rear.front_sha256) &&
                !String.Equals(rear.front_sha256,front.sha256,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The rear file was made for a different version of this sheet. Export both sides again.");
        }
        void PairUnavailable(ProofTab tab,string reason) {
            tab.PairHint=reason;
            // A disabled button cannot display a tooltip in every Windows theme.
            // Keep the error discoverable without interrupting a print review.
            if(tab==selected && tab.Request==null && tab.Sheet==active) {
                summary.Text=tab.Rear?"Front unavailable":"Rear unavailable";
                tips.SetToolTip(summary,SheetSummary(active)+"\n"+reason);
            }
        }
        void UpdateSideButton() {
            if(switchSide==null)return;
            bool back=active!=null && active.IsRear;
            var other=selected==null?null:selected.Other;
            switchSide.Text=back?"Front":"Rear";
            switchSide.AccessibleName=back?"Show front":"Show rear";
            switchSide.Enabled=!closed && !settingsOpen && active!=null && selected!=null &&
                selected.Request==null && other!=null && other.Sheet!=null && other.Request==null;
            string hint=selected==null?null:selected.PairHint;
            if(other!=null && other.Sheet!=null)hint="Switch to "+Path.GetFileName(other.Path)+". Each side keeps its own cut settings.";
            else if(other!=null && other.Request!=null)hint="Checking the other side.";
            if(String.IsNullOrEmpty(hint))hint=back?"No matching front sheet.":"No matching _rear.studio3 sheet.";
            switchSide.AccessibleDescription=hint;
            tips.SetToolTip(switchSide,hint);
        }
        // Load a possible companion off the UI thread. This must never block
        // printing the visible side or replace a good front with a failed read.
        async void FindOtherSide(ProofTab tab) {
            if(closed || selected!=tab || tab.Request!=null || active==null || active!=tab.Sheet)return;
            var path=PairedPath(tab);
            var other=tab.Other;
            tab.PairHint=null;
            if(other!=null)other.Release();
            if(path==null || active.registration_crosses || !File.Exists(path)) {
                tab.Other=null;
                UpdateSideButton();return;
            }
            if(other==null || !String.Equals(path,other.Path,StringComparison.OrdinalIgnoreCase))
                tab.Other=other=new ProofTab{Path=path};
            var request=new CancellationTokenSource();
            other.Request=request;
            var current=active;
            string style=ChosenStyle;
            UpdateSideButton();
            PrintProject sheet=null;
            try {
                string key=Identity(path);
                sheet=await Task.Run(()=>PrintProject.Read(path,request.Token,style),request.Token);
                if(request.IsCancellationRequested || closed || selected!=tab || current!=active ||
                    tab.Other!=other || other.Request!=request)return;
                if(key!=Identity(path) || tab.Key!=Identity(tab.Path))
                    throw new IOException("A side changed while loading. Reload this tab.");
                ValidatePair(tab.Rear?sheet:current,tab.Rear?current:sheet);
                if(other.Key!=key)other.Red=other.Blue=null;
                other.Key=key;other.Sheet=sheet;sheet=null;
            } catch(OperationCanceledException) {}
              catch(Exception error) {
                if(!request.IsCancellationRequested && selected==tab && current==active && other.Request==request)
                    PairUnavailable(tab,"Cannot pair "+Path.GetFileName(path)+". "+error.Message);
            } finally {
                if(sheet!=null)sheet.Dispose();
                if(other.Request==request)other.Request=null;
                request.Dispose();
                if(!closed && selected==tab)UpdateSideButton();
            }
        }
        void SwitchSide() {
            UpdateSideButton();
            if(!switchSide.Enabled)return;
            var from=selected;var to=from.Other;
            int index=pages.IndexOf(from);
            if(index<0)return;
            try {
                if(Identity(from.Path)!=from.Key || Identity(to.Path)!=to.Key)
                    throw new IOException("A sheet changed. Reload this tab before switching sides.");
            } catch(Exception ex) {
                if(!(ex is IOException || ex is UnauthorizedAccessException || ex is System.Security.SecurityException))throw;
                to.Release();PairUnavailable(from,ex.Message);UpdateSideButton();return;
            }
            CaptureTab();
            to.Cutter=from.Cutter;to.Printer=from.Printer;to.Copies=from.Copies;
            from.Other=null;to.Other=from;
            pages[index]=selected=to;
            tabs.SetPages(pages.Select(t=>t.Path).ToArray(),index);
            Bind(to);SyncRegistration();UpdateSideButton();
        }
        void LoadSelected(int index) {
            if(closed || index< -1 || index>=pages.Count)return;
            tabs.SetPages(pages.Select(t=>t.Path).ToArray(),index);
            ProofTab tab=index<0?null:pages[index];
            if(tab!=null && tab==selected && (active!=null || tab.Request!=null))return;
            if(selected!=null && !selected.Reloading)selected.CancelRead();
            // Keep the opposite side's state, but no background bitmap or
            // worker for it. Only the selected tab keeps both sheets decoded.
            if(selected!=null && selected.Other!=null)selected.Other.Release();
            CaptureTab();selected=tab;
            active=null;activePath=null;
            string path=tab==null?null:tab.Path;
            reset.Enabled=false;
            redVisible.Enabled=blueVisible.Enabled=false;
            dotVisible.Enabled=marksVisible.Enabled=artVisible.Enabled=false;
            dotVisible.Checked=marksVisible.Checked=artVisible.Checked=true;
            redVisible.Checked=blueVisible.Checked=true;
            red.LoadValues(null,new[]{38,8,1});blue.LoadValues(null,new[]{16,8,1});
            RestoreDevices(tab);
            SyncRegistration();
            summary.Text=path==null?"":"Preparing the full sheet…";
            canvas.Display(null,path==null?"Click + or drop a .studio3 file here.\nOpen a Sheet Maker or Silhouette Studio project.":"Loading "+Path.GetFileName(path)+"…");
            RefreshOverlay();
            if(path==null)return;
            if(tab.Sheet!=null){Bind(tab);SyncRegistration();FindOtherSide(tab);return;}
            if(tab.Request==null)ReadTab(tab,false);
        }
        async void ReadTab(ProofTab tab,bool reload) {
            if(closed || !pages.Contains(tab))return;
            tab.CancelRead();
            var request=new CancellationTokenSource();
            tab.Request=request;tab.Reloading=reload;
            string path=tab.Path;
            string style=tab==selected?ChosenStyle:CameoUsb.Style(tab.Cutter??ChosenDevice);
            bool success=false;
            if(reload && selected==tab)summary.Text="Reloading sheet…";
            EnableCuts();
            PrintProject fresh=null;
            try {
                var key=Identity(path);
                fresh=await Task.Run(()=>PrintProject.Read(path,request.Token,style),request.Token);
                if(request.IsCancellationRequested || closed || tab.Request!=request)return;
                if(Identity(path)!=key)throw new IOException("The sheet changed during loading. Open it again.");
                // Replace only a successfully loaded preview. Keep view preferences
                // and restore the two material profiles from the saved project.
                if(selected==tab)CaptureTab();
                if(reload || (tab.Key!=null && tab.Key!=key))tab.Red=tab.Blue=null;
                if(tab.ColorDigest!=fresh.sha256 || !fresh.HasLines){tab.Colors=null;tab.ColorDigest=null;}
                tab.StudioResult=null;
                var prior=tab.Sheet;
                tab.Sheet=fresh;fresh=null;tab.Key=key;
                if(selected==tab)Bind(tab);
                else tab.LastUse=++use;
                if(prior!=null)prior.Dispose();
                success=true;
            } catch(OperationCanceledException) {}
              catch(Exception ex) {
                if(closed || request.IsCancellationRequested || tab.Request!=request)return;
                string message="Could not load "+Path.GetFileName(path)+"\n\n"+ex.Message;
                if(selected==tab && tab.Sheet==null) {
                    canvas.Display(null,message);
                    summary.Text="Right-click the tab to reload.";
                } else if(reload || (tab==selected && !RegistrationReady)) {
                    if(selected==tab)summary.Text=SheetSummary(tab.Sheet);
                    if(settingsOpen)reloadWarnings.Enqueue(message);
                    else MessageBox.Show(this,message,"Unable to reload tab",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                }
            } finally {
                if(fresh!=null)fresh.Dispose();
                if(tab.Request==request){tab.Request=null;tab.Reloading=false;}
                request.Dispose();
                if(!closed) {
                    TrimCache();
                    if(success && tab==selected){SyncRegistration();FindOtherSide(tab);}
                    EnableCuts();
                }
            }
        }
        void PopulateRecentMenu() {
            foreach(var item in recentMenu.Items.Cast<ToolStripItem>().ToArray())item.Dispose();
            var paths=recent.Paths;
            if(paths.Length==0) {
                recentMenu.Items.Add(new ToolStripMenuItem("No recent files"){Enabled=false});
                return;
            }
            foreach(string path in paths) {
                string name=Path.GetFileName(path);
                bool duplicate=paths.Count(p=>String.Equals(Path.GetFileName(p),name,StringComparison.OrdinalIgnoreCase))>1;
                string caption=name.Length>64?name.Substring(0,40)+"\u2026"+name.Substring(name.Length-22):name;
                if(duplicate) {
                    string folder=Path.GetDirectoryName(path);
                    if(folder.Length>48)folder="\u2026"+folder.Substring(folder.Length-47);
                    caption+="   \u00b7   "+folder;
                }
                var item=new ToolStripMenuItem(caption.Replace("&","&&")){ToolTipText=path,AccessibleName=path};
                item.Click+=delegate {
                    if(!File.Exists(path)) {
                        MessageBox.Show(this,"This sheet is missing or unavailable.\n\n"+path,
                            "Recent files",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                        return;
                    }
                    OpenFiles(new[]{path});
                };
                recentMenu.Items.Add(item);
            }
        }
        void BuildTabMenu() {
            recentMenu.Font=Font;
            tabs.RecentMenu=delegate(Point point) {
                PopulateRecentMenu();
                recentMenu.Show(tabs,point);
            };
            tabMenu.ShowImageMargin=false;
            tabMenu.Font=Font;
            TabCommand("Open in Studio",delegate(ProofTab tab){StudioLauncher.Open(tab.Path);});
            TabCommand("Open in Explorer",RevealProject);
            tabMenu.Items.Add(new ToolStripSeparator());
            TabCommand("Reload Tab",delegate(ProofTab tab){ReadTab(tab,true);}).ShortcutKeyDisplayString="Ctrl+R";
            TabCommand("Close Tab",delegate(ProofTab tab){ClosePage(pages.IndexOf(tab));}).ShortcutKeyDisplayString="Ctrl+W";
            tabs.PageMenu=delegate(int i,Point point) {
                if(i<0 || i>=pages.Count)return;
                // A new sheet can arrive while the context menu is open.
                // Keep the clicked tab itself, including for duplicate paths.
                tabMenu.Tag=pages[i];
                tabMenu.Show(tabs,point);
            };
        }
        ToolStripMenuItem TabCommand(string title,Action<ProofTab> command) {
            var item=new ToolStripMenuItem(title);
            item.Click+=delegate {
                var target=tabMenu.Tag as ProofTab;
                if(target==null || !pages.Contains(target))return;
                try {command(target);}
                catch(Exception ex) {
                    MessageBox.Show(this,ex.Message,title,MessageBoxButtons.OK,MessageBoxIcon.Warning);
                }
            };
            tabMenu.Items.Add(item);
            return item;
        }
        static void RevealProject(ProofTab tab) {
            string file=Path.GetFullPath(tab.Path);
            string folder=Path.GetDirectoryName(file);
            if(!Directory.Exists(folder))throw new DirectoryNotFoundException("Cannot find "+folder);
            string explorer=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
            var info=new System.Diagnostics.ProcessStartInfo(explorer,File.Exists(file)?
                "/select,\""+file+"\"":"\""+folder+"\""){UseShellExecute=false};
            using(var explorerProcess=System.Diagnostics.Process.Start(info)) {}
        }
        static void FillList(ComboBox control,string[] names,string message) {
            string old=control.Text;
            control.BeginUpdate();
            try {
                control.Items.Clear();
                if(names.Length>0)control.Items.AddRange(names);
                else control.Items.Add(message);
                control.SelectedIndex=Math.Max(0,control.Items.IndexOf(old));
                control.Enabled=names.Length>0;
            } finally {control.EndUpdate();}
        }
        async Task Devices(ComboBox list,Func<string[]> read,string empty,string unavailable) {
            string[] names;string report=null;
            try {names=await Task.Run(read);}
            catch(IOException e) {
                names=new string[0];empty=unavailable;
                if(list==cutters){report=e.Message;empty="Cutter unavailable";}
            }
            catch(Exception) {names=new string[0];empty=unavailable;}
            if(closed)return;
            // Capture the currently visible tab, including changes made while
            // either query was in flight. The two lists can finish in any order.
            CaptureDevices();
            FillList(list,names,empty);
            RestoreDevices(selected);
            if(list==cutters) {
                checkingCutters=false;
                SyncRegistration();
                bool show=report!=null && deviceError!=report;
                deviceError=report;
                if(show)MessageBox.Show(this,report,"Cutter unavailable",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
            EnableCuts();
        }
        async void RefreshDevices() {
            if(!refresh.Enabled || closed || settingsOpen)return;
            checkingCutters=true;refresh.Enabled=false;
            EnableCuts();
            if(printers.Items.Count==0)FillList(printers,new string[0],"Looking for printers…");
            if(cutters.Items.Count==0)FillList(cutters,new string[0],"Looking for a CAMEO…");
            await Task.WhenAll(
                Devices(printers,PreviewDevices.Printers,"No printers listed","Printer list unavailable"),
                Devices(cutters,PreviewDevices.Cameos,"No USB CAMEO detected","CAMEO list unavailable"));
            if(!closed){refresh.Enabled=true;RequestTool();}
        }
    }
}
