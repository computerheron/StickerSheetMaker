using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace StickerSheet {
    internal sealed class CalibrationDialog : Form {
        readonly Font heading=new Font("Segoe UI Semibold",12f);
        readonly Font bold=new Font("Segoe UI Semibold",9.75f);
        readonly Font small=new Font("Segoe UI",9f);
        static readonly Color Navy=Color.FromArgb(29,48,72),Accent=Color.FromArgb(30,96,164),
            Muted=Color.FromArgb(75,94,115),Error=Color.FromArgb(157,56,29),Pale=Color.FromArgb(236,244,252),
            Green=Color.FromArgb(0,114,104),Blue=Color.FromArgb(52,92,186);
        readonly string device;
        readonly RegistrationStore store;
        RegistrationOffset current;
        internal RegistrationOffset Current { get {return current;} }
        internal Action Saved;
        Action updateCut;
        readonly Label savedLine;
        string lastSent;
        bool invalid;
        internal RegistrationOffset Proposed {get;private set;}
        bool damaged;
        readonly Button save,open;
        readonly CrossPicker picker;
        readonly CutCard blue;
        readonly Label cutNote;
        readonly ToolTip tips=new ToolTip{ShowAlways=true};
        internal int Target {get{return picker.Target;}}
        internal int[] BlueValues {get{return blue.ReadValues();}}
        internal int[] BlueProfile {get{return blue.RequestedValues();}}
        internal void ShowTool(string text){blue.ShowTool(text);}
        readonly Label result,hint,how;
        readonly ComboBox units,method,paper;
        readonly Label paperGuide;
        internal Action SheetChanged;
        internal bool Letter {get{return paper.SelectedIndex==1;}}
        internal string SheetFile {get;private set;}
        readonly NumericUpDown[] boxes=new NumericUpDown[2];
        readonly Label[] labels=new Label[2];
        // Both input modes reuse the same controls. Preserve exact step values
        // while switching units or comparing a measurement to a manual shift.
        readonly decimal[] measured=new decimal[2],manual=new decimal[2];
        bool updating,dirty;
        int unit;
        internal static string SheetPath {get{return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Examples","Registration-Check.studio3");}}
        internal static string LetterSheetPath {get{return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Examples","Registration-Check-Letter.studio3");}}
        internal static string PathFor(bool letter) {return letter?LetterSheetPath:SheetPath;}
        internal bool OpenSheet {get;private set;}
        bool Direct {get{return method.SelectedIndex==1;}}
        decimal[] Values {get{return Direct?manual:measured;}}
        internal static bool TestSheet(string path) {
            return String.Equals(path,SheetPath,StringComparison.OrdinalIgnoreCase) ||
                   String.Equals(path,LetterSheetPath,StringComparison.OrdinalIgnoreCase);
        }
        T Add<T>(Control parent,T c,int x,int y,int width,int height) where T:Control {
            c.SetBounds(x,y,width,height);parent.Controls.Add(c);return c;
        }
        Label Line(Control parent,string text,int x,int y,int w,int h,Font font,Color color) {
            return Add(parent,new Label{Text=text,ForeColor=color,Font=font,UseMnemonic=false,
                TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true},x,y,w,h);
        }
        Button ButtonAt(string caption,int x,int y,int width,Action click) {
            var b=Add(this,new Button{Text=caption,UseVisualStyleBackColor=true},x,y,width,34);
            b.Click+=delegate{click();};return b;
        }
        ComboBox Choice(string name,int x,int y,int width,params string[] values) {
            var c=Add(this,new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName=name},x,y,width,27);
            c.Items.AddRange(values);c.SelectedIndex=0;return c;
        }
        internal CalibrationDialog(string device,RegistrationStore store,bool sheetOpen=false,int target=0,int[] values=null,string tool=null,bool legacy=false,bool letter=false) {
            this.device=device;this.store=store;
            SuspendLayout();
            AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
            Text="Calibrate registration";ShowIcon=ShowInTaskbar=false;MaximizeBox=MinimizeBox=false;
            StartPosition=FormStartPosition.CenterParent;FormBorderStyle=FormBorderStyle.FixedDialog;
            Font=new Font("Segoe UI",9.5f);ForeColor=Navy;BackColor=Color.White;ClientSize=new Size(758,636);
            if(device!=null) {
                try {current=store.Read(device);}catch(IOException){damaged=true;}
            }
            manual[0]=current.X;manual[1]=current.Y;
            Line(this,device??"Registration test sheet",20,7,718,29,heading,Navy);
            savedLine=Line(this,device==null?"Select a connected cutter in Devices to save a correction.":
                damaged?"Unreadable correction. Use Reset and Save to restore zero.":"Saved correction    "+current.Description,
                20,36,718,24,bold,damaged?Error:Accent);
            var guide=Add(this,new Panel{BackColor=Pale},20,69,718,60);
            Line(guide,"Size",14,12,42,34,bold,Navy);
            paper=Add(guide,new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="Calibration sheet size"},
                56,17,160,27);
            paper.Items.AddRange(new[]{"12 \u00d7 12 in","Letter   8.5 \u00d7 11 in"});
            paper.SelectedIndex=letter?1:0;
            tips.SetToolTip(paper,"Choose the size of the printed test sheet. Both the preview and Cut blue use this size.");
            paperGuide=Line(guide,"",230,5,316,50,Font,Navy);
            open=Add(guide,new Button{UseVisualStyleBackColor=true},554,13,150,34);
            SetSheet(sheetOpen,legacy);
            paper.SelectedIndexChanged+=delegate {
                lastSent=null;
                SetSheet(false,false);
                if(SheetChanged!=null)SheetChanged();
                if(updateCut!=null)updateCut();
            };
            open.Click+=delegate{OpenTest();};
            picker=Add(this,new CrossPicker(Font,bold,target),20,141,354,190);
            blue=Add(this,new CutCard("Blue",Color.FromArgb(24,83,184),Font,bold,tips),384,141,354,190);
            blue.UseDevice(device);
            blue.LoadCalibration(values??new[]{16,8,1});
            ShowTool(tool);
            tips.SetToolTip(blue.Cut,"Start the selected cross immediately with the saved correction and current blade depth.");
            cutNote=Line(this,"",20,334,718,26,bold,Accent);
            Line(this,"Input",20,371,51,27,bold,Navy);
            method=Choice("Input mode",73,372,284,"Measured cut error","Set correction directly");
            Line(this,"Units",391,371,51,27,bold,Navy);
            units=Choice("Units",448,372,290,"Ticks on the test sheet","Inches","Millimeters");
            how=Line(this,"",20,405,718,42,Font,Muted);
            var panel=Add(this,new Panel{BackColor=Color.FromArgb(245,248,251)},20,455,718,78);
            AddAxis(panel,0,15,"X     \u2212 Left   /   + Right",Green);
            AddAxis(panel,1,374,"Y     \u2212 Up   /   + Down",Blue);
            result=Line(this,"",20,538,718,25,bold,Accent);
            hint=Line(this,"",20,565,718,24,Font,Muted);
            var reset=ButtonAt("Reset to zero",20,593,130,ResetValues);
            reset.Enabled=device!=null;
            save=ButtonAt("Save correction",441,593,171,SaveProfile);
            save.Font=bold;save.BackColor=Accent;save.ForeColor=Color.White;save.FlatStyle=FlatStyle.Flat;
            save.FlatAppearance.BorderSize=0;
            CancelButton=ButtonAt("Cancel",622,593,116,Close);
            units.SelectedIndexChanged+=delegate{UpdateFields();};
            method.SelectedIndexChanged+=delegate{UpdateFields();};
            Load+=delegate{
                var area=Screen.FromControl(this).WorkingArea;
                if(Width>area.Width || Height>area.Height) {
                    AutoScroll=true;AutoScrollMinSize=ClientSize;
                    Size=new Size(Math.Min(Width,area.Width),Math.Min(Height,area.Height));CenterToScreen();
                }
            };
            if(damaged)method.SelectedIndex=1;
            UpdateFields();
            ResumeLayout(true);
        }
        internal void SetSheet(bool sheetOpen,bool legacy,string path=null) {
            SheetFile=path??PathFor(Letter);
            open.Text=sheetOpen?"Show test sheet":"Open test sheet";
            string length=Letter?"3.71":legacy?"2.5":"5.46";
            paperGuide.Text="Print the "+length+" in crosses at actual size.\n"+
                (Letter?"Align the sheet with the mat's top left corner.":"Load the sheet top edge first on the mat.");
        }
        internal void SetCross(int target,int[] settings) {
            blue.LoadCalibration(settings);
            picker.Choose(target);
        }
        internal void ConfigureCut(Func<int,string> blocked,Action run) {
            updateCut=delegate {
                string reason=damaged?"Reset the damaged correction to zero and save before cutting.":blocked(Target);
                if(reason==null && invalid)reason="Check the reading before testing the correction.";
                if(reason==null && dirty)reason="Save correction to apply these values before cutting the next cross.";
                blue.Cut.Enabled=reason==null;
                cutNote.Text=reason??("Cut blue starts immediately.   "+(lastSent??"Keep the mat path clear."));
                cutNote.ForeColor=reason==null?Accent:Error;
            };
            picker.Changed+=updateCut;
            blue.Cut.Click+=delegate {
                updateCut();
                if(!blue.Cut.Enabled)return;
                blue.Cut.Enabled=false;
                try {run();}
                catch(Exception e) {MessageBox.Show(this,e.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning);}
                finally {if(!IsDisposed) {updateCut();boxes[0].Focus();boxes[0].Select(0,boxes[0].Text.Length);}}
            };
            updateCut();
        }
        internal void ShowSent(RegistrationOffset sent) {
            lastSent="Last cut sent    "+CrossPicker.Names[Target]+"    \u00b7    "+sent.Description;
            if(updateCut!=null)updateCut();
        }
        void AddAxis(Panel panel,int axis,int x,string title,Color ink) {
            Line(panel,title,x,6,287,24,bold,ink);
            var box=boxes[axis]=Add(panel,new NumericUpDown{Minimum=-9999,Maximum=9999,
                TextAlign=HorizontalAlignment.Right,AccessibleName=axis==0?"Horizontal X":"Vertical Y"},x,36,145,26);
            labels[axis]=Line(panel,"",x+156,35,125,27,small,Muted);
            Action<decimal> change=delegate(decimal value) {
                Values[axis]=value/RegistrationOffset.Units(unit);
                Calculate();
            };
            box.ValueChanged+=delegate{if(!updating)change(box.Value);};
            box.TextChanged+=delegate{
                if(updating || !box.Focused)return;
                decimal n;
                if(decimal.TryParse(box.Text,out n) && n>=box.Minimum && n<=box.Maximum)
                    change(n);
                else InvalidReading("Enter a signed number for each axis.");
            };
            box.Validated+=delegate{if(!updating)Calculate();};
        }
        void UpdateFields() {
            updating=true;
            unit=units.SelectedIndex;
            int digits=unit==0?0:unit==1?4:2;
            decimal scale=RegistrationOffset.Units(unit);
            for(int a=0;a<2;a++) {
                var box=boxes[a];
                box.DecimalPlaces=digits;box.Increment=Math.Round(scale,digits);
                box.Value=Math.Max(box.Minimum,Math.Min(box.Maximum,Math.Round(Values[a]*scale,digits,MidpointRounding.AwayFromZero)));
            }
            how.Text=Direct?"Enter the total shift you want. This replaces the saved correction. Positive X moves the cut right and positive Y moves it down.":
                "Enter only the error on the latest cross. Read X where the vertical cut meets the green scales and Y where the horizontal cut meets the blue scales.";
            updating=false;Calculate();
        }
        void ResetValues() {
            manual[0]=manual[1]=0;
            method.SelectedIndex=1;
            UpdateFields();
        }
        void Calculate() {
            save.Enabled=false;
            result.ForeColor=Accent;hint.ForeColor=Muted;
            bool inRange=true;
            dirty=false;
            for(int a=0;a<2;a++) {
                int v=RegistrationOffset.Steps(Values[a]);
                labels[a].Text=v==0?"centered":RegistrationOffset.Direction(v,a==0);
                bool valid=Math.Abs(v)<=RegistrationOffset.Limit;
                inRange&=valid;
                labels[a].ForeColor=valid?(a==0?Green:Blue):Error;
                boxes[a].ForeColor=valid?Navy:Error;
                dirty|=v!=(Direct?(a==0?current.X:current.Y):0);
            }
            if(!inRange) {
                InvalidReading("The reading exceeds \u00b120 ticks (\u00b11.00 mm). Check the units and sheet setup.");return;
            }
            try {
                Proposed=Direct?new RegistrationOffset(RegistrationOffset.Steps(manual[0]),RegistrationOffset.Steps(manual[1])):
                    current.Correct(measured[0],measured[1]);
            } catch(ArgumentOutOfRangeException) {
                InvalidReading("The combined correction exceeds \u00b11.00 mm. Check the existing shift and retest.");return;
            }
            result.Text=(dirty?"Unsaved correction    ":"Test correction    ")+Proposed.Description;
            hint.Text="One tick equals 0.05 mm (about 0.002 in). Save the correction before testing it.";
            if(damaged && (!Direct || !Proposed.Zero)) {
                InvalidReading("Reset to zero and save before taking a new measurement.");return;
            }
            invalid=false;
            save.Enabled=device!=null && (damaged || !Proposed.Equals(current));
            if(updateCut!=null)updateCut();
        }
        void InvalidReading(string message) {
            save.Enabled=false;
            hint.ForeColor=Error;result.ForeColor=Error;
            result.Text="Check the measurement";hint.Text=message;
            invalid=true;
            if(updateCut!=null)updateCut();
        }
        void SaveProfile() {
            if(device==null || !save.Enabled)return;
            try {
                store.Save(device,Proposed);
                var verified=store.Read(device);
                if(!verified.Equals(Proposed))throw new IOException("The saved correction did not match the requested shift.");
                current=verified;damaged=false;
                // A new measurement is a residual against the verified profile.
                // Keep the dialog open to try the next cross without re-entering it.
                measured[0]=measured[1]=0;
                manual[0]=current.X;manual[1]=current.Y;
                savedLine.Text="Saved correction    "+current.Description;
                savedLine.ForeColor=Accent;
                ((Button)CancelButton).Text="Close";
                UpdateFields();
                if(Saved!=null)Saved();
            } catch(Exception ex) {
                MessageBox.Show(this,"Could not save the correction.\n\n"+ex.Message,Text,MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
        }
        void OpenTest() {
            if(!File.Exists(SheetFile)) {
                MessageBox.Show(this,"Cannot find the test sheet. Restore "+Path.GetFileName(SheetFile)+" or close its tab and open the bundled sheet.",Text,MessageBoxButtons.OK,MessageBoxIcon.Warning);
                return;
            }
            if(dirty && System.Windows.Forms.MessageBox.Show(this,"Show the test sheet and discard the changes in this dialog?",Text,
                MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            OpenSheet=true;Close();
        }
        protected override void Dispose(bool disposing) {
            base.Dispose(disposing);
            if(disposing){tips.Dispose();heading.Dispose();bold.Dispose();small.Dispose();}
        }
    }
}
