using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace StickerSheet {
    // The UI works in decimal inches. The job format stores integer
    // thousandths so old projects, edits and cached previews stay exact.
    internal sealed class InchNumber : NumericUpDown {
        public InchNumber() { DecimalPlaces=3; }
        public int Thousandths {
            get {return (int)Math.Round(Value*1000m,MidpointRounding.AwayFromZero);}
            set {
                UserEdit=false;
                Value=value/1000m;
                UpdateEditText();
            }
        }
        public static bool TryInches(string text,out decimal inches) {
            // Accept the local decimal separator and pasted dot fractions.
            // A dot must never be interpreted as a thousands separator.
            const NumberStyles format=NumberStyles.AllowDecimalPoint|NumberStyles.AllowLeadingSign;
            text=text.Trim();
            return Decimal.TryParse(text,format,CultureInfo.CurrentCulture,out inches) ||
                   Decimal.TryParse(text,format,CultureInfo.InvariantCulture,out inches);
        }
        public bool Matches(int applied) {
            decimal inches;
            return TryInches(Text,out inches) && inches>=Minimum && inches<=Maximum &&
                Math.Round(inches,3,MidpointRounding.AwayFromZero)==applied/1000m;
        }
        protected override void ValidateEditText() {
            decimal inches;
            UserEdit=false;
            if(TryInches(Text,out inches))
                Value=Math.Round(Math.Max(Minimum,Math.Min(Maximum,inches)),3,MidpointRounding.AwayFromZero);
            UpdateEditText();
        }
        public override void UpButton() {if(UserEdit)ValidateEditText();base.UpButton();}
        public override void DownButton() {if(UserEdit)ValidateEditText();base.DownButton();}
    }

    // Staged values stay local until Redraw or Smooth reads them.
    internal sealed class EditorValues : Panel {
        readonly InchNumber inner=new InchNumber(),outer=new InchNumber();
        readonly NumericUpDown smooth=new NumericUpDown();
        bool loading;
        public Action Changed;
        public EditorValues(Job design,ToolTip tips) {
            BackColor=Color.FromArgb(236,241,248);
            Height=44;Width=980;
            AddSetting(inner,12,"Inner outline",Color.Firebrick,.005m,.250m,.005m,design.inner/1000m,tips);
            AddSetting(outer,341,"Outer outline",Color.FromArgb(25,78,195),.005m,.250m,.005m,design.outer/1000m,tips);
            AddSetting(smooth,671,"Smoothness",Color.FromArgb(33,56,79),0,100,1,design.smoothness,tips);
        }
        void AddSetting(NumericUpDown box,int x,string title,Color color,decimal min,decimal max,decimal step,decimal initial,ToolTip tips) {
            var label=new Label{Text=title,ForeColor=color,TextAlign=ContentAlignment.MiddleLeft};
            label.SetBounds(x,7,98,28);Controls.Add(label);
            bool unit=box is InchNumber;
            int span=unit?119:136;
            var rail=new TrackBar{AutoSize=false,TickStyle=TickStyle.None,Minimum=0,Maximum=(int)((max-min)/step),
                Value=(int)Math.Round((initial-min)/step),SmallChange=1,LargeChange=1,AccessibleName=title+" slider"};
            rail.SetBounds(x+96,9,span,28);Controls.Add(rail);
            box.Minimum=min;box.Maximum=max;box.Increment=step;box.Value=initial;
            box.AccessibleName=title;box.TextAlign=HorizontalAlignment.Right;
            box.SetBounds(x+99+span,9,unit?70:58,25);Controls.Add(box);
            var units=new Label{Text=unit?"in":"",TextAlign=ContentAlignment.MiddleLeft,ForeColor=Color.FromArgb(66,84,104)};
            units.SetBounds(x+172+span,7,26,28);Controls.Add(units);
            if(!unit)units.Visible=false;
            string hint=unit ? String.Format("{0} spacing in inches. Steps of {1:0.000} in. Press Redraw to apply.",title,step) :
                "Smooth applies this setting to the entire drawing. Redraw uses it only where you edited the curves. If only this slider changed, press Smooth.";
            foreach(Control c in new Control[]{label,rail,box,units}) {
                tips.SetToolTip(c,hint);
                c.AccessibleDescription=hint;
            }
            foreach(Control c in box.Controls)tips.SetToolTip(c,hint);
            rail.Scroll+=delegate{box.Value=min+rail.Value*step;};
            box.ValueChanged+=delegate{
                rail.Value=(int)Math.Round((box.Value-min)/step);
                Notify();
            };
            foreach(Control c in box.Controls)if(c is TextBox) {
                var field=(TextBox)c;
                field.TextChanged+=delegate{Notify();};
                field.Enter+=delegate{BeginInvoke((Action)delegate{if(!field.IsDisposed)field.SelectAll();});};
            }
        }
        void Notify() {if(!loading && Changed!=null)Changed();}
        public bool SpacingPending(Job applied) {
            return !inner.Matches(applied.inner) || !outer.Matches(applied.outer);
        }
        public bool SmoothPending(Job applied) {
            int n;
            return !Int32.TryParse(smooth.Text,out n) || n!=applied.smoothness;
        }
        public bool Pending(Job applied) {
            return SpacingPending(applied) || SmoothPending(applied);
        }
        public void ReadInto(Job target) {
            target.inner=inner.Thousandths;target.outer=outer.Thousandths;
            target.smoothness=(int)smooth.Value;
        }
        public void Restore(Job active) {
            loading=true;
            try {inner.Thousandths=active.inner;outer.Thousandths=active.outer;smooth.Value=active.smoothness;}
            finally {loading=false;}
        }
    }
}
