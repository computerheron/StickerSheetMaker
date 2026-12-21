using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace StickerSheet {
    // Page coordinates, in native cutter steps. Right and down are positive.
    // Keep the scan origin, the print and the Studio file independent of this.
    internal struct RegistrationOffset {
        internal const int Limit=20;
        internal readonly int X,Y;
        internal RegistrationOffset(int x,int y) {
            if(x < -Limit || x > Limit || y < -Limit || y > Limit)
                throw new ArgumentOutOfRangeException("x","Limit each correction to 20 ticks (1.00 mm).");
            X=x;Y=y;
        }
        internal bool Zero {get{return X==0 && Y==0;}}
        internal static int Steps(decimal value) {
            return Decimal.ToInt32(Decimal.Round(value,0,MidpointRounding.AwayFromZero));
        }
        internal RegistrationOffset Correct(decimal horizontal,decimal vertical) {
            return new RegistrationOffset(X-Steps(horizontal),Y-Steps(vertical));
        }
        internal static decimal Units(int unit) {
            if(unit==0)return 1m;
            if(unit==1)return 0.05m/25.4m;
            if(unit==2)return 0.05m;
            throw new ArgumentOutOfRangeException("unit");
        }
        internal static string Direction(int steps,bool horizontal) {
            return steps==0?"":horizontal?(steps<0?"left":"right"):(steps<0?"up":"down");
        }
        internal string Summary {
            get {
                return String.Format("X {0:+0.00;-0.00;0.00}   Y {1:+0.00;-0.00;0.00} mm",X*.05m,Y*.05m);
            }
        }
        internal string Description {
            get {
                if(Zero)return "No correction";
                return String.Join("   ·   ",new[]{X,Y}.Select((n,i)=>n==0?null:
                    String.Format("{0:0.00} mm {1}",Math.Abs(n)*.05m,Direction(n,i==0))).Where(v=>v!=null));
            }
        }
    }

    // One file per USB device. Write atomically, and reject malformed records
    // before assembling a job. No global fallback across disconnected devices.
    internal sealed class RegistrationStore {
        readonly string folder;
        internal RegistrationStore():this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "StickerPrintAndCut","Registration")){}
        internal RegistrationStore(string folder){this.folder=folder;}
        static string Key(string device) {
            if(String.IsNullOrWhiteSpace(device))throw new InvalidOperationException("Select a cutter first.");
            return device.Trim().ToUpperInvariant();
        }
        internal string Location(string device) {
            using(var hash=SHA256.Create())
                return Path.Combine(folder,BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(Key(device)))).Replace("-","")+".txt");
        }
        static string Record(string device,RegistrationOffset value) {
            return String.Format(CultureInfo.InvariantCulture,"Registration 1\n{0}\n{1}\n{2}\n",Key(device),value.X,value.Y);
        }
        internal RegistrationOffset Read(string device) {
            string path=Location(device);
            try {
                using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
                using(var reader=new StreamReader(input,Encoding.UTF8)) {
                    if(input.Length>4096)throw new InvalidDataException();
                    var data=reader.ReadToEnd();
                    string[] parts=data.Split('\n');
                    if(parts.Length!=5)throw new InvalidDataException();
                    var offset=new RegistrationOffset(Int32.Parse(parts[2],CultureInfo.InvariantCulture),
                        Int32.Parse(parts[3],CultureInfo.InvariantCulture));
                    if(data!=Record(device,offset))throw new InvalidDataException();
                    return offset;
                }
            } catch(FileNotFoundException){return new RegistrationOffset();}
            catch(DirectoryNotFoundException){return new RegistrationOffset();}
            catch(Exception ex){throw new IOException("Cannot read this cutter's correction. Open Calibrate to reset it.",ex);}
        }
        internal void Save(string device,RegistrationOffset value) {
            string path=Location(device),temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            Directory.CreateDirectory(folder);
            try {
                File.WriteAllText(temp,Record(device,value),new UTF8Encoding(false));
                if(File.Exists(path))File.Replace(temp,path,null);
                else File.Move(temp,path);
            } finally {
                try {File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
    }
}
