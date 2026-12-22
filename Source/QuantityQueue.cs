using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace StickerSheet {
    internal sealed partial class MainWindow {
        // Only the UI thread touches the queue. A request always belongs to
        // the design that was selected when the button was pressed.
        sealed class CopyRequest {
            public int index, delta;
            public bool fill;
        }
        readonly List<CopyRequest> copyQueue=new List<CopyRequest>();
        CopyRequest inFlight;
        bool counting;
        int CurrentCount(int index) {
            if(designs!=null)return designs[index].count;
            if(!AutomaticSheet && InputText.Length>0)return 1;
            return current!=null && current.sheet!=null?current.info.copies:0;
        }
        int DisplayCount() {
            int n=CurrentCount(selected);
            if(inFlight!=null && inFlight.index==selected)
                n=inFlight.fill?-1:Math.Max(1,n+inFlight.delta);
            foreach(var r in copyQueue)if(r.index==selected) {
                if(r.fill)n=-1;
                else if(n>=0)n=Math.Max(1,n+r.delta);
            }
            return n;
        }
        void DrawCount() {
            int n=DisplayCount();
            quantity.Text=n<0?"\u2026":n==0?"Auto":n.ToString();
            fewer.Enabled=n!=1;
            more.Enabled=n<4096;
            maximum.Enabled=n>=0;
        }
        void RequestCopies(int delta,bool max=false) {
            if(!sheetMode || closing || (Busy && !counting) || (!counting && (Batch || InputText.Length==0)))return;
            var tail=copyQueue.LastOrDefault();
            if(max) {
                // A Max command supersedes unstarted additions for this design.
                if(tail!=null && tail.index==selected)copyQueue.RemoveAt(copyQueue.Count-1);
                copyQueue.Add(new CopyRequest{index=selected,fill=true});
            } else {
                int n=DisplayCount();
                if((delta<0 && n==1) || (delta>0 && (n<0 || n>=4096)))return;
                if(tail==null || tail.index!=selected || tail.fill) {
                    tail=new CopyRequest{index=selected};
                    copyQueue.Add(tail);
                }
                tail.delta+=delta;
                if(tail.delta==0)copyQueue.RemoveAt(copyQueue.Count-1);
            }
            DrawCount();
            if(!counting)DrainCopies();
        }
        async Task<Result> LiveSheet(Job job,CancellationToken token) {
            // Keep the geometry needed by Sheet and Back with this preview.
            job.shapes=true;
            var key=job.Key();
            IProgress<string> report=new Progress<string>(delegate(string phase) {
                if(cancelSource==null || cancelSource.Token!=token || token.IsCancellationRequested)return;
                if(phase.StartsWith("Hard sort"))status.Text="Hard sorting\u2026";
            });
            var result=await Task.Run(()=>Engine.Run(job,key,token,report.Report,false,"live"),token);
            token.ThrowIfCancellationRequested();
            AcceptQuantities(result);
            return result;
        }
        // Validate a trial in one pass over the rows, even for very large mixes.
        static int[] PlacementCounts(Result result) {
            var rows=result.info.placements;
            if(rows==null || rows.Length!=result.info.copies || rows.Length>4096)
                throw new InvalidDataException("Incomplete sheet preview.");
            var actual=new int[result.design.stickers.Length];
            foreach(var row in rows) {
                if(row==null || (row.Length!=4 && row.Length!=5) ||
                    (row.Length==5 && !(row[4]>=.01 && row[4]<=100)) ||
                    row[0]<0 || row[0]>=actual.Length || row[0]!=(int)row[0])
                    throw new InvalidDataException("Invalid sticker placement.");
                actual[(int)row[0]]++;
            }
            return actual;
        }
        static void AcceptQuantities(Result result) {
            var job=result.design;
            var counts=result.info.counts;
            if(counts==null || counts.Length!=job.stickers.Length || result.sheet==null)
                throw new InvalidDataException("Incomplete sheet preview.");
            var actual=PlacementCounts(result);
            for(int i=0;i<counts.Length;i++) {
                int requested=job.stickers[i].count;
                int minimum=job.balance ? (job.stickers[i].beforeFill??requested) : requested;
                if(actual[i]!=counts[i] || counts[i]<minimum ||
                    (!job.balance && i!=job.fill_index && counts[i]!=requested) ||
                    (i==job.fill_index && job.fill_limit.HasValue && counts[i]>job.fill_limit.Value))
                    throw new InvalidDataException("Unexpected copy count.");
            }
            for(int i=0;i<counts.Length;i++) {
                var member=job.stickers[i];
                if(job.balance && counts[i]>member.count && !member.beforeFill.HasValue)
                    member.beforeFill=member.count;
                member.count=counts[i];
            }
            job.fill_index=null;job.fill_limit=null;
        }
        async void DrainCopies() {
            counting=true;
            bool refresh=pending;
            ClearQueue();
            cancelSource=new CancellationTokenSource();
            var token=cancelSource.Token;
            SetBusy(true);
            status.Text="Updating\u2026";
            try {
                // Let the current input dispatch finish. Further clicks merge while
                // a calculation is running, with at most one request on the worker.
                await Task.Yield();
                token.ThrowIfCancellationRequested();
                var list=Snapshot();
                var prior=poses;
                if(AutomaticSheet) {
                    var auto=sheetResult!=null && sheetResult.key==RespectPlacement(list[0].Copy()).Key() ? sheetResult :
                        await Trial(list[0],true,token);
                    list[0].count=auto.info.copies;
                    prior=auto.info.placements;
                }
                while(copyQueue.Count>0) {
                    token.ThrowIfCancellationRequested();
                    inFlight=copyQueue[0];copyQueue.RemoveAt(0);
                    int index=inFlight.index, before=list[index].count;
                    int target=Math.Max(1,Math.Min(4096,before+inFlight.delta));
                    if(!inFlight.fill && target==before){inFlight=null;continue;}
                    status.Text=inFlight.fill?"Finding max\u2026":"Updating\u2026";
                    var trial=list.Select(d=>d.Copy()).ToList();
                    if(target<before)trial[index].count=target;
                    var job=Compose(trial,prior,false);
                    if(inFlight.fill || target>before) {
                        job.fill_index=index;
                        if(!inFlight.fill)job.fill_limit=target;
                    }
                    var result=await LiveSheet(job,token);
                    token.ThrowIfCancellationRequested();
                    int accepted=trial[index].count;
                    bool full=inFlight.fill || accepted<target;
                    inFlight=null;
                    // Requests for still more copies at this same capacity need
                    // no additional search. Preserve later decreases and changes
                    // to a different design.
                    if(full && copyQueue.Count>0 && copyQueue[0].index==index &&
                       (copyQueue[0].fill || copyQueue[0].delta>0))copyQueue.RemoveAt(0);
                    if(accepted!=before || refresh || sheetResult==null) {
                        if(accepted!=before)trial[index].beforeFill=null;
                        ReleaseLayout();RememberLayout(result);
                        designs=trial.ToArray();
                        list=trial;prior=poses;
                        sheetResult=current=result;
                        surface.Single=false;
                        surface.ShowImage(result.sheet);
                        refresh=false;
                    }
                    DrawCount();
                    if(full)Write("Maximum found for "+Path.GetFileName(list[index].source)+": "+accepted+" copies. Other quantities were kept.");
                }
                if(current!=null && current.sheet!=null) {
                    UpdateSummary(current);
                    progress.Value=1000;
                }
            } catch(OperationCanceledException) {
                status.Text="Canceled";
            } catch(Exception ex) {
                status.Text="Check log";
                Write(ex.Message+" Kept the last verified quantities.");
            } finally {
                copyQueue.Clear();inFlight=null;counting=false;
                cancelSource.Dispose();cancelSource=null;
                SetBusy(false);
                if(closing)BeginInvoke((Action)Close);
                else if(refresh)InvalidateResult();
            }
        }
    }
}
