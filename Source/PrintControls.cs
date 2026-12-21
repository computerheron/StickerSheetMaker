using System;
using System.Drawing;
using System.Windows.Forms;

namespace StickerSheet {
    // Session values are independent of the read-only project and of device I/O.
    internal sealed class CutCard : Panel {
        readonly Label name,tool;
        readonly Font toolFont=new Font("Segoe UI",9f);
        readonly ToolTip hints;
        internal readonly Button Cut;
        readonly NumericUpDown[] values=new NumericUpDown[3];
        readonly Panel fields=new Panel();
        readonly TrackBar[] sliders=new TrackBar[3];
        readonly Label[] captions=new Label[3];
        readonly int[] wanted=new int[3];
        bool loading;
        readonly Color ink;
        readonly bool red;
        public CutCard(string color,Color colorInk,Font normal,Font bold,ToolTip tips) {
            ink=colorInk;red=color=="Red";hints=tips;
            Size=new Size(354,190);
            Font=normal;BackColor=Color.White;
            Controls.Add(new Panel {BackColor=ink,Bounds=new Rectangle(0,0,4,Height)});
            name=new Label{Font=bold,ForeColor=ink,TextAlign=ContentAlignment.MiddleLeft,Bounds=new Rectangle(16,4,157,31),AutoEllipsis=true};
            Controls.Add(name);
            tool=new Label{Font=toolFont,ForeColor=ProofWindow.Muted,UseMnemonic=false,AutoEllipsis=true,
                TextAlign=ContentAlignment.MiddleRight,Bounds=new Rectangle(178,4,159,31)};
            Controls.Add(tool);
            ShowTool("Carriage 1   \u00b7   Waiting for cutter");
            fields.SetBounds(12,36,331,102);Controls.Add(fields);
            int[] maximum={40,30,10};
            string[] labels={"Force","Speed","Passes"};
            for(int i=0;i<3;i++) {
                int y=i*33;
                string title=color+" "+labels[i];
                var label=new Label{Text=labels[i],TextAlign=ContentAlignment.MiddleLeft,Bounds=new Rectangle(5,y,67,28)};
                var rail=new TrackBar{Minimum=1,Maximum=maximum[i],SmallChange=1,LargeChange=1,
                    TickStyle=TickStyle.None,AutoSize=false,AccessibleName=title+" slider",BackColor=Color.White};
                rail.SetBounds(73,y+3,182,26);
                var box=new NumericUpDown{Minimum=1,Maximum=maximum[i],TextAlign=HorizontalAlignment.Right,AccessibleName=title};
                box.SetBounds(262,y+1,63,26);
                values[i]=box;
                int index=i;
                sliders[i]=rail;captions[i]=label;
                rail.Scroll+=delegate{box.Value=rail.Value;};
                box.ValueChanged+=delegate{
                    if(!loading){wanted[index]=(int)box.Value;rail.Value=wanted[index];}
                };
                foreach(Control item in new Control[]{label,rail,box}) {
                    fields.Controls.Add(item);
                    tips.SetToolTip(item,title+" for carriage 1. Changes stay in this preview session.");
                }
            }
            Cut=new Button{Text="Cut "+color.ToLowerInvariant(),Enabled=false,UseVisualStyleBackColor=true,
                Bounds=new Rectangle(16,144,321,33),ForeColor=ink,Font=bold};
            Controls.Add(Cut);
            tips.SetToolTip(Cut,"Review the "+color.ToLowerInvariant()+" paths, tool and registration before sending this color.");
            LoadValues(null,red?new[]{38,8,1}:new[]{16,8,1});
        }
        public void LoadValues(PrintProject sheet,int[] settings) {
            string role=red?"Cut 1":sheet!=null && sheet.IsRear?"Back cut":"Cut 2";
            string info=sheet==null?null:sheet.registration_crosses?"Registration test cross":
                sheet.HasLines?sheet.LineCount(red):sheet.studioOnly?"Studio preview":null;
            hints.SetToolTip(name,info??role);
            bool on=sheet!=null && (red?sheet.hasRed:sheet.hasBlue);
            SetProfile(role,on,sheet==null || on,settings);
        }
        internal void LoadCalibration(int[] settings) {
            SetProfile("Test cross",true,true,settings);
        }
        void SetProfile(string role,bool on,bool colored,int[] settings) {
            name.Text=(red?"Red":"Blue")+" \u00b7 "+role;
            name.ForeColor=colored?ink:ProofWindow.Muted;
            AccessibleName=name.Text+" on carriage 1";
            for(int i=0;i<3;i++)wanted[i]=settings[i];
            ApplyLimits();
            fields.Enabled=on;
            FitHeader();
        }
        internal void UseDevice(string device) {
            int force=CameoUsb.MaxForce(device),speed=CameoUsb.MaxSpeed(device);
            if(values[0].Maximum==force && values[1].Maximum==speed)return;
            loading=true;
            try {
                values[0].Maximum=sliders[0].Maximum=force;
                values[1].Maximum=sliders[1].Maximum=speed;
                captions[0].Text=force==40?"Force":"Force \u2264"+force;
                captions[1].Text=speed==30?"Speed":"Speed \u2264"+speed;
            } finally {loading=false;}
            ApplyLimits();
        }
        // Retain the original tab values when a cutter with lower limits
        // is selected. The review and the USB job use the displayed values.
        void ApplyLimits() {
            loading=true;
            try {
                for(int i=0;i<values.Length;i++) {
                    int n=Math.Max(1,Math.Min(wanted[i],(int)values[i].Maximum));
                    values[i].Value=sliders[i].Value=n;
                    string tip=values[i].AccessibleName+" for carriage 1. Maximum "+values[i].Maximum+".";
                    if(n!=wanted[i])tip+=" The saved value "+wanted[i]+" exceeds this cutter's range.";
                    foreach(Control item in new Control[]{values[i],captions[i],sliders[i]})hints.SetToolTip(item,tip);
                }
            } finally {loading=false;}
        }
        public int[] RequestedValues(){return (int[])wanted.Clone();}
        internal void ShowTool(string display) {
            if(String.IsNullOrWhiteSpace(display))display="Carriage 1   \u00b7   Unavailable";
            string value=display.Substring(display.IndexOf('\u00b7')+1).Trim();
            switch(value) {
                case "ID 4 (Kraft or custom)":value="Kraft/custom";break;
                case "No tool detected":value="No tool";break;
                case "Unavailable - Check cutter":value="Unavailable";break;
                case "Waiting for cutter":value="Waiting";break;
                case "No cutter selected":value="No cutter";break;
                case "Moving or busy":value="Busy";break;
                default:
                    if(value.StartsWith("Unknown tool (",StringComparison.Ordinal))
                        value="Unknown "+value.Substring("Unknown tool (".Length).TrimEnd(')');
                    else if(value.StartsWith("Paused or interrupted",StringComparison.Ordinal))value="Paused";
                    else if(value.StartsWith("Unknown state",StringComparison.Ordinal))value="Unavailable";
                    break;
            }
            tool.Text="Carriage 1 \u00b7 "+value;
            tool.AccessibleName=display;
            hints.SetToolTip(tool,display);
            FitHeader();
        }
        void FitHeader() {
            if(name==null || tool==null || ClientSize.Width<80)return;
            int left=ClientSize.Width*16/354,right=ClientSize.Width*337/354;
            int gap=Math.Max(4,ClientSize.Width*5/354);
            int available=right-left-gap;
            int title=TextRenderer.MeasureText(name.Text,name.Font).Width;
            int needed=TextRenderer.MeasureText(tool.Text,tool.Font).Width;
            int width=Math.Max(1,Math.Min(available-1,Math.Max(needed,available-title-gap)));
            name.SetBounds(left,name.Top,available-width,name.Height);
            tool.SetBounds(right-width,tool.Top,width,tool.Height);
        }
        protected override void OnLayout(LayoutEventArgs e) {base.OnLayout(e);FitHeader();}
        protected override void Dispose(bool disposing) {
            base.Dispose(disposing);
            if(disposing)toolFont.Dispose();
        }
        public int[] ReadValues() {return Array.ConvertAll(values,n=>(int)n.Value);}
    }
}
