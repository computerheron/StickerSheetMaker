using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace StickerSheet {
    internal sealed partial class ProofWindow {
        Button printSheet;
        void AddPrintButton(Control parent) {
            printSheet=Clicker(parent,"Print sheet",115,612,113,ReviewPrint,
                "Review the printer and print the selected sheet at actual size. Test outlines are optional.");
            printSheet.Enabled=false;
            printers.SelectedIndexChanged+=delegate{EnablePrint();};
        }
        bool CanPrintSheet() {
            if(!RegistrationReady || selected==null || selected.Request!=null || active==null || selected.Sheet!=active)return false;
            return !active.studioOnly || active.studio_printable;
        }
        void EnablePrint() {
            if(printSheet==null)return;
            bool missing=selected!=null && selected.Printer!=null && selected.Printer!=printers.Text;
            printSheet.Enabled=!closed && !settingsOpen && printers.Enabled && printers.SelectedItem!=null &&
                !missing && CanPrintSheet();
        }
        void ReviewPrint() {
            EnablePrint();
            if(!printSheet.Enabled)return;
            settingsOpen=true;EnableCuts();
            try {OpenPrintReview(false);}
            finally {FinishDialog();}
        }
        SheetPrinter MakePrintJob(bool direct) {
            if(!RegistrationReady)
                throw new IOException("Wait for device detection and the registration preview to finish before printing.");
            if(!CanPrintSheet()) {
                if(active!=null && active.studioOnly && !active.studio_printable)
                    throw new IOException("This Studio project has no verified printable artwork. Print it in Silhouette Studio.");
                throw new IOException("Open a sheet and wait for the preview to finish loading before printing.");
            }
            if(!printers.Enabled || printers.SelectedItem==null ||
               (selected.Printer!=null && selected.Printer!=printers.Text))
                throw new IOException("Select an available printer in Print settings.");
            if(active.studioOnly && active.HasLines && !active.ShowArt)
                throw new IOException("Turn on Art to print this Studio sheet.");
            if(active.registration_crosses && !active.IncludeMarks)
                throw new IOException("Turn on Registration marks to print the calibration sheet.");
            int guides=(active.IncludeMarks?1:0)|(active.IncludeDot && active.dot?2:0);
            // Windows Print always sends artwork and enabled guides only.
            // Visible test lines are a separate opt-in in the normal review.
            int colors=direct || active.registration_crosses?0:
                (active.hasRed && redVisible.Checked?4:0)|(active.hasBlue && blueVisible.Checked?8:0);
            string choices=colors!=0 && active.HasLines && (active.EditedLines || active.studioOnly)?
                active.AssignmentCodes:null;
            return new SheetPrinter(printers.Text,activePath,active.sha256,(int)copies.Value,guides,colors,
                choices,active.width_in,active.height_in,active.registration);
        }
        void OpenPrintReview(bool direct) {
            SheetPrinter job=null;
            try {
                job=MakePrintJob(direct);
                var sheet=active;
                using(var review=new PrintReview(job,profiles,active.registration_crosses,direct,
                    ()=>!closed && CanPrintSheet() && sheet==active && activePath==job.File &&
                        sheet.sha256==job.Digest && sheet.registration==job.Registration)) {
                    review.ShowDialog(this);
                    if(review.ResultText!=null)SetNotice(review.ResultText);
                }
            } catch(Exception ex) {
                string state=job!=null && job.JobId>0?"Check the printer queue before retrying. ":"No print job sent. ";
                MessageBox.Show(this,state+ex.Message,"Print sheet",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
        }
    }

    internal sealed class PrintReview : Form {
        readonly SheetPrinter job;
        readonly WindowsPrintSettings profiles;
        readonly CheckBox test;
        readonly Button send,close;
        readonly Label paper,feedback;
        readonly Font bold=new Font("Segoe UI Semibold",10f);
        readonly bool direct;
        readonly Func<bool> stillCurrent;
        bool busy,attempted,ready;
        internal string ResultText {get;private set;}
        Label Line(string caption,int y,int h,Font font) {
            var label=new Label{Text=caption,UseMnemonic=false,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,
                Bounds=new Rectangle(20,y,510,h),Font=font};
            Controls.Add(label);return label;
        }
        internal PrintReview(SheetPrinter job,WindowsPrintSettings profiles,bool crosses=false,bool direct=false,Func<bool> stillCurrent=null) {
            this.job=job;this.profiles=profiles;this.direct=direct;this.stillCurrent=stillCurrent;
            SuspendLayout();
            AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
            FormBorderStyle=FormBorderStyle.FixedDialog;StartPosition=FormStartPosition.CenterParent;
            Text=direct?"Printing sheet":"Review print";ShowIcon=false;ShowInTaskbar=false;MinimizeBox=MaximizeBox=false;
            Font=new Font("Segoe UI",9.5f);BackColor=Color.White;ForeColor=Color.FromArgb(29,48,72);
            ClientSize=new Size(550,392);
            Line(Path.GetFileName(job.File),10,28,bold).ForeColor=Color.FromArgb(30,96,164);
            Line(job.Name,40,28,bold);
            Line(String.Format("{0}   ·   {1}   \u00b7   100% actual size",job.Copies==1?"1 sheet":job.Copies+" sheets",job.Stock),71,24,Font);
            paper=Line("Reading paper size and printer margins…",97,25,Font);
            Line("Artwork   ·   Registration marks "+((job.Guides&1)!=0?"on":"off")+"   ·   Alignment dot "+((job.Guides&2)!=0?"on":"off"),132,27,bold);
            string colors=job.Colors==12?"red and blue":job.Colors==4?"red":job.Colors==8?"blue":"visible";
            test=new CheckBox{Text="Print "+colors+" cut lines for this test only",UseMnemonic=false,Font=bold,
                Bounds=new Rectangle(20,173,510,33),Enabled=job.Colors!=0};
            Controls.Add(test);
            if(direct)test.Visible=false;
            if(crosses) {
                test.Visible=false;
                Line("Five printed targets   ·   One cross per cut",173,33,bold).ForeColor=Color.FromArgb(30,96,164);
            }
            var note=Line("",207,45,Font);
            Action instructions=delegate {
                note.ForeColor=test.Checked?Color.FromArgb(158,54,18):ForeColor;
                note.Text=crosses?"Read the scales where each cut crosses the black line. After printing, choose a cross in Calibrate.":test.Checked?
                    "Test sheet includes the selected cut paths in color, including any visible perimeter. This option clears after this job.":
                    "Only artwork and the enabled guides will print. Cutting is a separate step.";
            };
            test.CheckedChanged+=delegate{instructions();};instructions();
            feedback=Line("Checking the selected printer…",255,72,Font);
            send=new Button{Text=job.Copies==1?"Print 1 sheet":"Print "+job.Copies+" sheets",Enabled=false,Bounds=new Rectangle(217,339,172,35),
                BackColor=Color.FromArgb(30,96,164),ForeColor=Color.White,Font=bold,FlatStyle=FlatStyle.Flat};
            send.FlatAppearance.BorderSize=0;
            if(direct)send.Visible=false;
            close=new Button{Text=direct?"Close":"Cancel",Bounds=new Rectangle(398,339,132,35)};
            send.Click+=delegate{Submit();};close.Click+=delegate{if(!busy)Close();};
            Controls.Add(send);Controls.Add(close);CancelButton=close;
            FormClosing+=delegate(object sender,FormClosingEventArgs e){if(busy)e.Cancel=true;};
            Load+=delegate{
                var screen=Screen.FromControl(this).WorkingArea;
                if(Height>screen.Height || Width>screen.Width){
                    AutoScroll=true;AutoScrollMinSize=ClientSize;
                    Size=new Size(Math.Min(Width,screen.Width),Math.Min(Height,screen.Height));
                }
            };
            Shown+=delegate{Inspect();};
            ResumeLayout(true);
        }
        void Failure(Exception error) {
            var prefix=job.JobId>0?"Job "+job.JobId+" was started. Check the printer queue before retrying. ":"No print job sent. ";
            feedback.ForeColor=Color.FromArgb(163,46,24);
            feedback.Text=prefix+error.Message;
            ResultText=prefix+error.Message;
            close.Text="Close";
        }
        async void Inspect() {
            busy=true;close.Enabled=false;
            try {
                await Task.Run(()=>job.Review(profiles));
                paper.Text=(job.Saved?"Saved printer settings":"Windows printer defaults")+"   ·   "+job.Page.Resolution+" ppi artwork";
                feedback.Text="Load the matching paper. The app will check all ink against the printer margins before sending.";
                ready=true;send.Enabled=!direct;
            } catch(Exception e){paper.Text="Check Print settings before printing.";Failure(e);}
            finally {busy=false;close.Enabled=true;}
            if(direct && ready && !IsDisposed)Submit();
        }
        void CheckCurrent() {
            if(stillCurrent!=null && !(InvokeRequired?(bool)Invoke(stillCurrent):stillCurrent()))
                throw new IOException("The sheet or registration setting changed. Review the preview before printing.");
        }
        async void Submit() {
            if(!ready || busy || attempted)return;
            attempted=true;busy=true;
            bool outlines=!direct && test.Checked;
            test.Enabled=send.Enabled=close.Enabled=false;
            feedback.Text="Rendering original artwork and checking margins. Please wait…";
            try {
                CheckCurrent();
                int number=await Task.Run(()=>job.Print(outlines,CheckCurrent));
                ResultText="Sent "+job.Copies+(job.Copies==1?" sheet":" sheets")+" to "+job.Name+"   ·   Job "+number+
                    (outlines?"   ·   Test lines included":"   ·   Artwork and enabled guides only");
                feedback.Text=ResultText;close.Text="Done";
                send.Visible=false;
            } catch(Exception e){Failure(e);}
            finally {busy=false;close.Enabled=true;close.Focus();}
        }
        protected override void Dispose(bool disposing) {
            base.Dispose(disposing);
            if(disposing)bold.Dispose();
        }
    }
}
