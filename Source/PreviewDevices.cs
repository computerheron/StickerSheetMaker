using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;

namespace StickerSheet {
    // Read the Windows inventory only. A printer queue, even one named
    // CAMEO, does not by itself establish that a cutter is connected.
    internal static class PreviewDevices {
        static ManagementObjectSearcher Inventory(string query) {
            var search=new ManagementObjectSearcher(query);
            // Bound the wait for each batch if the local WMI provider stalls.
            search.Options.ReturnImmediately=true;
            search.Options.Timeout=TimeSpan.FromSeconds(10);
            return search;
        }

        public static string[] Cameos() {
            return CameoUsb.Inventory().Keys.OrderBy(k=>CameoUsb.Style(k)=="5a"?0:1).ThenBy(k=>k,StringComparer.OrdinalIgnoreCase).ToArray();
        }

        public static string[] Printers() {
            var names=new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
            string preferred=null;
            using(var search=Inventory("SELECT Name, Default FROM Win32_Printer"))
            using(var rows=search.Get()) {
                foreach(ManagementObject row in rows)using(row) {
                    string name=Convert.ToString(row["Name"]);
                    if(String.IsNullOrWhiteSpace(name))continue;
                    names.Add(name);
                    if(Convert.ToBoolean(row["Default"]))preferred=name;
                }
            }
            return names.OrderByDescending(name=>name==preferred).ToArray();
        }
    }
}
