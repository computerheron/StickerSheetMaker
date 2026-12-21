using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace StickerSheet {
    // Keep only small receipts for this session. Never assume a similarly
    // named project on disk is ours or still contains the same work.
    internal sealed class SavedSheets {
        sealed class Receipt {
            public string requested, actual, key;
            public bool balanced;
            public byte[] digest;
        }
        readonly Dictionary<string,Receipt> files=new Dictionary<string,Receipt>(StringComparer.OrdinalIgnoreCase);
        public void Forget(string source) {files.Remove(source);}
        static string Fingerprint(string key) {
            using(var sha=SHA256.Create())return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(key)));
        }
        public void Remember(Job job,string key,string requested,string actual,byte[] project) {
            using(var sha=SHA256.Create()) {
                files[job.source]=new Receipt{requested=requested,actual=actual,key=Fingerprint(key),
                    balanced=job.balance,digest=sha.ComputeHash(project)};
            }
        }
        public string Find(Job job,string key,string requested) {
            Receipt r;
            if(!files.TryGetValue(job.source,out r) || (job.balance && !r.balanced) || r.key!=Fingerprint(key) ||
              !(String.Equals(r.requested,requested,StringComparison.OrdinalIgnoreCase) ||
                String.Equals(r.actual,requested,StringComparison.OrdinalIgnoreCase)))return null;
            try {
                using(var stream=File.OpenRead(r.actual))
                using(var sha=SHA256.Create()) {
                    if(System.Linq.Enumerable.SequenceEqual(r.digest,sha.ComputeHash(stream)))return r.actual;
                }
            } catch(IOException) {} catch(UnauthorizedAccessException) {}
            Forget(job.source);
            return null;
        }
    }
    internal static class CompanionLauncher {
        // A UTF-8 pipe supports long batch selections without shell quoting,
        // a temporary playlist or a command-line length limit.
        public static async Task Open(List<string> sheets) {
            string program=Path.Combine(Engine.Root,"StickerPrintAndCut.exe");
            if(!File.Exists(program))throw new FileNotFoundException(
                "Keep StickerPrintAndCut.exe in the same folder as Sticker Sheet Maker.");
            var start=new ProcessStartInfo(program,"--sheet-list"){
                UseShellExecute=false,WorkingDirectory=Engine.Root,RedirectStandardInput=true
            };
            using(var child=Process.Start(start)) {
                if(child==null)throw new IOException("Sticker Print and Cut did not start.");
                var bytes=Encoding.UTF8.GetBytes(Job.Serializer().Serialize(sheets)+"\n");
                using(var pipe=child.StandardInput.BaseStream) {
                    await pipe.WriteAsync(bytes,0,bytes.Length);
                    await pipe.FlushAsync();
                }
            }
        }
    }
}
