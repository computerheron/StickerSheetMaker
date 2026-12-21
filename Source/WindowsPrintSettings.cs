using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing.Printing;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace StickerSheet {
    // PrintDlgEx returns a one-time action. Only the calling window can submit a job.
    // Preserve the driver-private tail, which PageSettings alone cannot round-trip.
    internal sealed class WindowsPrintSettings {
        internal sealed class Choice {
            internal string Printer;
            internal int Copies;
            internal bool Collate;
            // Never serialize user consent to print with the printer profile.
            internal bool PrintRequested;
            internal byte[] Mode;
        }
        readonly Dictionary<string,Choice> choices=new Dictionary<string,Choice>(StringComparer.OrdinalIgnoreCase);
        readonly string file;
        public string Preferred {get;private set;}
        public string Warning {get;private set;}
        public WindowsPrintSettings():this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "StickerPrintAndCut","PrinterProfiles.dat")) {}
        internal WindowsPrintSettings(string profilePath) {
            file=profilePath;
            try {
                if(!File.Exists(file))return;
                var data=ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser);
                using(var stream=new MemoryStream(data))
                using(var r=new BinaryReader(stream,Encoding.UTF8)) {
                    if(r.ReadInt32()!=1)throw new InvalidDataException();
                    Preferred=r.ReadString();
                    int count=r.ReadInt32();
                    if(count<0 || count>4096)throw new InvalidDataException();
                    for(int i=0;i<count;i++) {
                        var detail=new Choice{Printer=r.ReadString(),Copies=r.ReadInt32(),Collate=r.ReadBoolean()};
                        int n=r.ReadInt32();
                        if(n<102 || n>131070 || n>stream.Length-stream.Position ||
                            detail.Copies<1 || detail.Copies>MaxCopies)throw new InvalidDataException();
                        detail.Mode=r.ReadBytes(n);
                        if(String.IsNullOrWhiteSpace(detail.Printer) || choices.ContainsKey(detail.Printer) ||
                            BitConverter.ToUInt16(detail.Mode,DmSize)<102 ||
                            BitConverter.ToUInt16(detail.Mode,DmSize)+BitConverter.ToUInt16(detail.Mode,DmExtra)!=n)
                            throw new InvalidDataException();
                        choices[detail.Printer]=detail;
                    }
                    if(!choices.ContainsKey(Preferred) || stream.Position!=stream.Length)throw new InvalidDataException();
                }
            } catch(Exception) {
                Preferred=null;choices.Clear();
                Warning="Could not restore saved printer settings. Windows defaults are available.";
            }
        }
        public int CopiesFor(string name) {
            Choice info;
            return !String.IsNullOrEmpty(name) && choices.TryGetValue(name,out info)?info.Copies:1;
        }
        void Save(Choice detail) {
            choices[detail.Printer]=detail;Preferred=detail.Printer;
            string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                using(var raw=new MemoryStream())
                using(var writer=new BinaryWriter(raw,Encoding.UTF8)) {
                    writer.Write(1);writer.Write(Preferred);writer.Write(choices.Count);
                    foreach(var item in choices.Values) {
                        writer.Write(item.Printer);writer.Write(item.Copies);writer.Write(item.Collate);
                        writer.Write(item.Mode.Length);writer.Write(item.Mode);
                    }
                    writer.Flush();
                    var encrypted=ProtectedData.Protect(raw.ToArray(),null,DataProtectionScope.CurrentUser);
                    File.WriteAllBytes(temp,encrypted);
                }
                if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);
                Warning=null;
            } catch(Exception) {
                Warning="These printer settings are available for this session only. Windows could not save the profile.";
            } finally {
                try {if(File.Exists(temp))File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
        const uint NoSelection=4,NoPages=8,Collated=0x10,ReturnDC=0x100,HideFile=0x100000,
                   NoCurrent=0x800000,General=0xffffffff,Print=1,Apply=2;
        public const int MaxCopies=32767;
        [StructLayout(LayoutKind.Sequential)]
        internal struct Dialog {
            internal uint size;
            internal IntPtr owner,mode,names,dc;
            internal uint flags,flags2,exclude,rangeCount,maxRanges;
            internal IntPtr ranges;
            internal uint minPage,maxPage,copies;
            internal IntPtr instance,template,callback;
            internal uint pageCount;
            internal IntPtr pages;
            internal uint initialPage,action;
        }
        [DllImport("comdlg32.dll",ExactSpelling=true)]
        static extern int PrintDlgExW(ref Dialog dialog);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern IntPtr GlobalLock(IntPtr block);
        [DllImport("kernel32.dll")]static extern bool GlobalUnlock(IntPtr block);
        [DllImport("kernel32.dll")]static extern IntPtr GlobalFree(IntPtr block);
        [DllImport("kernel32.dll")]static extern UIntPtr GlobalSize(IntPtr block);
        [DllImport("gdi32.dll")]static extern bool DeleteDC(IntPtr dc);

        // DEVMODEW public prefix, expressed as byte offsets in the Windows ABI.
        const int DmSize=68,DmExtra=70,DmFields=72,DmCopies=86,DmCollate=100;
        static byte[] ModeBytes(IntPtr handle,Choice saved,int copies,bool strict=false) {
            if(handle==IntPtr.Zero)throw new IOException("No Windows printer settings were returned.");
            var capacity=GlobalSize(handle).ToUInt64();
            var ptr=GlobalLock(handle);
            if(ptr==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastWin32Error());
            try {
                if(capacity<102)throw new InvalidDataException("The printer settings block is incomplete.");
                int size=(ushort)Marshal.ReadInt16(ptr,DmSize);
                int length=size+(ushort)Marshal.ReadInt16(ptr,DmExtra);
                if(size<102 || (ulong)length>capacity)throw new InvalidDataException("Invalid printer settings size.");
                byte[] bytes=new byte[length];Marshal.Copy(ptr,bytes,0,length);
                if(copies==0)return bytes;
                // A saved DEVMODE is specific to one printer, driver version and
                // private data layout. Fall back to current defaults on a mismatch.
                bool restored=false;
                if(saved!=null && saved.Mode.Length==length) {
                    bool compatible=true;
                    for(int i=0;i<DmFields;i++) {
                        if(i<64 && bytes[i]==0 && bytes[i+1]==0 &&
                           saved.Mode[i]==0 && saved.Mode[i+1]==0 && i%2==0){i=63;continue;}
                        if(saved.Mode[i]!=bytes[i]){compatible=false;break;}
                    }
                    if(compatible){Marshal.Copy(saved.Mode,0,ptr,length);restored=true;}
                }
                if(strict && saved!=null && !restored)
                    throw new IOException("The printer driver changed. Open Print settings and apply the current profile before printing.");
                int fields=Marshal.ReadInt32(ptr,DmFields);
                Marshal.WriteInt16(ptr,DmCopies,(short)copies);
                Marshal.WriteInt32(ptr,DmFields,fields|0x100);
                if(saved!=null && (fields&0x8000)!=0)
                    Marshal.WriteInt16(ptr,DmCollate,(short)(saved.Collate?1:0));
                return null;
            } finally {GlobalUnlock(handle);}
        }
        // The spooler gets a single copy. The application emits the requested
        // number of pages so driver copies and document copies cannot multiply.
        internal byte[] PrintMode(string printer,out bool saved) {
            var current=new PrinterSettings{PrinterName=printer};
            if(String.IsNullOrWhiteSpace(printer) || !current.IsValid ||
                !String.Equals(printer,current.PrinterName,StringComparison.OrdinalIgnoreCase))
                throw new IOException("Printer unavailable. Refresh the list and choose a printer.");
            Choice previous;
            saved=choices.TryGetValue(printer,out previous);
            if(!saved && Warning!=null)
                throw new IOException("Please review and apply Print settings before printing.");
            var handle=current.GetHdevmode();
            try {
                ModeBytes(handle,previous,1,true);
                return ModeBytes(handle,null,0);
            } finally {if(handle!=IntPtr.Zero)GlobalFree(handle);}
        }
        internal Dialog Prepare(IntPtr owner,int copies) {
            if(copies<1 || copies>MaxCopies)throw new ArgumentOutOfRangeException("copies");
            return new Dialog{size=(uint)Marshal.SizeOf(typeof(Dialog)),owner=owner,initialPage=General,
                flags=NoSelection|NoPages|NoCurrent|HideFile|ReturnDC,minPage=1,maxPage=1,copies=(uint)copies};
        }
        internal void Restore(ref Dialog dlg,string printer) {
            Choice previous;
            choices.TryGetValue(printer,out previous);
            ModeBytes(dlg.mode,previous,(int)dlg.copies);
            if(previous!=null && previous.Collate)dlg.flags|=Collated;
        }
        internal Choice Complete(int hr,Dialog dlg) {
            if(hr<0)Marshal.ThrowExceptionForHR(hr);
            if(hr!=0 || (dlg.action!=Apply && dlg.action!=Print))return null;
            if(dlg.names==IntPtr.Zero)throw new IOException("Select an installed printer before applying settings.");
            var selected=new PrinterSettings();
            selected.SetHdevnames(dlg.names);
            var mode=ModeBytes(dlg.mode,null,0);
            // With PD_RETURNDC and without PD_USEDEVMODECOPIESANDCOLLATE, Windows
            // returns the user's choices in nCopies and PD_COLLATE, outside DEVMODE.
            if(dlg.copies<1 || dlg.copies>MaxCopies)
                throw new IOException("Windows returned an unsupported copy count. Choose between 1 and "+MaxCopies+" copies.");
            var choice=new Choice{Printer=selected.PrinterName,Mode=mode,
                Copies=(int)dlg.copies,Collate=(dlg.flags&Collated)!=0,PrintRequested=dlg.action==Print};
            if(String.IsNullOrWhiteSpace(choice.Printer))throw new IOException("Windows did not return the printer name.");
            Save(choice);
            return choice;
        }
        public Choice Show(IntPtr owner,string printer,int copies) {
            var dlg=Prepare(owner,copies);
            try {
                if(!String.IsNullOrWhiteSpace(printer)) {
                    var settings=new PrinterSettings{PrinterName=printer};
                    if(settings.IsValid) {
                        dlg.names=settings.GetHdevnames();
                        dlg.mode=settings.GetHdevmode();
                        Restore(ref dlg,printer);
                    }
                }
                int hr=PrintDlgExW(ref dlg);
                return Complete(hr,dlg);
            } finally {
                if(dlg.dc!=IntPtr.Zero)DeleteDC(dlg.dc);
                if(dlg.names!=IntPtr.Zero)GlobalFree(dlg.names);
                if(dlg.mode!=IntPtr.Zero)GlobalFree(dlg.mode);
            }
        }
    }
}
