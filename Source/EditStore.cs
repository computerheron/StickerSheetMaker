using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace StickerSheet {
    // Portable, per-artwork adjustments. Only write when the user applies
    // changes. The archive and source art never receive any edit data.
    internal sealed class EditStore {
        readonly Dictionary<string,MoveEdit[]> memory=new Dictionary<string,MoveEdit[]>();
        readonly string root;
        public EditStore(string folder=null) {
            root=folder??Path.Combine(Engine.Root,"Edits");
        }
        string FileName(string path,string edge,int aggression) {
            var f=new FileInfo(path);
            string identity=f.FullName.ToUpperInvariant()+"\n"+f.Length+"-"+f.LastWriteTimeUtc.Ticks;
            // Stroke coordinates refer to the trimmed image. A different
            // import mode can change that coordinate system for the same file.
            if(!String.IsNullOrEmpty(edge) && edge!="none") {
                identity+="\n"+edge;
                // 50 is the original detection strength. Keep old keys valid.
                if(aggression!=50)identity+="\n"+aggression.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            using(var sha=SHA256.Create()) {
                byte[] id=sha.ComputeHash(Encoding.UTF8.GetBytes(identity));
                return Path.Combine(root,BitConverter.ToString(id).Replace("-","")+".json");
            }
        }
        public MoveEdit[] Get(string path,string edge="none",int aggression=50) {
            string file=FileName(path,edge,aggression);
            MoveEdit[] changes;
            if(memory.TryGetValue(file,out changes)) return changes;
            if(!File.Exists(file))return new MoveEdit[0];
            try {
                changes=Job.Serializer().Deserialize<MoveEdit[]>(File.ReadAllText(file));
                if(changes==null || changes.Any(x=>x==null || (!x.redraw && (x.r<=0 || x.r>10000)) ||
                    !(x.line=="blue" || x.line=="red" || x.line=="both")))throw new InvalidDataException();
                return memory[file]=changes;
            } catch(Exception) {
                throw new IOException("Cannot read the saved adjustments in "+file+". The original image is unchanged.");
            }
        }
        public void Discard(string path,string edge="none",int aggression=50) {
            // Reuse the per-artwork key so a batch reload can only clear
            // the particular image named in the confirmation.
            string file=FileName(path,edge,aggression);
            try { File.Delete(file); }
            catch(DirectoryNotFoundException) { /* No edits saved yet. */ }
            memory.Remove(file);
        }
        public string Save(string path,MoveEdit[] changes,string edge="none",int aggression=50) {
            string file=FileName(path,edge,aggression);
            memory[file]=changes;
            // A GUID in the same directory keeps the atomic move on-volume.
            // Appending it to the full artwork key can exceed MAX_PATH.
            string part=Path.Combine(root,"."+Guid.NewGuid().ToString("N")+".tmp");
            try {
                Directory.CreateDirectory(root);
                File.WriteAllText(part,Job.Serializer().Serialize(changes),new UTF8Encoding(false));
                if(File.Exists(file))File.Replace(part,file,null);else File.Move(part,file);
                return null;
            } catch(Exception ex) {
                return "Edits are available for this session only. "+ex.Message;
            } finally {
                try { if(File.Exists(part))File.Delete(part); }catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
    }
}
