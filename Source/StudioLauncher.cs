using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace StickerSheet {
    internal static class StudioLauncher {
        [DllImport("shlwapi.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern int AssocQueryStringW(uint flags, uint kind, string extension,
            string verb, StringBuilder result, ref uint characters);

        static string FindStudio() {
            // Query the executable only. Never run a registry command template
            // or send the sheet to an unrelated default viewer.
            const uint executable=2; // ASSOCSTR_EXECUTABLE
            var buffer=new StringBuilder(32768);
            uint length=(uint)buffer.Capacity;
            if(AssocQueryStringW(0,executable,".studio3","open",buffer,ref length)==0) {
                string path=buffer.ToString().Trim().Trim('"');
                if(path.Length>3 && path[1]==':' && path[2]=='\\' &&
                    String.Equals(Path.GetFileName(path).Replace(" ",""),"SilhouetteStudio.exe",
                        StringComparison.OrdinalIgnoreCase) && File.Exists(path))return path;
            }
            foreach(var folder in new[]{Environment.SpecialFolder.ProgramFiles,
                                        Environment.SpecialFolder.ProgramFilesX86}) {
                string root=Environment.GetFolderPath(folder);
                if(String.IsNullOrEmpty(root))continue;
                foreach(string sub in new[]{@"Silhouette America\Silhouette Studio","Silhouette Studio"}) {
                    string path=Path.Combine(root,sub,"Silhouette Studio.exe");
                    if(File.Exists(path))return path;
                }
            }
            throw new FileNotFoundException("Could not find Silhouette Studio. Install it or set it as the default app for .studio3 files.");
        }

        public static void Open(string path) {
            string project=Path.GetFullPath(path);
            if(!String.Equals(Path.GetExtension(project),".studio3",StringComparison.OrdinalIgnoreCase)
                || project.IndexOf('"')>=0 || !File.Exists(project))
                throw new FileNotFoundException("Choose an existing .studio3 project.",project);
            string studio=FindStudio();
            var start=new ProcessStartInfo(studio,"\""+project+"\"") {
                UseShellExecute=false, WorkingDirectory=Path.GetDirectoryName(studio)
            };
            try {
                using(var process=Process.Start(start)) {
                    if(process==null)throw new IOException("Silhouette Studio did not start.");
                }
            } catch(Win32Exception ex) {
                throw new IOException("Could not start Silhouette Studio. "+ex.Message,ex);
            }
        }
    }
}
