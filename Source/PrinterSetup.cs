using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace StickerSheet {
    internal sealed partial class ProofWindow {
        bool settingsOpen;
        readonly Queue<string[]> afterSettings=new Queue<string[]>();
        readonly Queue<string> reloadWarnings=new Queue<string>();
        void FinishDialog() {
            settingsOpen=false;
            if(closed)return;
            EnableCuts();
            while(!closed && reloadWarnings.Count!=0)
                MessageBox.Show(this,reloadWarnings.Dequeue(),"Unable to reload tab",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            while(!closed && afterSettings.Count!=0)Receive(afterSettings.Dequeue());
        }
        string chosenPrinter;
        void SelectPrinterProfile() {
            if(!printers.Enabled || printers.SelectedItem==null)return;
            chosenPrinter=printers.SelectedItem.ToString();
            copies.Enabled=true;
            copies.Value=profiles.CopiesFor(chosenPrinter);
            if(selected!=null) {
                selected.Printer=chosenPrinter;
                selected.Copies=copies.Value;
            }
            EnablePrint();
        }
        void CaptureDevices() {
            if(selected==null)return;
            // A failed query or a temporary fallback to the first available
            // device must not replace the user's choice when switching tabs.
            // Editing the fallback's default copy count explicitly adopts it.
            if(printers.Enabled && printers.SelectedItem!=null &&
                (selected.Printer==null || printers.Items.Contains(selected.Printer) ||
                 copies.Value!=profiles.CopiesFor(printers.Text))) {
                selected.Printer=printers.Text;
                selected.Copies=copies.Value;
            }
            if(cutters.Enabled && cutters.SelectedItem!=null &&
                (selected.Cutter==null || cutters.Items.Contains(selected.Cutter)))
                selected.Cutter=cutters.Text;
        }
        void RestoreDevices(ProofTab tab) {
            string preferred=(tab!=null?tab.Printer:null)??chosenPrinter??profiles.Preferred;
            if(printers.Enabled && preferred!=null && printers.Items.Contains(preferred))
                printers.SelectedItem=preferred;
            copies.Enabled=printers.Enabled && printers.SelectedItem!=null;
            string printer=copies.Enabled?printers.Text:preferred;
            bool remembered=tab!=null && tab.Copies>0 && tab.Printer==printer;
            copies.Value=remembered?tab.Copies:profiles.CopiesFor(printer);
            if(cutters.Enabled && tab!=null && tab.Cutter!=null && cutters.Items.Contains(tab.Cutter))
                cutters.SelectedItem=tab.Cutter;
        }
        void ShowPrinterSettings() {
            if(settingsOpen || closed)return;
            settingsOpen=true;
            printSettings.Enabled=false;
            var originalTab=selected;
            var originalSheet=active;
            try {
                var name=printers.Enabled?printers.SelectedItem as string:null;
                var result=profiles.Show(Handle,name,(int)copies.Value);
                if(result==null)return;
                if(!printers.Enabled)printers.Items.Clear();
                if(!printers.Items.Contains(result.Printer))printers.Items.Add(result.Printer);
                printers.Enabled=true;
                printers.SelectedItem=result.Printer;
                SelectPrinterProfile();
                bool printNow=result.PrintRequested;
                if(!printNow)
                    SetNotice(profiles.Warning??String.Format("Settings saved for {0}   \u00b7   {1} {2}   \u00b7   No job sent.",
                        result.Printer,result.Copies,result.Copies==1?"copy":"copies"));
                if(profiles.Warning!=null)
                    MessageBox.Show(this,profiles.Warning,"Print settings",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                if(printNow && !closed) {
                    // PrintDlgEx runs its own message loop. A pending reload
                    // may complete while the Windows dialog is open.
                    if(originalTab!=selected || originalSheet!=active)
                        MessageBox.Show(this,"The preview changed. Review it and print again. No job was sent.",
                            "Print settings",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                    else OpenPrintReview(true);
                }
            } catch(Exception ex) {
                MessageBox.Show(this,"Windows could not apply these settings. No job was sent.\n\n"+ex.Message,
                    "Print settings",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            } finally {
                if(!closed)printSettings.Enabled=true;
                FinishDialog();
            }
        }
    }
}
