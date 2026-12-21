using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace StickerSheet {
    // Start and Dispose belong to the main thread. Only the original window
    // owns the mutex. Later launches send one ordered batch and await receipt.
    internal sealed class PreviewInstance : IDisposable {
        const int MaxBytes=16*1024*1024;
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
        Mutex owner;
        bool owns;
        volatile bool stopping;
        NamedPipeServerStream pipe;

        static string CheckPath(string path) {
            if(String.IsNullOrEmpty(path) || path.Length<4 || path[1]!=':' || path[2]!='\\' ||
               !Char.IsLetter(path[0]) || path.IndexOf(':',2)>=0 || path.Any(Char.IsControl) ||
               !String.Equals(Path.GetExtension(path),".studio3",StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Choose a .studio3 sheet on a local or mapped drive.");
            return Path.GetFullPath(path);
        }
        static async Task<byte[]> ReadExactly(PipeStream stream,int size) {
            if(size<0 || size>MaxBytes)throw new InvalidDataException("Invalid sheet list size.");
            byte[] data=new byte[size];
            for(int at=0;at<size;) {
                int count=await stream.ReadAsync(data,at,size-at).ConfigureAwait(false);
                if(count==0)throw new EndOfStreamException();
                at+=count;
            }
            return data;
        }
        static T WithinLimit<T>(Task<T> work) {
            if(Task.WhenAny(work,Task.Delay(10000)).GetAwaiter().GetResult()!=work)
                throw new TimeoutException("The other preview window did not respond.");
            return work.GetAwaiter().GetResult();
        }
        static async Task<bool> Send(PipeStream stream,byte[] packet) {
            await stream.WriteAsync(BitConverter.GetBytes(packet.Length),0,4).ConfigureAwait(false);
            if(packet.Length>0)await stream.WriteAsync(packet,0,packet.Length).ConfigureAwait(false);
            var response=await ReadExactly(stream,1).ConfigureAwait(false);
            return response[0]==1;
        }
        void Listen(Action<string[]> receive) {
            while(!stopping) {
                try {
                    pipe.WaitForConnection();
                    int size=BitConverter.ToInt32(WithinLimit(ReadExactly(pipe,4)),0);
                    var text=Utf8.GetString(WithinLimit(ReadExactly(pipe,size)));
                    var files=text.Length==0?new string[0]:text.Split('\n').Select(CheckPath).ToArray();
                    if(stopping)return;
                    receive(files);
                    pipe.WriteByte(1);
                    // Let the sender consume the acknowledgement before
                    // Disconnect discards any remaining buffered data.
                    WithinLimit(pipe.ReadAsync(new byte[1],0,1));
                } catch(Exception) {
                    // A broken or rejected request gets no acknowledgement.
                    // Its sender reports a delivery error to the user.
                } finally {
                    try {pipe.Disconnect();}
                    catch(IOException) {} catch(InvalidOperationException) {}
                }
            }
        }
        public bool Start(string[] files,Action<string[]> receive) {
            if(owner!=null || stopping)throw new InvalidOperationException();
            SecurityIdentifier user,logon;
            using(var identity=WindowsIdentity.GetCurrent()) {
                user=identity.User;
                logon=identity.Groups.OfType<SecurityIdentifier>()
                    .FirstOrDefault(id=>id.Value.StartsWith("S-1-5-5-",StringComparison.Ordinal));
            }
            string name;
            using(var process=Process.GetCurrentProcess())
                name="StickerPrintAndCut.Previews.080."+process.SessionId+"."+user.Value;
            var access=new MutexSecurity();
            access.SetAccessRuleProtection(true,false);
            access.AddAccessRule(new MutexAccessRule(user,MutexRights.FullControl,AccessControlType.Allow));
            bool created;
            owner=new Mutex(false,@"Local\"+name,out created,access);
            var wait=Stopwatch.StartNew();
            while(wait.ElapsedMilliseconds<7000) {
                try {owns=owner.WaitOne(0);}catch(AbandonedMutexException){owns=true;}
                if(owns) {
                    var rules=new PipeSecurity();
                    rules.SetAccessRuleProtection(true,false);
                    rules.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),
                        PipeAccessRights.FullControl,AccessControlType.Deny));
                    rules.AddAccessRule(new PipeAccessRule(logon??user,PipeAccessRights.FullControl,AccessControlType.Allow));
                    pipe=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous,4096,4096,rules);
                    var thread=new Thread(new ThreadStart(delegate{Listen(receive);}));
                    thread.IsBackground=true;thread.Start();
                    return true;
                }
                using(var client=new NamedPipeClientStream(".",name,PipeDirection.InOut,
                    PipeOptions.Asynchronous,TokenImpersonationLevel.Identification)) {
                    try {client.Connect(250);}
                    catch(TimeoutException){continue;}
                    catch(IOException){Thread.Sleep(50);continue;}
                    var packet=Utf8.GetBytes(String.Join("\n",files.Select(CheckPath)));
                    if(packet.Length>MaxBytes)throw new IOException("Select fewer sheets at once.");
                    try {
                        if(WithinLimit(Send(client,packet)))return false;
                    } catch(IOException ex) {
                        throw new IOException("The preview window closed before confirming receipt. Open the sheets again.",ex);
                    }
                    throw new IOException("The preview window could not accept these sheets.");
                }
            }
            throw new TimeoutException("Could not reach the open Sticker Print and Cut window. Try again.");
        }
        public void Dispose() {
            stopping=true;
            if(pipe!=null)pipe.Dispose();
            if(owner!=null) {
                if(owns)owner.ReleaseMutex();
                owner.Dispose();owner=null;
            }
        }
    }
}
