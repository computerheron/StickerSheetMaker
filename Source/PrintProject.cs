using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace StickerSheet {
    internal sealed partial class PrintProject : IDisposable {
        public string name {get;set;}
        public string sha256 {get;set;}
        public string error {get;set;}
        public int copies {get;set;}
        public int[] red {get;set;}
        public int[] blue {get;set;}
        public bool hasRed {get;set;}
        public bool hasBlue {get;set;}
        public bool redKiss {get;set;}
        public bool studioOnly {get;set;}
        public string note {get;set;}
        public double width_in {get;set;}
        public double height_in {get;set;}
        public bool registration_crosses {get;set;}
        public int cross_arm {get;set;}
        public bool redSticker {get;set;}
        public bool blueSticker {get;set;}
        public bool perimeter {get;set;}
        public bool dot {get;set;}
        public string art {get;set;}
        public string redLayer {get;set;}
        public string blueLayer {get;set;}
        public float[] markRects {get;set;}
        public float[] dotPoints {get;set;}
        public float[] studio_dot {get;set;}
        RectangleF[] Registration;
        PointF[] AlignmentDot;
        internal Bitmap Paper;
        internal Bitmap SavedImage;
        public Bitmap RedInk, BlueInk;
        internal bool IncludeDot=true, IncludeMarks=true;

        // This layer is shared by the sheet preview and the print layout.
        // The cut paths are drawn only by ProofCanvas after this step.
        internal void DrawPrintLayer(Graphics g,RectangleF area,bool showArt=true) {
            var state=g.Save();
            try {
                if(studioOnly) {
                    if(!HasLines && Paper==null) {
                        using(var format=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center})
                        using(var font=new Font("Segoe UI",11f)) {
                            area.Inflate(-22,-10);
                            g.DrawString(note,font,Brushes.SlateGray,area,format);
                        }
                    } else if(showArt && Paper!=null) {
                        float ratio=Math.Min(area.Width/Paper.Width,area.Height/Paper.Height);
                        float w=Paper.Width*ratio,h=Paper.Height*ratio;
                        g.DrawImage(Paper,new RectangleF(area.X+(area.Width-w)/2,area.Y+(area.Height-h)/2,w,h));
                    }
                    if(IncludeDot && dot && AlignmentDot!=null) {
                        using(var ink=new SolidBrush(Color.FromArgb(223,11,23)))
                            g.FillPolygon(ink,Array.ConvertAll(AlignmentDot,p=>new PointF(area.Left+p.X*area.Width,area.Top+p.Y*area.Height)));
                    }
                    DrawMarks(g,area);
                    return;
                }
                if(showArt)g.DrawImage(Paper,area);
                if(!IncludeMarks && !(IncludeDot && dot))return;
                g.TranslateTransform(area.X,area.Y);
                g.ScaleTransform(area.Width/Paper.Width,area.Height/Paper.Height);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                if(IncludeDot && dot) {
                    using(var ink=new SolidBrush(Color.FromArgb(223,11,23)))
                        g.FillPolygon(ink,AlignmentDot);
                }
                if(IncludeMarks && Registration.Length!=0)g.FillRectangles(Brushes.Black,Registration);
            } finally {g.Restore(state);}
        }

        void ReadGuides() {
            if(markRects==null || markRects.Length!=(registration=="none"?0:registration=="classic"?20:32) || dotPoints==null ||
               dotPoints.Length%2!=0 || (dot?dotPoints.Length<6:dotPoints.Length!=0))
                throw new IOException("The preview guide data is incomplete. Check the app folder.");
            IncludeMarks=registration!="none";
            studio_marks=new float[markRects.Length];
            for(int i=0;i<markRects.Length;i++)studio_marks[i]=markRects[i]/(i%2==0?Paper.Width:Paper.Height);
            Registration=new RectangleF[markRects.Length/4];
            for(int i=0;i<markRects.Length;i+=4)
                Registration[i/4]=new RectangleF(markRects[i],markRects[i+1],markRects[i+2],markRects[i+3]);
            AlignmentDot=new PointF[dotPoints.Length/2];
            for(int i=0;i<dotPoints.Length;i+=2)
                AlignmentDot[i/2]=new PointF(dotPoints[i],dotPoints[i+1]);
            markRects=dotPoints=null;
        }

        public string Role(bool isRed) {
            return isRed?"Cut 1":"Cut 2";
        }
        static Bitmap Layer(string b64) {
            if(String.IsNullOrEmpty(b64))return null;
            using(var buffer=new MemoryStream(Convert.FromBase64String(b64)))
            using(var img=Image.FromStream(buffer)) {
                var bitmap=new Bitmap(img.Width,img.Height,PixelFormat.Format32bppPArgb);
                using(var graphics=Graphics.FromImage(bitmap))graphics.DrawImageUnscaled(img,0,0);
                return bitmap;
            }
        }
        static bool Valid(int[] n) {
            return n!=null && n.Length==3 && n[0]>=1 && n[0]<=40 &&
                   n[1]>=1 && n[1]<=30 && n[2]>=1 && n[2]<=10;
        }
        public static PrintProject Read(string path,CancellationToken token,string style=null) {
            if(style!=null && style!="5a" && style!="classic" && style!="none")throw new IOException("Unknown registration style.");
            string option=style==null?"":"--registration "+style+" ";
            token.ThrowIfCancellationRequested();
            var root=AppDomain.CurrentDomain.BaseDirectory;
            if(!File.Exists(path) || !Path.GetExtension(path).Equals(".studio3",StringComparison.OrdinalIgnoreCase))
                throw new IOException("Choose an existing .studio3 file.");
            var info=new ProcessStartInfo(Path.Combine(root,"runtime","python.exe"),
                "-B -s -X utf8 print_proof.py "+option+"--separate-guides \""+Path.GetFullPath(path)+"\"") {
                WorkingDirectory=Path.Combine(root,"engine"),
                CreateNoWindow=true,UseShellExecute=false,
                RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8,
                RedirectStandardError=true,StandardErrorEncoding=Encoding.UTF8
            };
            info.EnvironmentVariables["OPENBLAS_NUM_THREADS"]="1";
            if(!File.Exists(info.FileName) || !File.Exists(Path.Combine(info.WorkingDirectory,"print_proof.py")))
                throw new IOException("Keep the engine and runtime folders beside StickerPrintAndCut.exe.");
            string data;
            using(var p=Process.Start(info)) {
                Action stop=delegate {
                    try {if(!p.HasExited)p.Kill();}
                    catch(InvalidOperationException) {} catch(System.ComponentModel.Win32Exception) {}
                };
                using(token.Register(stop)) {
                    var errors=p.StandardError.ReadToEndAsync();
                    var json=p.StandardOutput.ReadToEndAsync();
                    if(!p.WaitForExit(60000)) {
                        stop();
                        throw new IOException("The preview took too long. Try opening a smaller sheet.");
                    }
                    token.ThrowIfCancellationRequested();
                    Task.WaitAll(errors,json);
                    if(p.ExitCode!=0 || String.IsNullOrWhiteSpace(json.Result))
                        throw new IOException("The sheet preview could not be prepared. Reopen the sheet or check the app folder.");
                    data=json.Result;
                }
            }
            token.ThrowIfCancellationRequested();
            var sheet=new JavaScriptSerializer{MaxJsonLength=64*1024*1024}.Deserialize<PrintProject>(data);
            try {
                if(sheet==null)throw new IOException("The preview worker returned no sheet.");
                if(!String.IsNullOrEmpty(sheet.error))throw new IOException(sheet.error);
                if(String.IsNullOrEmpty(sheet.registration))sheet.registration=style??"5a";
                if(style!=null && sheet.registration!=style && sheet.registration!="none")throw new IOException("The preview marks do not match the selected cutter.");
                if(sheet.registration=="none" && (sheet.registered || sheet.registration_crosses))
                    throw new IOException("This sheet requires registration marks.");
                // Rear outline guides belong only in the Sheet Maker editor.
                // Reject a rear stream with a red/test layer or editable paths.
                if(sheet.IsRear && (sheet.studioOnly || sheet.registration_crosses || sheet.HasLines ||
                    sheet.hasRed || sheet.perimeter || !String.IsNullOrEmpty(sheet.redLayer) ||
                    (sheet.hasBlue && (!sheet.HasMarks || !sheet.registered))))
                    throw new IOException("This rear sheet has unexpected guides or cuts. Export it again from Sheet Maker.");
                if(sheet.studioOnly) {
                    // The embedded thumbnail is never eligible for printing or tracing.
                    sheet.Paper=Layer(sheet.art);sheet.art=null;
                    sheet.red=new[]{38,8,1};sheet.blue=new[]{16,8,1};
                    sheet.hasRed=sheet.hasBlue=sheet.registration_crosses=false;
                    var dotData=sheet.studio_dot;
                    sheet.dot=dotData!=null && dotData.Length>=6 && dotData.Length%2==0;
                    sheet.IncludeMarks=sheet.HasMarks;sheet.IncludeDot=sheet.dot;
                    if(sheet.dot) {
                        sheet.AlignmentDot=new PointF[dotData.Length/2];
                        for(int i=0;i<dotData.Length;i+=2)sheet.AlignmentDot[i/2]=new PointF(dotData[i],dotData[i+1]);
                    }
                    sheet.PrepareLines();
                    if(sheet.HasLines && !sheet.page_art) {
                        sheet.SavedImage=sheet.Paper;
                        sheet.Paper=null;
                    }
                    return sheet;
                }
                if(!Valid(sheet.red) || !Valid(sheet.blue) || sheet.copies<1)
                    throw new IOException("This file has no supported sticker sheet profiles.");
                sheet.Paper=Layer(sheet.art);
                if(sheet.Paper==null)throw new IOException("Missing page artwork.");
                sheet.ReadGuides();
                sheet.RedInk=Layer(sheet.redLayer);
                sheet.BlueInk=Layer(sheet.blueLayer);
                sheet.art=sheet.redLayer=sheet.blueLayer=null;
                if(sheet.Paper==null || (sheet.RedInk!=null)!=sheet.hasRed || (sheet.BlueInk!=null)!=sheet.hasBlue)
                    throw new IOException("The preview is incomplete. Regenerate this sheet.");
                sheet.PrepareLines();
                token.ThrowIfCancellationRequested();
                return sheet;
            } catch {if(sheet!=null)sheet.Dispose();throw;}
        }
        public void Dispose() {
            foreach(var layer in new[]{Paper,SavedImage,RedInk,BlueInk})if(layer!=null)layer.Dispose();
        }
    }
}
