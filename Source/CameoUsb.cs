using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace StickerSheet {
    // Windows USBPRINT device interfaces, independent of the print spooler.
    // No driver replacement, background polling or device writes on discovery.
    internal sealed class CameoUsb : IDisposable, ICameoLink {
        static readonly Guid UsbPrint=new Guid("28d78fad-5a12-11d1-ae5b-0000f803a8c2");
        // Enumerate only exact USBPRINT hardware pairs. The friendly
        // name also keys calibration profiles, so retain the 5 Alpha label.
        // Reference table and model families:
        // https://github.com/fablabnbg/inkscape-silhouette/blob/main/silhouette/Graphtec.py
        const string Prefix=@"\\?\usb#";
        const string Label="Silhouette CAMEO ";
        const string Separator="  \u00b7  USB  ";
        static readonly string[] Order={"5a","5","4","3"};
        static string KeyPrefix(string model) {
            return Label+(model=="5a"?"5\u03b1":model)+Separator;
        }
        internal static string Model(string name) {
            if(name!=null)foreach(var model in Order) {
                string first=KeyPrefix(model);
                if(name.Length>first.Length && name.StartsWith(first,StringComparison.OrdinalIgnoreCase))return model;
            }
            return null;
        }
        internal static string Style(string name) {
            string model=Model(name);
            return model==null || model=="5a"?"5a":"classic";
        }
        internal static int MaxForce(string name) {
            string model=Model(name);
            return model=="3" || model=="4"?33:40;
        }
        internal static int MaxSpeed(string name) {
            return Model(name)=="3"?10:30;
        }
        internal static string AutoStyle() {return AutoStyle(Inventory().Keys);}
        internal static string AutoStyle(IEnumerable<string> names) {
            // Prefer a connected Alpha when several generations coexist.
            bool classic=false;
            foreach(string name in names) {
                string model=Model(name);
                if(model=="5a")return "5a";
                if(model!=null)classic=true;
            }
            return classic?"classic":"5a";
        }
        internal static Dictionary<string,string> FromPaths(IEnumerable<string> paths) {
            var found=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            string suffix="#"+UsbPrint.ToString("B");
            foreach(string path in paths) {
                if(String.IsNullOrEmpty(path) || !path.StartsWith(Prefix,StringComparison.OrdinalIgnoreCase) ||
                    !path.EndsWith(suffix,StringComparison.OrdinalIgnoreCase))continue;
                string[] parts=path.Split('#');
                if(parts.Length!=4 || String.IsNullOrWhiteSpace(parts[2]))continue;
                string model;
                switch(parts[1].ToUpperInvariant()) {
                    case "VID_3844&PID_0001":model="5a";break;
                    case "VID_0B4D&PID_1140":model="5";break;
                    case "VID_0B4D&PID_1137":model="4";break;
                    case "VID_0B4D&PID_112F":model="3";break;
                    case "VID_0B4D&PID_1121":
                    case "VID_0B4D&PID_112B":
                        string old=parts[1].EndsWith("1121")?"1":"2";
                        throw new IOException("CAMEO "+old+" is unsupported. Disconnect it and use a CAMEO 3, 4, 5 or 5 Alpha.");
                    default:continue; // Do not probe other printers, plotters or variants.
                }
                string key=KeyPrefix(model)+parts[2].ToUpperInvariant();
                if(found.ContainsKey(key))throw new IOException("Two CAMEO devices have the same identifier. Connect one at a time.");
                found.Add(key,path);
            }
            return found;
        }
        [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)]
        static extern int CM_Get_Device_Interface_List_SizeW(out int size,ref Guid id,string instance,uint flags);
        [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)]
        static extern int CM_Get_Device_Interface_ListW(ref Guid id,string instance,[Out] char[] output,int length,uint flags);
        [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)]
        static extern SafeFileHandle CreateFileW(string path,uint access,uint share,IntPtr security,uint mode,uint flags,IntPtr template);
        [DllImport("kernel32.dll",SetLastError=true)]static extern bool CancelIoEx(SafeFileHandle file,IntPtr operation);
        [DllImport("kernel32.dll",SetLastError=true)]static extern bool GetOverlappedResult(SafeFileHandle file,IntPtr op,out uint bytes,bool wait);
        [DllImport("kernel32.dll",SetLastError=true)]static extern bool ReadFile(SafeFileHandle file,IntPtr data,uint size,IntPtr count,IntPtr operation);
        [DllImport("kernel32.dll",SetLastError=true)]static extern bool WriteFile(SafeFileHandle file,IntPtr data,uint size,IntPtr count,IntPtr operation);

        internal static Dictionary<string,string> Inventory() {
            var id=UsbPrint;
            for(int retry=0;retry<3;retry++) {
                int n;
                int result=CM_Get_Device_Interface_List_SizeW(out n,ref id,null,0);
                if(result!=0 || n<1 || n>1048576)throw new IOException("Windows cannot enumerate USB printer interfaces ("+result+").");
                var buffer=new char[n];
                result=CM_Get_Device_Interface_ListW(ref id,null,buffer,n,0);
                if(result==26)continue; // CR_BUFFER_SMALL on a hotplug
                if(result!=0)throw new IOException("USB enumeration failed ("+result+").");
                return FromPaths(new string(buffer).Split('\0'));
            }
            throw new IOException("The USB device list changed. Refresh and try again.");
        }
        static IOException Problem(string message,int code) {
            string detail=code==32 || code==5?"Close Silhouette Studio and any other cutter software, then reconnect the USB cable. ":"";
            return new IOException(message+" "+detail+new Win32Exception(code).Message+" ("+code+").");
        }
        // Each operation owns native memory until the driver confirms completion,
        // including the cancellation path after a timeout or device disconnection.
        sealed class Transfer:IDisposable {
            readonly EventWaitHandle done=new EventWaitHandle(false,EventResetMode.ManualReset);
            readonly SafeFileHandle handle;
            readonly IntPtr ov,buffer;
            readonly int capacity;
            internal bool pending;
            internal Transfer(SafeFileHandle h,int size) {
                handle=h;capacity=size;
                buffer=Marshal.AllocHGlobal(size);
                ov=Marshal.AllocHGlobal(IntPtr.Size*3+8);
            }
            internal void Begin(byte[] data) {
                if(pending)throw new InvalidOperationException("USB transfer still active.");
                int length=data==null?capacity:data.Length;
                if(length<1 || length>capacity)throw new ArgumentOutOfRangeException("length");
                done.Reset();
                for(int i=0;i<IntPtr.Size*2+8;i+=4)Marshal.WriteInt32(ov,i,0);
                Marshal.WriteIntPtr(ov,IntPtr.Size*2+8,done.SafeWaitHandle.DangerousGetHandle());
                if(data!=null)Marshal.Copy(data,0,buffer,length);
                bool immediate=data==null?ReadFile(handle,buffer,(uint)length,IntPtr.Zero,ov):
                    WriteFile(handle,buffer,(uint)length,IntPtr.Zero,ov);
                if(!immediate) {
                    int e=Marshal.GetLastWin32Error();
                    if(e!=997)throw Problem(data==null?"Cannot read the CAMEO.":"Cannot write to the CAMEO.",e);
                }
                pending=true;
                if(immediate)done.Set();
            }
            internal int End(int timeout,CancellationToken cancel) {
                int signal=WaitHandle.WaitAny(new WaitHandle[]{done,cancel.WaitHandle},timeout);
                cancel.ThrowIfCancellationRequested();
                if(signal==WaitHandle.WaitTimeout)return -1;
                uint n;
                bool ok=GetOverlappedResult(handle,ov,out n,true);
                int error=ok?0:Marshal.GetLastWin32Error();
                pending=false;
                if(!ok)throw Problem("CAMEO USB transfer failed.",error);
                if(n>capacity)throw new IOException("Unexpected USB transfer size.");
                return (int)n;
            }
            internal byte[] Bytes(int count) {
                var data=new byte[count];Marshal.Copy(buffer,data,0,count);return data;
            }
            public void Dispose() {
                if(pending) {
                    CancelIoEx(handle,ov);
                    uint ignored;
                    GetOverlappedResult(handle,ov,out ignored,true);
                    pending=false;
                }
                done.Dispose();Marshal.FreeHGlobal(ov);Marshal.FreeHGlobal(buffer);
            }
        }
        readonly SafeFileHandle device;
        readonly Transfer input,output;
        readonly List<byte> pending=new List<byte>();
        bool disposed;
        public CameoUsb(string name) {
            string path;
            if(name==null || !Inventory().TryGetValue(name,out path))
                throw new IOException("The selected USB CAMEO is no longer connected. Refresh the device list.");
            device=CreateFileW(path,0xc0000000,0,IntPtr.Zero,3,0x40000000,IntPtr.Zero);
            if(device.IsInvalid)throw Problem("Could not open the CAMEO.",Marshal.GetLastWin32Error());
            try {
                input=new Transfer(device,512);
                output=new Transfer(device,1024);
                input.Begin(null);
            } catch {Dispose();throw;}
        }
        public void Write(byte[] bytes,CancellationToken token) {
            token.ThrowIfCancellationRequested();
            output.Begin(bytes);
            // A busy device can hold a motion write until it has space.
            // Remain cancellable, with no replay after a timeout or short write.
            bool motion=bytes[0]==(byte)'M' || bytes[0]==(byte)'D';
            int n=output.End(motion?120000:5000,token);
            if(n!=bytes.Length)throw new IOException("Incomplete CAMEO USB write. Delivery is uncertain. The job will not be retried.");
        }
        string ReadTimeout() {
            // A partial frame must not survive the quiet check and prefix a
            // new status reply. The caller will close this connection.
            if(pending.Count!=0)throw new IOException("Incomplete USB reply from the CAMEO. Check the connection.");
            return null;
        }
        public string Read(int timeout,CancellationToken token) {
            var clock=Stopwatch.StartNew();
            while(true) {
                token.ThrowIfCancellationRequested();
                int end=pending.IndexOf(3);
                if(end>=0) {
                    string message=Encoding.ASCII.GetString(pending.ToArray(),0,end);
                    pending.RemoveRange(0,end+1);
                    return message;
                }
                long left=timeout-clock.ElapsedMilliseconds;
                if(left<=0)return ReadTimeout();
                int count=input.End((int)left,token);
                if(count<0)return ReadTimeout();
                if(count>0)pending.AddRange(input.Bytes(count));
                if(pending.Count>2048)throw new IOException("Invalid CAMEO reply.");
                input.Begin(null);
                if(count==0)Thread.Sleep(10);
            }
        }
        public void Dispose() {
            if(disposed)return;
            disposed=true;
            if(device!=null && !device.IsInvalid)CancelIoEx(device,IntPtr.Zero);
            try {if(input!=null)input.Dispose();}
            finally {try {if(output!=null)output.Dispose();}finally {device.Dispose();}}
        }
    }
    internal interface ICameoLink {
        void Write(byte[] bytes,CancellationToken token);
        string Read(int timeout,CancellationToken token);
    }
}
