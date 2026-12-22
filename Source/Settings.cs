using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace StickerSheet {
    // This file contains defaults only. Artwork, manual placements and edits
    // are never serialized here, even when "Use current front" is selected.
    internal sealed class MakerSettings {
        internal static readonly string[] EdgeModes=Job.EdgeModes;
        internal static readonly string[] EdgeLabels=Job.EdgeLabels;
        internal const string EdgeHelp="Applies when you add artwork. To change a loaded sticker, choose Edit > Sticker.\n"+
            "Remove background clears everything outside the detected sticker edge.\n"+
            "Remove drop shadow keeps the edge. Choose +border to remove the edge too.";
        internal const string AggressionHelp=Job.AggressionHelp;
        public string EdgeDetection="none";
        public int EdgeAggression=50;
        public decimal Size=2.5m, Inner=.030m, Outer=.025m, Gap=.050m, Join=.18m, Trim=.025m;
        public int Smoothness=100, Marks=0;
        public bool Letter=false, Perimeter=true, FrontDot=true, SavePng=true;
        public bool RedEnabled=true, BlueEnabled=true;
        public int RedForce=38, RedSpeed=8, RedPasses=1;
        public int BlueForce=16, BlueSpeed=8, BluePasses=1;
        public decimal RearClearance=.050m, TileAngle=0m;
        public bool RearDot=true, BackCut=false, Tiling=false, FlipTopBottom=false;
        public int RearRotation=0, RearForce=16, RearSpeed=8, RearPasses=1;
        public decimal Radius=.140m, Brush=.200m, Nudge=.005m;
        public bool LockRed=false, LockBlue=false;

        static void Check(decimal n,decimal low,decimal high,int precision,string name) {
            if(n<low || n>high || Decimal.Round(n,precision)!=n)
                throw new InvalidDataException("Check "+name+". The saved value is outside the supported range or precision.");
        }
        static void CheckCut(int force,int speed,int passes,string name) {
            Check(force,1,40,0,name+" force");
            Check(speed,1,30,0,name+" speed");
            Check(passes,1,10,0,name+" passes");
        }
        internal void Validate() {
            if(Array.IndexOf(EdgeModes,EdgeDetection)<0)throw new InvalidDataException("Unknown edge detection setting.");
            Check(EdgeAggression,0,100,0,"edge aggression");
            Check(Size,.5m,11,1,"overall size");
            Check(Inner,.005m,.25m,3,"inner outline");
            Check(Outer,.005m,.25m,3,"outer outline");
            if(Size<=2*(Inner+Outer))throw new InvalidDataException("Increase overall size or reduce the two outline offsets to leave room for artwork.");
            Check(Gap,.050m,1,3,"sheet gap");
            Check(Join,.08m,.60m,2,"join width");
            Check(Trim,0,.100m,3,"trim distance");
            Check(Smoothness,0,100,0,"smoothness");
            Check(Marks,0,3,0,"registration marks");
            CheckCut(RedForce,RedSpeed,RedPasses,"red");
            CheckCut(BlueForce,BlueSpeed,BluePasses,"blue");
            CheckCut(RearForce,RearSpeed,RearPasses,"back cut");
            Check(RearClearance,-6,6,3,"rear clearance");
            Check(TileAngle,-360,360,1,"tiling angle");
            Check(RearRotation,-360,360,0,"back cut rotation");
            Check(Radius,.010m,1,3,"drag radius");
            Check(Brush,.001m,2.2m,3,"brush diameter");
            Check(Nudge,.001m,.100m,3,"arrow nudge");
        }
        internal Job CreateJob(string path,string autoStyle) {
            return new Job {
                source=path,size=Size,inner=(int)(Inner*1000),outer=(int)(Outer*1000),
                trim=(int)(Trim*1000),gap=(int)(Gap*1000),join=Join,border=EdgeDetection,aggression=EdgeAggression,
                paper=Letter?"letter":"12x12",smoothness=Smoothness,
                registration=Marks==1?"5a":Marks==2?"classic":Marks==3?"none":autoStyle,
                draw_red=RedEnabled,draw_blue=BlueEnabled,draw_dot=FrontDot,draw_perimeter=Perimeter,
                red=new[]{RedForce,RedSpeed,RedPasses},blue=new[]{BlueForce,BlueSpeed,BluePasses}
            };
        }
        internal static string StoragePath {
            get {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "StickerSheetMaker","Defaults.json");
            }
        }
        static JavaScriptSerializer Json() {
            return new JavaScriptSerializer{MaxJsonLength=65536,RecursionLimit=8};
        }
        internal static MakerSettings Load(string path) {
            if(!File.Exists(path))return new MakerSettings();
            if(new FileInfo(path).Length>65536)throw new InvalidDataException("The settings file is too large.");
            var saved=Json().Deserialize<MakerSettings>(File.ReadAllText(path));
            if(saved==null)throw new InvalidDataException("The settings file is empty.");
            saved.Validate();
            return saved;
        }
        internal void Save(string path) {
            Validate();
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            try {
                File.WriteAllText(temp,Json().Serialize(this),new UTF8Encoding(false));
                if(File.Exists(path))File.Replace(temp,path,null);
                else File.Move(temp,path);
            } finally {
                try {File.Delete(temp);} catch(IOException){} catch(UnauthorizedAccessException){}
            }
        }
    }

    internal sealed partial class MainWindow {
        MakerSettings preferences=new MakerSettings();
        int AggressionForNewFiles {get{return (int)aggression.Value;}}
        Job DefaultJob(string source) {
            return preferences.CreateJob(source,detectedRegistration);
        }
        partial void ApplyRearDefaults();
        void RestoreSettings(Job job) {
            bool wasReading=readingValues;
            readingValues=true;
            try {
                size.Value=job.size;inner.Thousandths=job.inner;outer.Thousandths=job.outer;
                gap.Thousandths=job.gap;trim.Thousandths=job.trim;join.Value=job.join;smooth.Value=job.smoothness;
                drawBlue.Checked=job.draw_blue;drawRed.Checked=job.draw_red;
                perimeter.Checked=job.draw_perimeter;dot.Checked=job.draw_dot;
                if(job.source==null) {
                    edge.SelectedIndex=Array.IndexOf(MakerSettings.EdgeModes,job.border);
                    aggression.Value=job.aggression;
                }
                proof.Checked=preferences.SavePng;
                pageSize.SelectedIndex=job.paper=="letter"?1:0;markStyle.SelectedIndex=preferences.Marks;
                for(int i=0;i<3;i++) {
                    blue[i].Value=job.blue[i];
                    red[i].Value=job.red[i];
                }
                ApplyRearDefaults();
            } finally {readingValues=wasReading;}
            Write(String.Format("Defaults applied. Size {0:0.0} in, inner {1:0.000} in, outer {2:0.000} in, gap {3:0.000} in, red {4}, blue {5}.",
                size.Value,inner.Value,outer.Value,gap.Value, String.Join(" / ",job.red),String.Join(" / ",job.blue)));
        }
        readonly Button settingsButton=new Button();

        void LoadSavedDefaults() {
            try {preferences=MakerSettings.Load(MakerSettings.StoragePath);}
            catch(Exception ex) {
                preferences=new MakerSettings();
                Write("Could not load saved defaults. Using factory values for this session. "+ex.Message);
            }
            RestoreSettings(DefaultJob(null));
        }

        void CaptureFront(MakerSettings target) {
            target.Size=size.Value;target.Inner=inner.Value;target.Outer=outer.Value;
            target.Gap=gap.Value;target.Join=join.Value;target.Trim=trim.Value;
            target.Smoothness=(int)smooth.Value;target.EdgeDetection=EdgeForNewFiles;
            target.EdgeAggression=AggressionForNewFiles;
            target.Letter=pageSize.SelectedIndex==1;target.Marks=markStyle.SelectedIndex;
            target.Perimeter=perimeter.Checked;target.FrontDot=dot.Checked;target.SavePng=proof.Checked;
            target.RedEnabled=drawRed.Checked;target.BlueEnabled=drawBlue.Checked;
            target.RedForce=(int)red[0].Value;target.RedSpeed=(int)red[1].Value;target.RedPasses=(int)red[2].Value;
            target.BlueForce=(int)blue[0].Value;target.BlueSpeed=(int)blue[1].Value;target.BluePasses=(int)blue[2].Value;
        }
        void AcceptDefaults(MakerSettings saved,bool apply) {
            // Unopened backs inherit lazily. Preserve this sheet's old settings
            // without rendering it when only future defaults are being saved.
            if(!apply && rearPlan==null && InputText.Length!=0)rearPlan=RearState;
            if(saved.EdgeDetection!=preferences.EdgeDetection)
                edge.SelectedIndex=Array.IndexOf(MakerSettings.EdgeModes,saved.EdgeDetection);
            if(saved.EdgeAggression!=preferences.EdgeAggression)
                aggression.Value=saved.EdgeAggression;
            preferences=saved;
            if(apply) {
                RestoreSettings(DefaultJob(null));
                InvalidateResult();
            }
        }
        void OpenSettings(object sender,EventArgs e) {
            if(Busy)return;
            previewDelay.Stop();
            try {
                using(var dialog=new DefaultsDialog(preferences,CaptureFront,InputText.Length!=0)) {
                    if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                    AcceptDefaults(dialog.Saved,dialog.ApplyNow);
                    Write("Settings saved. New designs use your saved sticker defaults.");
                }
            } finally {
                if(pending)ArmPreview(15);
            }
        }
    }

    internal sealed partial class EditDialog {
        internal void ApplyToolDefaults(MakerSettings defaults) {
            radius.Value=defaults.Radius;
            preferredBrush=defaults.Brush;
            SyncBrushLimit();
            lockRed.Checked=defaults.LockRed;
            lockBlue.Checked=defaults.LockBlue;
        }
    }

    internal sealed class DefaultsDialog : Form {
        readonly TabControl tabs=new TabControl();
        readonly CheckBox apply=new CheckBox();
        readonly ToolTip hints=new ToolTip{InitialDelay=350,AutoPopDelay=8000};
        static readonly Color Ink=Color.FromArgb(28,44,62), Muted=Color.FromArgb(74,92,112);
        Action<MakerSettings> loadFields,readFields;
        internal MakerSettings Saved {get;private set;}
        internal bool ApplyNow {get{return apply.Checked;}}
        TabPage Page(string title) {
            var page=new TabPage(title){BackColor=Color.White};
            tabs.TabPages.Add(page);
            return page;
        }
        T Add<T>(Control parent,T item,int x,int y,int w,int h,string help=null) where T:Control {
            item.SetBounds(x,y,w,h);
            parent.Controls.Add(item);
            if(!String.IsNullOrEmpty(help)) {
                hints.SetToolTip(item,help);
                item.AccessibleDescription=help;
                foreach(Control child in item.Controls)hints.SetToolTip(child,help);
            }
            return item;
        }
        Label Note(Control parent,string title,int x,int y,int w,int h=26) {
            return Add(parent,new Label{Text=title,UseMnemonic=false,ForeColor=Muted,
                TextAlign=ContentAlignment.MiddleLeft},x,y,w,h);
        }
        GroupBox Section(Control parent,string title,int x,int y,int w,int h) {
            return Add(parent,new GroupBox{Text=title,ForeColor=Ink},x,y,w,h);
        }
        NumericUpDown Number(Control page,string title,int x,int y,int width,decimal lo,decimal hi,decimal step,int precision,
            Func<MakerSettings,decimal> get,Action<MakerSettings,decimal> set,string tip=null) {
            var n=precision==3?(NumericUpDown)new InchNumber():new NumericUpDown();
            n.DecimalPlaces=precision;n.Minimum=lo;n.Maximum=hi;n.Increment=step;
            n.TextAlign=HorizontalAlignment.Right;
            n.AccessibleName=title;
            Add(page,n,x,y,width,27,tip);
            loadFields+=d=>n.Value=get(d);
            readFields+=d=>set(d,Decimal.Round(n.Value,precision,MidpointRounding.AwayFromZero));
            return n;
        }
        void Measure(Control panel,int y,string title,decimal lo,decimal hi,decimal step,int precision,
            Func<MakerSettings,decimal> get,Action<MakerSettings,decimal> set,string units="in",string tip=null) {
            Note(panel,title,15,y,146);
            Number(panel,title,164,y,88,lo,hi,step,precision,get,set,tip);
            Note(panel,units,258,y,34);
        }
        void Toggle(Control panel,int x,int y,int width,string title,
            Func<MakerSettings,bool> get,Action<MakerSettings,bool> set,string tip=null) {
            var c=Add(panel,new CheckBox {Text=title,AccessibleName=title},x,y,width,27,tip);
            loadFields+=d=>c.Checked=get(d);
            readFields+=d=>set(d,c.Checked);
        }
        void Choice(Control panel,int y,string title,string[] values,
            Func<MakerSettings,int> get,Action<MakerSettings,int> set) {
            Note(panel,title,15,y,131);
            var c=Add(panel,new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,
                AccessibleName=title},148,y,141,27);
            c.Items.AddRange(values);
            loadFields+=d=>c.SelectedIndex=get(d);
            readFields+=d=>set(d,c.SelectedIndex);
        }

        void Front() {
            var page=Page("Sticker and sheet");
            var design=Section(page,"Sticker",12,10,305,306);
            Measure(design,22,"Overall size",.5m,11,.1m,1,d=>d.Size,(d,v)=>d.Size=v);
            Measure(design,54,"Inner outline",.005m,.250m,.005m,3,d=>d.Inner,(d,v)=>d.Inner=v);
            Measure(design,86,"Outer outline",.005m,.250m,.005m,3,d=>d.Outer,(d,v)=>d.Outer=v);
            Measure(design,118,"Smoothness",0,100,1,0,d=>d.Smoothness,(d,v)=>d.Smoothness=(int)v,"");
            Measure(design,150,"Join width",.08m,.60m,.01m,2,d=>d.Join,(d,v)=>d.Join=v);
            Measure(design,182,"Trim distance",0,.100m,.001m,3,d=>d.Trim,(d,v)=>d.Trim=v);
            Note(design,"Edge Detection for new stickers",15,213,274,21);
            var edge=Add(design,new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,
                AccessibleName="Edge Detection"},15,236,274,27,MakerSettings.EdgeHelp);
            edge.Items.AddRange(MakerSettings.EdgeLabels);
            var label=Note(design,"Aggression",15,267,82);
            var amount=Note(design,"",253,267,36);
            var aggression=Add(design,new AggressionSlider(edge,label,amount),99,267,152,27,MakerSettings.AggressionHelp);
            loadFields+=d=>edge.SelectedIndex=Array.IndexOf(MakerSettings.EdgeModes,d.EdgeDetection);
            readFields+=d=>d.EdgeDetection=MakerSettings.EdgeModes[edge.SelectedIndex];
            loadFields+=d=>aggression.Value=d.EdgeAggression;
            readFields+=d=>d.EdgeAggression=aggression.Value;

            var sheet=Section(page,"Sheet",331,10,305,306);
            Choice(sheet,29,"Paper",new[]{"12 × 12 in","Letter"},d=>d.Letter?1:0,(d,v)=>d.Letter=v==1);
            Choice(sheet,68,"Registration",new[]{"Auto","CAMEO 5a","CAMEO 3 / 4 / 5","None"},d=>d.Marks,(d,v)=>d.Marks=v);
            Measure(sheet,107,"Sheet gap",.050m,1,.005m,3,d=>d.Gap,(d,v)=>d.Gap=v);
            Toggle(sheet,15,146,275,"Cut perimeter",d=>d.Perimeter,(d,v)=>d.Perimeter=v);
            Toggle(sheet,15,185,275,"Front alignment dot",d=>d.FrontDot,(d,v)=>d.FrontDot=v);
            Toggle(sheet,15,224,275,"Save a PNG sheet preview",d=>d.SavePng,(d,v)=>d.SavePng=v);
            Note(sheet,"Auto matches the connected cutter.",15,262,280);
        }

        void Profiles() {
            var page=Page("Cut profiles");
            var panel=Section(page,"Front and rear cuts",12,10,624,209);
            Note(panel,"Enabled",18,24,130);
            Note(panel,"Force",248,24,84);Note(panel,"Speed",376,24,84);Note(panel,"Passes",504,24,84);
            Toggle(panel,18,57,214,"Red · Cut 1",d=>d.RedEnabled,(d,v)=>d.RedEnabled=v);
            Number(panel,"Red force",248,57,94,1,40,1,0,d=>d.RedForce,(d,v)=>d.RedForce=(int)v);
            Number(panel,"Red speed",376,57,94,1,30,1,0,d=>d.RedSpeed,(d,v)=>d.RedSpeed=(int)v);
            Number(panel,"Red passes",504,57,94,1,10,1,0,d=>d.RedPasses,(d,v)=>d.RedPasses=(int)v);

            Toggle(panel,18,107,214,"Blue · Cut 2",d=>d.BlueEnabled,(d,v)=>d.BlueEnabled=v);
            Number(panel,"Blue force",248,107,94,1,40,1,0,d=>d.BlueForce,(d,v)=>d.BlueForce=(int)v);
            Number(panel,"Blue speed",376,107,94,1,30,1,0,d=>d.BlueSpeed,(d,v)=>d.BlueSpeed=(int)v);
            Number(panel,"Blue passes",504,107,94,1,10,1,0,d=>d.BluePasses,(d,v)=>d.BluePasses=(int)v);

            Toggle(panel,18,157,214,"Back cut",d=>d.BackCut,(d,v)=>d.BackCut=v);
            Number(panel,"Back force",248,157,94,1,40,1,0,d=>d.RearForce,(d,v)=>d.RearForce=(int)v);
            Number(panel,"Back speed",376,157,94,1,30,1,0,d=>d.RearSpeed,(d,v)=>d.RearSpeed=(int)v);
            Number(panel,"Back passes",504,157,94,1,10,1,0,d=>d.RearPasses,(d,v)=>d.RearPasses=(int)v);

            Note(page,"The front perimeter uses the red profile even when the red sticker line is off.",24,233,601);
            Note(page,"Back cut adds registration marks and two blue lines per sticker to the rear sheet.",24,267,601);
        }

        void BackAndTools() {
            var page=Page("Rear logos and editor");
            var rear=Section(page,"Rear sheet",12,10,305,306);
            Choice(rear,29,"Flip sheet",new[]{"Left to right","Top to bottom"},d=>d.FlipTopBottom?1:0,(d,v)=>d.FlipTopBottom=v==1);
            Measure(rear,68,"Default Edge Clearance",-6,6,.005m,3,d=>d.RearClearance,(d,v)=>d.RearClearance=v,"in",
                "Used for the initial fit at 100%. Negative values allow bleed. Moving or rotating keeps the logo size.");
            Measure(rear,107,"Back cut rotation",-360,360,1,0,d=>d.RearRotation,(d,v)=>d.RearRotation=(int)v,"°");
            Toggle(rear,15,146,275,"Tiling",d=>d.Tiling,(d,v)=>d.Tiling=v);
            Measure(rear,181,"Tiling angle",-360,360,1,1,d=>d.TileAngle,(d,v)=>d.TileAngle=v,"\u00b0",
                "Angle of the repeating artwork relative to each sticker. The back cuts have a separate angle.");
            Toggle(rear,15,215,275,"Rear alignment dot",d=>d.RearDot,(d,v)=>d.RearDot=v);
            Note(rear,"Choose how you turn the paper over. Logo lettering stays readable.",15,246,268,50);

            var editor=Section(page,"Editing tools",331,10,305,306);
            Measure(editor,29,"Drag radius",.010m,1,.010m,3,d=>d.Radius,(d,v)=>d.Radius=v);
            Measure(editor,68,"Brush diameter",.001m,2.2m,.010m,3,d=>d.Brush,(d,v)=>d.Brush=v);
            Measure(editor,107,"Arrow nudge",.001m,.100m,.001m,3,d=>d.Nudge,(d,v)=>d.Nudge=v,"in",
                "How far the selection moves for each arrow key press.");
            Toggle(editor,15,146,126,"Lock red",d=>d.LockRed,(d,v)=>d.LockRed=v);
            Toggle(editor,154,146,136,"Lock blue",d=>d.LockBlue,(d,v)=>d.LockBlue=v);
            Note(editor,"Brush diameter is limited to one fifth of the sticker width. Logo + and - adjust the size in 5% steps.",15,182,268,92);
        }

        internal MakerSettings ReadFields() {
            var draft=new MakerSettings();
            readFields(draft);
            return draft;
        }
        internal void SaveTo(string path) {
            MakerSettings draft=ReadFields();
            draft.Save(path);
            Saved=draft;
        }
        Button ActionButton(string label,int x,int w,EventHandler action) {
            var b=Add(this,new Button{Text=label,UseVisualStyleBackColor=true},x,466,w,33);
            if(action!=null)b.Click+=action;
            return b;
        }
        internal DefaultsDialog(MakerSettings saved,Action<MakerSettings> captureFront,bool hasSheet) {
            SuspendLayout();
            Text="Sheet Maker settings";
            Font=new Font("Segoe UI",9.5f);
            BackColor=Color.FromArgb(245,247,250);ForeColor=Ink;
            ShowInTaskbar=false;ShowIcon=false;
            StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.FixedDialog;
            MaximizeBox=false;MinimizeBox=false;
            AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
            ClientSize=new Size(690,514);
            Note(this,"Saved defaults load at startup and when you choose Defaults. New stickers use the saved dimensions.",16,8,658,40);
            Add(this,tabs,16,53,658,361);
            Front();Profiles();BackAndTools();
            loadFields(saved);
            apply.Text="Also apply to this sheet, all rear copies and the selected sticker";
            apply.Checked=!hasSheet;apply.Enabled=hasSheet;
            Add(this,apply,18,424,656,29,"Reset rear clearance, tiling, tile angle and cut rotation for every copy. Keep assigned logos, drag offsets and the dimensions of other designs.");
            ActionButton("Use current front",16,153,delegate {
                var draft=ReadFields();
                captureFront(draft);loadFields(draft);
                tabs.SelectedIndex=0;
            }).AccessibleDescription="Copy front settings from the main window into these fields. Rear and editor defaults stay as entered.";
            ActionButton("Factory values",177,131,delegate {loadFields(new MakerSettings());});
            var save=ActionButton("Save defaults",425,133,delegate {
                try {
                    SaveTo(MakerSettings.StoragePath);
                    DialogResult=DialogResult.OK;
                } catch(Exception ex) {
                    MessageBox.Show(this,ex.Message,"Could not save settings",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                }
            });
            save.UseVisualStyleBackColor=false;save.FlatStyle=FlatStyle.Flat;save.FlatAppearance.BorderSize=0;
            save.ForeColor=Color.White;save.BackColor=Color.FromArgb(29,95,171);
            var cancel=ActionButton("Cancel",566,108,null);cancel.DialogResult=DialogResult.Cancel;
            AcceptButton=save;CancelButton=cancel;
            Disposed+=delegate{hints.Dispose();};
            ResumeLayout(true);
            Load+=delegate {
                var area=Screen.FromControl(this).WorkingArea;
                if(Width<=area.Width && Height<=area.Height)return;
                AutoScroll=true;
                AutoScrollMinSize=ClientSize;
                Size=new Size(Math.Min(Width,area.Width),Math.Min(Height,area.Height));
            };
        }
    }
}
