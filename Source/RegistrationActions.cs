using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace StickerSheet {
    internal sealed class CrossPicker : Panel {
        internal static readonly string[] Names={"Top left","Top right","Center","Bottom left","Bottom right"};
        readonly RadioButton[] buttons=new RadioButton[5];
        internal int Target {get;private set;}
        internal event Action Changed;
        internal CrossPicker(Font regular,Font strong,int target) {
            Size=new Size(354,190);BackColor=Color.FromArgb(242,247,252);Font=regular;
            var color=Color.FromArgb(30,96,164);
            Controls.Add(new Label{Text="Choose a cross",Bounds=new Rectangle(16,4,314,31),
                Font=strong,ForeColor=color,TextAlign=ContentAlignment.MiddleLeft});
            int[] xx={16,200,108,16,200};
            int[] yy={41,41,91,141,141};
            for(int i=0;i<5;i++) {
                int k=i;
                var button=buttons[i]=new RadioButton{Text=Names[i],Appearance=Appearance.Button,
                    FlatStyle=FlatStyle.Flat,TextAlign=ContentAlignment.MiddleCenter,AutoCheck=false,
                    AccessibleName="Calibration cross "+Names[i],Bounds=new Rectangle(xx[i],yy[i],138,35)};
                button.Click+=delegate{Choose(k);};
                button.FlatAppearance.BorderColor=Color.FromArgb(182,201,220);
                button.FlatAppearance.CheckedBackColor=color;
                button.FlatAppearance.MouseOverBackColor=Color.FromArgb(208,227,245);
                Controls.Add(button);
            }
            Choose(target>=0 && target<buttons.Length?target:0);
        }
        internal void Choose(int k) {
            if(k<0 || k>=buttons.Length)return;
            Target=k;
            for(int i=0;i<buttons.Length;i++) {
                var b=buttons[i];
                bool selected=i==k;
                b.Checked=selected;b.TabStop=true;
                b.ForeColor=selected?Color.White:Color.FromArgb(29,48,72);
                b.BackColor=selected?Color.FromArgb(30,96,164):Color.White;
                b.FlatAppearance.MouseOverBackColor=selected?Color.FromArgb(30,96,164):Color.FromArgb(208,227,245);
            }
            if(Changed!=null)Changed();
        }
    }

    internal sealed partial class ProofWindow {
        // Keep the selected position and blue profile independent for each
        // size. Switching paper must not change another tab's target or paths.
        readonly int[] crossBySize=new int[2];
        readonly int[][] calibrationBlue=new int[2][];
        bool lastLetter;
        bool HasCrosses {get{return active!=null && active.registration_crosses;}}
        static bool IsLetterPage(PrintProject page) {
            if(page==null)return false;
            // Letter calibration is printed upright for either Studio orientation.
            return page.cross_arm==943 ||
                (Math.Abs(Math.Min(page.width_in,page.height_in)-8.5)<.03 &&
                 Math.Abs(Math.Max(page.width_in,page.height_in)-11)<.03);
        }
        static bool IsLetterTest(ProofTab test) {
            return test!=null && (test.Sheet!=null?IsLetterPage(test.Sheet):
                String.Equals(test.Path,CalibrationDialog.LetterSheetPath,StringComparison.OrdinalIgnoreCase));
        }
        int selectedCross {get{return crossBySize[IsLetterPage(active)?1:0];}}
        int FindTestTab(bool letter=false) {
            if(HasCrosses && IsLetterPage(active)==letter)return pages.IndexOf(selected);
            return pages.FindIndex(t=>t.Sheet!=null?t.Sheet.registration_crosses && IsLetterTest(t)==letter:
                String.Equals(t.Path,CalibrationDialog.PathFor(letter),StringComparison.OrdinalIgnoreCase));
        }
        ProofTab TestForSize(bool letter) {
            int index=FindTestTab(letter);
            return index<0?null:pages[index];
        }
        void SetupToolDisplay() {
            EventHandler show=delegate{red.ShowTool(loadedTool.Text);blue.ShowTool(loadedTool.Text);};
            loadedTool.TextChanged+=show;show(null,EventArgs.Empty);
        }
        readonly RegistrationStore registration=new RegistrationStore();
        string displayedCutter;
        RegistrationOffset displayedOffset;
        void ShowCalibration(string name) {
            if(registrationStatus==null || (displayedCutter==name && registrationStatus.Text!="Registration"))return;
            displayedCutter=name;
            displayedOffset=new RegistrationOffset();
            registrationStatus.ForeColor=Muted;
            if(name==null) {
                registrationStatus.Text="";return;
            }
            try {
                var correction=registration.Read(name);
                displayedOffset=correction;
                registrationStatus.Text="Registration   ·   "+(correction.Zero?"No correction":correction.Summary);
                if(!correction.Zero)registrationStatus.ForeColor=Blue;
                tips.SetToolTip(registrationStatus,correction.Description+". Applies to direct cuts only. Use Calibrate to adjust.");
            } catch(IOException e) {
                registrationStatus.Text="Registration   ·   Check calibration";
                registrationStatus.ForeColor=Red;
                tips.SetToolTip(registrationStatus,e.Message);
            }
        }
        // Only a test tab can supply calibration geometry and assignments.
        string CalibrationBlock(ProofTab test,int target,string device,bool letter=false) {
            if(closed || device==null || ToolDevice()!=device)return "Select a connected cutter in Devices.";
            if(test==null) {
                string file=CalibrationDialog.PathFor(letter);
                return File.Exists(file)?null:"Restore "+Path.GetFileName(file)+" in Examples.";
            }
            if(test.Request!=null || test.Sheet==null || !test.Sheet.registration_crosses)
                return "Show the test sheet and let it finish loading.";
            if(test.Sheet.HasMarks && test.Sheet.registration!=null && test.Sheet.registration!=CameoUsb.Style(device))
                return "Show the test sheet to refresh its marks for the selected cutter.";
            if(!test.ShowMarks || !test.ShowBlue)return "Enable Registration marks and Blue cuts on the test sheet.";
            if(!test.Sheet.TargetUses(target,"blue"))return "This cross has no blue strokes. Choose another or edit its lines.";
            return null;
        }
        void ApplyCalibrationSelection(ProofTab test,int target,int[] values,bool letter=false) {
            lastLetter=test!=null?IsLetterTest(test):letter;
            int k=lastLetter?1:0;
            crossBySize[k]=target;
            calibrationBlue[k]=(int[])values.Clone();
            if(test!=null)test.Blue=calibrationBlue[k];
            if(HasCrosses && selected==test) {
                blue.LoadValues(active,calibrationBlue[k]);
                summary.Text=SheetSummary(active);
                tips.SetToolTip(summary,summary.Text);
                EnableCuts();
            }
        }
        CutDialog CalibrationCut(ProofTab test,int target,int[] values,string device,bool letter=false) {
            string block=CalibrationBlock(test,target,device,letter);
            if(block!=null)throw new IOException(block);
            var sheet=test==null?null:test.Sheet;
            string path=test==null?CalibrationDialog.PathFor(letter):test.Path;
            string digest=sheet==null?CutPaths.Fingerprint(path):sheet.sha256;
            var cut=new CutDialog(2,device,path,digest,null,values,readingTool,registration,target,
                sheet!=null && sheet.EditedLines?new StudioSelection(sheet,2):null,true);
            cut.ExpectedSheet=sheet;
            return cut;
        }
        int[] CalibrationValues(ProofTab test,bool letter) {
            int[] settings=test==null?null:test.Blue??(test.Sheet==null?null:test.Sheet.blue);
            return settings??calibrationBlue[letter?1:0]??new[]{16,8,1};
        }
        CalibrationDialog MakeCalibration(string device,ProofTab test,bool letter=false) {
            if(test!=null)letter=IsLetterTest(test);
            var positions=(int[])crossBySize.Clone();
            var profiles=new int[2][];
            int k=letter?1:0;
            var dialog=new CalibrationDialog(device,registration,test!=null,positions[k],
                CalibrationValues(test,letter),loadedTool.Text,false,letter);
            Action describe=delegate {
                dialog.SetSheet(test!=null,test!=null && test.Sheet!=null && test.Sheet.cross_arm==635,
                    test==null?null:test.Path);
            };
            describe();
            dialog.SheetChanged=delegate {
                positions[k]=dialog.Target;
                // Only the actual cut uses values capped to this device.
                profiles[k]=dialog.BlueProfile;
                k=dialog.Letter?1:0;
                test=TestForSize(dialog.Letter);
                describe();
                dialog.SetCross(positions[k],profiles[k]??CalibrationValues(test,dialog.Letter));
            };
            dialog.Saved=delegate {
                displayedCutter=null;
                ApplyCalibrationSelection(test,dialog.Target,dialog.BlueProfile,dialog.Letter);
                EnableCuts();
            };
            dialog.ConfigureCut(target=>CalibrationBlock(test,target,device,dialog.Letter),delegate {
                using(var cut=CalibrationCut(test,dialog.Target,dialog.BlueValues,device,dialog.Letter)) {
                    ApplyCalibrationSelection(test,dialog.Target,dialog.BlueProfile,dialog.Letter);
                    cut.ExpectedCorrection=dialog.Current;
                    cut.ShowDialog(dialog);
                    if(cut.SentCorrection.HasValue)
                        dialog.ShowSent(cut.SentCorrection.Value);
                    if(!closed && ToolDevice()==device && cut.ReportedTool!=null) {
                        loadedTool.Text=cut.ReportedTool;
                        dialog.ShowTool(cut.ReportedTool);
                    }
                    if(cut.ResultText!=null)SetNotice(cut.ResultText);
                }
            });
            return dialog;
        }
        void CalibrateRegistration() {
            if(closed || settingsOpen)return;
            CaptureTab();
            bool letter=active==null?lastLetter:IsLetterPage(active);
            var test=TestForSize(letter);
            string device=ToolDevice();
            settingsOpen=true;EnableCuts();
            try {
                using(var dialog=MakeCalibration(device,test,letter)) {
                    dialog.ShowDialog(this);
                    if(closed)return;
                    displayedCutter=null;
                    if(dialog.OpenSheet) {
                        bool choice=dialog.Letter;
                        ApplyCalibrationSelection(TestForSize(choice),dialog.Target,dialog.BlueProfile,choice);
                        OpenRegistrationSheet(choice);
                    }
                }
            } finally {FinishDialog();}
        }
        void OpenRegistrationSheet(bool letter=false) {
            int existing=FindTestTab(letter);
            string cutter=ToolDevice();
            if(existing>=0) {
                if(cutter!=null)pages[existing].Cutter=cutter;
                // LoadSelected skips a tab that is already visible. Allow a
                // failed mark refresh to retry when Show test sheet is used.
                if(selected==pages[existing] && active!=null)SyncRegistration();
                else LoadSelected(existing);
                return;
            }
            var tab=new ProofTab{
                Path=CalibrationDialog.PathFor(letter),Blue=calibrationBlue[letter?1:0],
                Printer=printers.Enabled?printers.SelectedItem as string:null,
                Cutter=cutter,Copies=1
            };
            pages.Add(tab);
            LoadSelected(pages.Count-1);
        }
    }
}
