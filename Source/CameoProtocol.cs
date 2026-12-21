using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace StickerSheet {
    internal sealed class CameoState {
        internal string Firmware,Model;
        internal bool Alpha {get{return Model=="5a";}}
        internal int MarkCount {get{return Alpha?4:3;}}
        internal string Marks {get{return Alpha?"four":"three";}}
        internal int Status,Tool,Second;
        internal string StatusName {
            get {
                switch(Status) {
                    case 0:return "Ready";
                    case 1:return "Moving or busy";
                    case 2:return "Media unloaded";
                    case 3:case 4:return "Paused or interrupted ("+Status+")";
                    default:return "Unknown state ("+Status+")";
                }
            }
        }
        internal string ToolName {
            get {
                switch(Tool) {
                    case -2:return "Manual setup (CAMEO 3)";
                    case -1:return "Unavailable";
                    case 0:return "No tool detected";
                    case 1:return "Manual blade";
                    case 2:return "AutoBlade";
                    case 3:return "Deep-cut blade";
                    case 4:return "ID 4 (Kraft or custom)";
                    case 5:return "Rotary blade";
                    case 7:return "Pen";
                    default:return "Unknown tool ("+Tool+")";
                }
            }
        }
        internal string ToolDisplay {get{return "Carriage 1   ·   "+ToolName;}}
    }

    // One worker owns the exclusive USB connection for one operation. No
    // retries after uncertain transmission, no resumption of interrupted cuts.
    internal sealed class CameoProtocol {
        readonly ICameoLink link;
        readonly string selectedModel;
        readonly CancellationToken token;
        readonly Action<string,int> progress;
        const int ReplyTimeout=5000;
        internal const int QuietTime=250;
        // The USB printer queue can outlive an earlier handle. No requests
        // are outstanding at the start of an inspection, so none of these
        // frames can be replies to this session. Never drain during a job.
        void ClearOldReplies() {
            for(int n=0;n<=8;n++) {
                token.ThrowIfCancellationRequested();
                string old=link.Read(QuietTime,token);
                token.ThrowIfCancellationRequested();
                if(old==null)return;
            }
            throw new IOException("The CAMEO is still sending earlier replies. Wait for it to finish and close other cutter software.");
        }
        internal CameoProtocol(ICameoLink link,CancellationToken token,Action<string,int> progress,string deviceName=null) {
            if(deviceName!=null) {
                selectedModel=CameoUsb.Model(deviceName);
                if(selectedModel==null)throw new IOException("Unknown CAMEO model. Refresh the device list.");
            }
            this.link=link;this.token=token;this.progress=progress??delegate{};
        }
        void Pause(int ms) {
            if(token.WaitHandle.WaitOne(ms))token.ThrowIfCancellationRequested();
        }
        void Send(byte[] data) {
            token.ThrowIfCancellationRequested();
            link.Write(data,token);
        }
        void Escape(byte code) { Send(new byte[]{27,code}); }
        void Text(string data) {Send(Encoding.ASCII.GetBytes(data+"\x03"));}
        void Block(params string[] fields) {Text(String.Join("\x03",fields));}
        string Receive(string description,int timeout=ReplyTimeout) {
            string reply=link.Read(timeout,token);
            token.ThrowIfCancellationRequested();
            if(reply==null)throw new IOException("No "+description+" reply from the CAMEO. Check the machine before starting another job.");
            return reply;
        }
        int Status() {
            Escape(5);
            string response=Receive("status");
            // Do not let a late ' 0' registration response authorize motion.
            if(response.Length!=1 || response[0]<'0' || response[0]>'9')
                throw new IOException("Unexpected CAMEO status. Check the cutter and reconnect.");
            return response[0]-'0';
        }
        static string FirmwareModel(string fw) {
            // The space between the model name and generation varies.
            // Do not accept a Plus, Pro, or unknown firmware by prefix.
            const RegexOptions flags=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
            var match=Regex.Match(fw,@"\ACAMEO *(3|4|5|5 *ALPHA|5A) +V[0-9]+\.[0-9]+\z",flags);
            if(match.Success) {
                string model=match.Groups[1].Value;
                return model.Length==1?model:"5a";
            }
            if(Regex.IsMatch(fw,@"\ACAMEO *(1|2)? +V[0-9]+\.[0-9]+\z",flags))
                throw new IOException("This CAMEO is too old. Select a CAMEO 3, 4, 5 or 5 Alpha.");
            throw new IOException("The device did not identify itself as a supported CAMEO 3, 4, 5 or 5 Alpha.");
        }
        string Firmware(CameoState device) {
            Text("FG");
            string fw=Receive("firmware").Trim();
            string model=FirmwareModel(fw);
            if((selectedModel!=null && selectedModel!=model) || (device.Model!=null && model!=device.Model))
                throw new IOException("The CAMEO firmware and selected USB model disagree. Reconnect the cutter and refresh the list.");
            device.Model=model;
            return fw;
        }
        static string DescribeFrame(string frame) {
            if(frame==null)return "no reply";
            if(frame.Length==0)return "an empty reply";
            var text=new StringBuilder();
            foreach(char c in frame.Substring(0,Math.Min(24,frame.Length))) {
                if(c<' ' || c>126)text.AppendFormat("\\x{0:X2}",(int)c);
                else text.Append(c);
            }
            return "["+text+(frame.Length>24?"...":"")+"]";
        }
        void Tools(CameoState info,bool afterScan=false) {
            // ESC NAK tool detection was introduced with the CAMEO 4.
            // Do not send a depth command to an unverified holder on the 3.
            if(info.Model=="3") {info.Tool=info.Second=-2;return;}
            // Ask once. A delayed ready/firmware message can precede the
            // actual tool frame. It can never identify a tool or an empty slot.
            Escape(21);
            var clock=Stopwatch.StartNew();
            string last=null;
            for(int i=0;i<3;i++) {
                token.ThrowIfCancellationRequested();
                long left=ReplyTimeout-clock.ElapsedMilliseconds;
                if(left<=0)break;
                string frame=link.Read((int)left,token);
                token.ThrowIfCancellationRequested();
                if(frame==null)break;
                last=frame;
                var match=Regex.Match(frame,@"\A[ \t\r\n]*([0-9]{1,3})[ \t\r\n]*,[ \t\r\n]*([0-9]{1,3})[ \t\r\n]*\z");
                if(match.Success) {
                    info.Tool=Int32.Parse(match.Groups[1].Value,CultureInfo.InvariantCulture);
                    info.Second=Int32.Parse(match.Groups[2].Value,CultureInfo.InvariantCulture);
                    return;
                }
                // Do not skip a malformed pair, a busy/error state or a
                // padded registration acknowledgement in the wrong place.
                if(frame!="" && frame!="0" && !String.Equals(frame.Trim(),info.Firmware,StringComparison.Ordinal))break;
            }
            throw new IOException("Tool check failed "+(afterScan?"after registration":"before registration")+
                ". Expected two carriage IDs. Received "+DescribeFrame(last)+".");
        }
        internal CameoState Inspect() {
            ClearOldReplies();
            var state=new CameoState{Status=Status(),Tool=-1,Second=-1};
            if(state.Status!=0 && state.Status!=2)return state;
            state.Firmware=Firmware(state);Tools(state);
            return state;
        }
        static void RequireReady(int status) {
            if(status==0)return;
            if(status==2)throw new IOException("Load the matching printed sheet on the cutting mat.");
            throw new IOException("CAMEO is not ready. "+new CameoState{Status=status}.StatusName+". Check the machine.");
        }
        void WaitReady(int timeout=120000) {
            var timer=Stopwatch.StartNew();
            while(timer.ElapsedMilliseconds<timeout) {
                int state=Status();
                if(state==0)return;
                if(state!=1)RequireReady(state);
                Pause(80);
            }
            throw new IOException("The CAMEO did not return to ready. Check the machine. No automatic retry.");
        }
        static void CheckDepth(CameoState device,int? autoDepth) {
            // Holder IDs can describe an adapter instead of the tip inside it.
            // Only explicit electronic adjustment depends on tool identity.
            if(!autoDepth.HasValue)return;
            if(device.Tool!=2)throw new IOException("AutoBlade adjustment was selected but carriage 1 no longer reports an AutoBlade. Review the job with depth adjustment off.");
            if(autoDepth.Value<1 || autoDepth.Value>10)throw new IOException("Choose an AutoBlade depth from 1 through 10.");
        }

        static void CheckPage(CameoState device,CutJob page) {
            if(device.MarkCount!=page.MarkCount)
                throw new IOException("The selected CAMEO requires "+device.Marks+" registration marks. Check the printed page and cutter.");
            int maxForce=device.Model=="3" || device.Model=="4"?33:40;
            int maxSpeed=device.Model=="3"?10:30;
            foreach(var layer in page.Layers) {
                if(layer.Force>maxForce || layer.Speed>maxSpeed)
                    throw new IOException("This cutter supports up to force "+maxForce+" and speed "+maxSpeed+". Review the cut settings.");
            }
        }
        void Initialize(CameoState device,CutJob page) {
            RequireReady(device.Status);
            CheckPage(device,page);
            progress("Preparing the cutting mat",1);
            Escape(4);
            if(Firmware(device)!=device.Firmware)throw new IOException("CAMEO identification changed.");
            // TG1 is the physical mat for both sizes. Paper is aligned at
            // the top left. Z uses the page's vertical then horizontal span.
            Block("TG1","FN0","TB50,0",@"\0,0",
                String.Format(CultureInfo.InvariantCulture,"Z{0},{1}",page.HeightSteps,page.WidthSteps),"J1");
            Pause(120);WaitReady();
        }
        // USBPRINT can interleave short ENQ status reports and copies of
        // FG replies with the response to the optical search. They are
        // distinguishable on the wire. Never trim or parse the scanner
        // result as a number: "1" is busy, "    1" rejects registration.
        static bool OtherReport(string frame,CameoState device) {
            return frame=="0" || frame=="1" || frame=="" ||
                (device.Firmware!=null && String.Equals(frame.TrimEnd(' '),device.Firmware,StringComparison.Ordinal));
        }
        void PrepareSearch(CameoState device) {
            // No search is outstanding here. Allow the sensor setup to
            // settle, and never carry a queued result into the new scan.
            for(int i=0;i<4;i++) {
                token.ThrowIfCancellationRequested();
                string frame=link.Read(QuietTime,token);
                token.ThrowIfCancellationRequested();
                if(frame==null)return;
                if(!OtherReport(frame,device))
                    throw new IOException("Unexpected reply before scanning "+DescribeFrame(frame)+". No paths sent. Check the cutter.");
            }
            throw new IOException("The CAMEO is still reporting earlier activity. No scan started. Close other cutter software.");
        }
        void ReadRegistration(CameoState device) {
            const int deadline=65000,limit=32;
            var watch=Stopwatch.StartNew();
            int skipped=0;
            string last=null;
            while(true) {
                token.ThrowIfCancellationRequested();
                long remaining=deadline-watch.ElapsedMilliseconds;
                if(remaining<=0)break;
                string frame=link.Read((int)remaining,token);
                token.ThrowIfCancellationRequested();
                if(frame==null || watch.ElapsedMilliseconds>deadline)break;
                // Retain the strict Alpha result. Legacy USBPRINT can
                // return a single space before zero. Neither accepts a
                // bare ready status, nor any failure with a later zero.
                if(frame=="    0" || (!device.Alpha && frame==" 0"))return;
                if(OtherReport(frame,device)) {
                    if(++skipped>limit)
                        throw new IOException("Too many unrelated USB replies during registration. No paths sent. Close other cutter software.");
                    last=frame;
                    if(skipped==1)progress("Waiting for the "+device.Marks+"-mark result from the CAMEO",4);
                    continue;
                }
                string elapsed=(watch.ElapsedMilliseconds/1000.0).ToString("0.0",CultureInfo.InvariantCulture)+" s";
                if(frame=="    1" || (!device.Alpha && frame==" 1"))
                    throw new IOException("The CAMEO rejected the marks (scanner code 1 after "+elapsed+"). No paths sent. Check the "+device.Marks+" marks and sheet alignment.");
                throw new IOException("Unexpected scanner reply "+DescribeFrame(frame)+" ("+frame.Length+" bytes after "+elapsed+"). No paths sent. Check the cutter.");
            }
            throw new IOException("No "+device.Marks+"-mark result from the CAMEO."+
                (last==null?"":" Last unrelated reply "+DescribeFrame(last)+".")+" No paths sent. Check the cutter and USB connection.");
        }
        void Register(CameoState device,CutJob page) {
            progress("Scanning "+device.Marks+" corner marks",3);
            // The scan starts 4 mm before the mark, independently of the
            // saved cutter shift. The mark itself is the origin for M/D.
            Block("TB50,0","TB99","TB52,2",
                "TB51,"+page.ArmSteps.ToString(CultureInfo.InvariantCulture),
                "TB53,"+page.StrokeSteps.ToString(CultureInfo.InvariantCulture),"TB55,1");
            PrepareSearch(device);
            Text(String.Format(CultureInfo.InvariantCulture,"{0},{1},{2},{3},{4}",
                device.Alpha?"TB124":"TB123",page.SpanY,page.SpanX,page.OriginY-80,page.OriginX-80));
            // Only read until the terminal scanner result. Do not poll
            // status, restart the search or send paths while waiting.
            ReadRegistration(device);
            WaitReady(20000);
            progress((device.Alpha?"Four":"Three")+" registration marks confirmed",6);
        }
        internal void Scan(int widthSteps=6096,int heightSteps=6096,int originX=200,int originY=200,
                int spanX=0,int spanY=0,int armSteps=163,int strokeSteps=10) {
            var device=Inspect();
            RequireReady(device.Status);
            int right=checked(originX+(spanX==0?widthSteps-400:spanX));
            int bottom=checked(originY+(spanY==0?heightSteps-400:spanY));
            int[][] corners={new[]{originX,originY},new[]{right,originY},new[]{originX,bottom},new[]{right,bottom}};
            if(!device.Alpha)Array.Resize(ref corners,3);
            var page=CutJob.Page(widthSteps/508.0,heightSteps/508.0,device.Alpha?"5a":"classic",
                corners,armSteps,strokeSteps,true);
            Initialize(device,page);
            Register(device,page);
            Park();
            progress("Registration confirmed. No paths sent.",100);
        }
        void Park() {
            Block("L0",@"\0,0","M0,0","J0","FN0","TB50,0");
            Pause(120);WaitReady();
        }
        void Profile(CameoState device,CutJob.Layer layer) {
            string force="FX"+layer.Force.ToString(CultureInfo.InvariantCulture)+",1";
            string speed="!"+layer.Speed.ToString(CultureInfo.InvariantCulture)+",1";
            if(device.Model=="3") {
                // Original dual carriage uses the earlier force/speed
                // sequence, no TJ acceleration commands or tool query.
                Block("J1",speed,force,"FE0,1","FF1,0,1","FF1,1,1","FC0,1,1","FC18,1,1","FY0");
                return;
            }
            Block("J1",force,"TJ0",speed,
                "FC0,1,1","FE0,1","FF1,0,1","FF1,1,1",force,"TJ3","FC18,1,1");
        }
        internal bool MotionStarted {get;private set;}
        internal TimeSpan CuttingTime {get;private set;}
        internal void Run(CutJob job,int? autoDepth) {
            if(job==null || job.Layers.Count==0 || job.Commands<1)throw new InvalidDataException("No cut paths.");
            var device=Inspect();
            RequireReady(device.Status);
            CheckDepth(device,autoDepth);
            Initialize(device,job);
            Profile(device,job.Layers[0]);
            if(autoDepth.HasValue)Text("TF"+autoDepth.Value.ToString(CultureInfo.InvariantCulture)+",1");
            Pause(150);WaitReady();
            Register(device,job);
            Tools(device,true);
            CheckDepth(device,autoDepth);
            RequireReady(Status());
            var cutting=Stopwatch.StartNew();
            int completed=0;
            foreach(var layer in job.Layers) {
                token.ThrowIfCancellationRequested();
                if(completed>0){Profile(device,layer);Pause(80);WaitReady();}
                int index=0;
                foreach(var stroke in layer.Strokes) {
                    token.ThrowIfCancellationRequested();
                    progress("Cutting · "+layer.Name+" · "+(++index)+" of "+layer.Strokes.Length,
                        7+(int)(91L*completed/job.Commands));
                    // Transfer completion controls the next write. Never ask
                    // for motion completion or sleep partway through a ring.
                    // At most one contour is queued, including its final lift.
                    // A failed USB write may already have moved the blade.
                    MotionStarted=true;
                    foreach(byte[] packet in stroke.Packets)Send(packet);
                    Pause(50);
                    WaitReady(stroke.ReadyTimeout);
                    completed+=stroke.Count;
                }
            }
            CuttingTime=cutting.Elapsed;
            progress("Returning to start",99);
            Park();
            progress("Cut sent. CAMEO reports ready.",100);
        }
    }
}
