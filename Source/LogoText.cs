using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace StickerSheet {
    internal sealed partial class BackLogo {
        // Keep the unlettered source so changing the caption never re-rasterizes
        // the previous caption. The normal logo renderer handles the whole group.
        readonly BackLogo picture;
        internal readonly string Caption;
        internal BackLogo Picture {get{return Caption==null?this:picture;}}
        BackLogo(BackLogo source,string text,byte[] png)
            :this((source==null?"":source.Name+" + ")+text.Replace("\n"," "),png) {
            picture=source;Caption=text;
        }
        static BackLogo Compose(BackLogo source,string text) {
            using(var font=new FontFamily("Segoe UI"))
            using(var format=(StringFormat)StringFormat.GenericTypographic.Clone())
            using(var glyphs=new GraphicsPath())
            using(var image=source==null?null:source.ImageForDrawing()) {
                format.Alignment=StringAlignment.Center;
                glyphs.AddString(text,font,(int)FontStyle.Bold,100,PointF.Empty,format);
                var box=glyphs.GetBounds();
                if(box.Height<=0 || box.Width<=0)throw new ArgumentException("Enter visible text for the logo.");
                // Size the lettering to the picture width, capping short captions
                // so a single word cannot take up most of the group.
                float span=image==null?1600:Math.Max(1600,Math.Max(image.Width,image.Height));
                float ratio=image==null?0:span/Math.Max(image.Width,image.Height);
                float w=image==null?0:image.Width*ratio,h=image==null?0:image.Height*ratio;
                float size=image==null?span/Math.Max(box.Width,box.Height):
                    Math.Min(Math.Max(w,span*.65f)/box.Width,span*.16f/100);
                float width=Math.Max(w,box.Width*size);
                float top=image==null?0:h+span*.04f;
                float height=top+box.Height*size;
                float scale=Math.Min(1,4000/Math.Max(width,height));
                using(var bmp=new Bitmap((int)Math.Ceiling(width*scale)+2,(int)Math.Ceiling(height*scale)+2,PixelFormat.Format32bppPArgb))
                using(var data=new MemoryStream()) {
                    using(var g=Graphics.FromImage(bmp)) {
                        g.SmoothingMode=SmoothingMode.AntiAlias;
                        g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                        g.TranslateTransform(1,1);
                        g.ScaleTransform(scale,scale);
                        if(image!=null)g.DrawImage(image,(width-w)/2,0,w,h);
                        g.TranslateTransform((width-box.Width*size)/2,top);
                        g.ScaleTransform(size,size);
                        g.TranslateTransform(-box.Left,-box.Top);
                        g.FillPath(Brushes.Black,glyphs);
                    }
                    bmp.Save(data,ImageFormat.Png);
                    return new BackLogo(source,text,data.ToArray());
                }
            }
        }
        // Null caption replaces only the picture. An empty caption removes
        // just the text. Render each distinct combination once for all copies.
        internal static BackLogo[] Prepare(BackCopy[] targets,BackLogo image,string caption,CancellationToken token) {
            var groups=new Dictionary<string,BackLogo>();
            var result=new BackLogo[targets.Length];
            for(int i=0;i<targets.Length;i++) {
                token.ThrowIfCancellationRequested();
                var old=targets[i].Logo;
                var source=caption==null?image:old==null?null:old.Picture;
                string text=caption??(old==null?null:old.Caption);
                if(String.IsNullOrEmpty(text)){result[i]=source;continue;}
                if(old!=null && source==old.Picture && text==old.Caption){result[i]=old;continue;}
                string key=(source==null?"":source.Id)+"\n"+text;
                if(!groups.TryGetValue(key,out result[i]))groups[key]=result[i]=Compose(source,text);
            }
            return result;
        }
        internal static void Apply(BackCopy[] targets,BackLogo[] logos) {
            for(int i=0;i<targets.Length;i++)
                if(targets[i].Logo!=logos[i])targets[i].Place(logos[i]);
        }
    }

    internal static class LogoTextDialog {
        internal static string Prompt(IWin32Window owner,BackCopy[] targets) {
            var captions=targets.Select(b=>b.Logo==null?null:b.Logo.Caption).Distinct().ToArray();
            bool existing=captions.Any(s=>!String.IsNullOrEmpty(s));
            using(var form=new Form {Text=existing?"Edit logo text":"Add Text",Font=SystemFonts.MessageBoxFont,
                    AutoScaleMode=AutoScaleMode.Font,FormBorderStyle=FormBorderStyle.FixedDialog,
                    StartPosition=FormStartPosition.CenterParent,ShowInTaskbar=false,MaximizeBox=false,
                    MinimizeBox=false,ClientSize=new Size(434,200)}) {
                var help=new Label {Left=14,Top=12,Width=406,Height=38,Text=
                    "Use up to three lines. Text goes below the image. Both are resized together to fit each sticker."};
                var input=new TextBox {Left=14,Top=54,Width=406,Height=86,Multiline=true,AcceptsReturn=true,
                    WordWrap=false,ScrollBars=ScrollBars.Both,MaxLength=180,AccessibleName="Logo text",
                    Text=captions.Length==1 && captions[0]!=null?captions[0].Replace("\n",Environment.NewLine):""};
                var apply=new Button {Left=230,Top=154,Width=92,Height=32,Text=existing?"Apply":"Add Text",DialogResult=DialogResult.OK};
                var remove=new Button {Left=14,Top=154,Width=118,Height=32,Text="Remove text",Visible=existing,DialogResult=DialogResult.No};
                var cancel=new Button {Left=328,Top=154,Width=92,Height=32,Text="Cancel",DialogResult=DialogResult.Cancel};
                form.Controls.AddRange(new Control[]{help,input,apply,remove,cancel});
                form.AcceptButton=apply;form.CancelButton=cancel;form.ActiveControl=input;
                while(true) {
                    var answer=form.ShowDialog(owner);
                    if(answer==DialogResult.No)return "";
                    if(answer!=DialogResult.OK)return null;
                    string text=input.Text.Replace("\r","").Trim();
                    if(text.Length!=0 && text.Count(c=>c=='\n')<3)return text;
                    help.Text="Please enter one to three lines of text.";help.ForeColor=Color.DarkRed;
                }
            }
        }
    }
}
