using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace StickerSheet {
    // Keep the native frame, sizing borders, system menu, maximize/restore
    // and keyboard moves. During a restored caption drag the form follows
    // the latest screen point. Never replay a backlog of pointer deltas.
    internal class MotionForm : Form, IMessageFilter {
        const int CaptionDown=0xA1, Caption=2, WmMouseMove=0x200, LeftUp=0x202,
            CancelMode=0x1F, CaptureChanged=0x215, WmNcActivate=0x86;
        const uint NoSize=1, NoZOrder=4, NoActivate=16, NoOwnerZOrder=512,
            NoSendChanging=1024, DeferErase=8192;
        [DllImport("user32.dll")]
        static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
        [DllImport("user32.dll")]
        static extern int GetMessagePos();
        static Point ScreenPoint(long packed) {
            return new Point(unchecked((short)packed),unchecked((short)(packed>>16)));
        }
        internal sealed class CaptionPath {
            readonly Point origin,press;
            readonly Size threshold;
            readonly long interval=Math.Max(1,Stopwatch.Frequency/120);
            long next;
            internal Point Origin {get{return origin;}}
            internal bool Started {get;private set;}
            internal CaptionPath(Point start,Point down,Size drag) {
                origin=start;press=down;threshold=drag;
            }
            internal bool Sample(Point pointer,long now,bool release,out Point position) {
                int dx=pointer.X-press.X,dy=pointer.Y-press.Y;
                position=new Point(origin.X+dx,origin.Y+dy);
                if(!Started && Math.Abs(dx)*2<threshold.Width && Math.Abs(dy)*2<threshold.Height)return false;
                Started=true;
                if(!release && now<next)return false;
                next=now+interval;
                return true;
            }
        }
        CaptionPath path;
        Rectangle display;
        Timer trailing;
        bool pendingPoint;

        void BeginCaption(Point press) {
            display=Screen.FromPoint(press).Bounds;
            path=new CaptionPath(Location,press,SystemInformation.DragSize);
            Application.AddMessageFilter(this);
        }
        // The focused editor handles Escape itself. Cancel the move before
        // that key can reach a child and discard the user's draft.
        bool IMessageFilter.PreFilterMessage(ref Message m) {
            if(path==null || m.Msg!=0x100 || m.WParam.ToInt32()!=(int)Keys.Escape)return false;
            FinishCaption(true);
            return true;
        }
        bool SnapEdge(Point p) {
            if(!display.Contains(p))display=Screen.FromPoint(p).Bounds;
            if(p.X>display.Left+4 && p.X<display.Right-5 && p.Y>display.Top+4)return false;
            // Don't enter the native move loop at a seam between displays.
            var beyond=new Point(p.X<=display.Left+4?display.Left-1:
                p.X>=display.Right-5?display.Right:p.X,p.Y<=display.Top+4?display.Top-1:p.Y);
            return !Screen.FromPoint(beyond).Bounds.Contains(beyond);
        }
        void MoveOnly(Point location) {
            if(location==Location || IsDisposed || !IsHandleCreated)return;
            // Do not synchronously repaint the windows exposed underneath
            // us, resize descendants, change focus, or force a paint here.
            if(!SetWindowPos(Handle,IntPtr.Zero,location.X,location.Y,0,0,
                NoSize|NoZOrder|NoActivate|NoOwnerZOrder|NoSendChanging|DeferErase))
                Location=location;
        }
        void Follow(Point cursor,bool release) {
            var gesture=path;
            if(gesture==null)return;
            bool already=gesture.Started;
            Point target;
            if(gesture.Sample(cursor,Stopwatch.GetTimestamp(),release,out target)) {
                pendingPoint=false;
                if(!already)OnResizeBegin(EventArgs.Empty);
                if(path==gesture)MoveOnly(target);
            } else if(gesture.Started && !pendingPoint) {
                // A slow final movement might be the last sample before a
                // pause. Catch it once without an always-running poll loop.
                pendingPoint=true;
                if(trailing==null) {
                    trailing=new Timer {Interval=9};
                    trailing.Tick+=delegate {
                        trailing.Stop();
                        if(pendingPoint && path!=null && (MouseButtons&MouseButtons.Left)!=0) {
                            pendingPoint=false;Follow(MousePosition,false);
                        }
                    };
                }
                if(!trailing.Enabled)trailing.Start();
            }
        }
        void FinishCaption(bool cancel) {
            var gesture=path;
            if(gesture==null)return;
            path=null;pendingPoint=false;
            Application.RemoveMessageFilter(this);
            if(trailing!=null)trailing.Stop();
            if(Capture)Capture=false;
            if(!gesture.Started || IsDisposed || Disposing)return;
            if(cancel)MoveOnly(gesture.Origin);
            OnResizeEnd(EventArgs.Empty);
        }
        protected override void WndProc(ref Message m) {
            if(m.Msg==CaptionDown && m.WParam.ToInt32()==Caption && path==null &&
               WindowState==FormWindowState.Normal && Enabled && ModifierKeys==Keys.None) {
                Capture=true;
                if(Capture) {
                    BeginCaption(ScreenPoint(m.LParam.ToInt64()));
                    m.Result=IntPtr.Zero;
                    return;
                }
            }
            if(path!=null) {
                if(m.Msg==WmMouseMove || m.Msg==LeftUp) {
                    // Only use live positions during motion. The mouse might
                    // have moved on by the time a queued release is handled.
                    bool release=m.Msg==LeftUp || (m.WParam.ToInt64()&1)==0;
                    var p=release?ScreenPoint(GetMessagePos()):MousePosition;
                    Follow(p,release);
                    if(release)FinishCaption(false);
                    else if(path!=null && path.Started && SnapEdge(p)) {
                        Follow(p,true);FinishCaption(false);
                        var caption=Message.Create(Handle,CaptionDown,(IntPtr)Caption,
                            (IntPtr)unchecked((p.Y<<16)|(p.X&65535)));
                        base.WndProc(ref caption);
                    }
                    m.Result=IntPtr.Zero;
                    return;
                }
                if(m.Msg==CancelMode || m.Msg==CaptureChanged ||
                    (m.Msg==WmNcActivate && m.WParam==IntPtr.Zero))FinishCaption(false);
            }
            base.WndProc(ref m);
        }
        protected override void OnHandleDestroyed(EventArgs e) {
            if(path!=null)Application.RemoveMessageFilter(this);
            path=null;pendingPoint=false;
            if(trailing!=null){trailing.Dispose();trailing=null;}
            base.OnHandleDestroyed(e);
        }
    }
}
