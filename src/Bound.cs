using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;

// Every window of the six apps belongs to the frame. One per app is docked,
// also before its page is first opened. The others (a second window, or one
// that cannot be docked) are only hidden and shown together with the frame.
namespace AIRail {
internal static partial class Native {
    internal sealed partial class Layout {
        readonly List<Target> extras=new List<Target>();
        internal bool Holds(int platform){return docks[platform].Live;}
        // The frame goes away: nothing of the apps may stay on the desktop.
        internal void Stow(IEnumerable<Target> open){
            StowDocks();
            foreach(var t in open){
                if(!t.Alive||Has(t.H)||!IsWindowVisible(t.H)||IsIconic(t.H)||extras.Any(e=>e.H==t.H))continue;
                // Without a recovery record the window could be lost.
                try{Guard.Hold(t,Read(t.H));}catch(InvalidOperationException){continue;}
                extras.Add(t);
                Dock.Popups(t.H,false);
                SetWindowPos(t.H,IntPtr.Zero,0,0,0,0,0x4297); // posted hide
            }
        }
        internal void StowDocks(){foreach(var dock in docks)dock.Away(true);}
        // Back behind the frame. A busy window is tried again on the next tick.
        internal void Unstow(IntPtr parent){
            foreach(var dock in docks)dock.Away(false);
            extras.RemoveAll(delegate(Target t){
                if(t.Alive){
                    if(Stuck(t.H,SwitchProbeMs))return false;
                    if(!IsWindowVisible(t.H))SetWindowPos(t.H,parent,0,0,0,0,0x4253);
                    if(!Dock.Popups(t.H,true))return false;
                }
                Guard.Drop(t.H);return true;
            });
        }
#if TEST
        [DllImport("user32.dll",CharSet=CharSet.Unicode,EntryPoint="CreateWindowExW")] static extern IntPtr NewWindow(int ex,string cls,string text,int style,int x,int y,int w,int h,IntPtr owner,IntPtr menu,IntPtr app,IntPtr param);
        static IntPtr Fake(int style,IntPtr owner){
            return NewWindow(0x08000080,"STATIC","Bound Test",style,-30000,-30000,640,490,owner,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
        }
        internal static bool CheckStow(){
            IntPtr host=Fake(0x00CF0000,IntPtr.Zero),spare=Fake(0x10CF0000,IntPtr.Zero),dialog=Fake(unchecked((int)0x90C00000),spare),parked=Fake(0x00CF0000,IntPtr.Zero);
            var layout=new Layout();
            try{
                var second=new Target{App="Codex",H=spare,Pid=me};
                var docked=new Target{App="Claude",H=parked,Pid=me};
                if(!layout.docks[2].Tuck(host,docked)||!layout.Holds(2)||layout.Holds(0))return false;
                // A docked window that showed itself behind the frame.
                SetWindowPos(parked,IntPtr.Zero,0,0,0,0,0x253);
                // The verifier starts hidden, which swallows the first WS_VISIBLE.
                SetWindowPos(spare,IntPtr.Zero,0,0,0,0,0x253);
                if(!IsWindowVisible(parked)||!IsWindowVisible(spare)||!IsWindowVisible(dialog))return false;
                layout.Stow(new[]{second,docked});layout.Stow(new[]{second,docked});
                if(IsWindowVisible(parked)||IsWindowVisible(spare)||IsWindowVisible(dialog)||
                    layout.extras.Count!=1||layout.Managed.Count()!=2)return false;
                layout.Unstow(host);
                return IsWindowVisible(spare)&&IsWindowVisible(dialog)&&!IsWindowVisible(parked)&&layout.extras.Count==0&&layout.Holds(2);
            }finally{layout.Restore();foreach(var h in new[]{dialog,spare,parked,host})DestroyWindow(h);}
        }
        // A shaped window is refused without showing or activating it.
        internal static bool CheckRefusal(){
            IntPtr host=Fake(0x00CF0000,IntPtr.Zero),shaped=Fake(0x00CF0000,IntPtr.Zero);
            var dock=new Dock(null);
            try{
                SetWindowRgn(shaped,CreateRectRgn(0,0,300,200),false);
                return !dock.Tuck(host,new Target{App="Muse",H=shaped,Pid=me})&&!dock.Live&&!IsWindowVisible(shaped);
            }finally{DestroyWindow(shaped);DestroyWindow(host);}
        }
        internal static bool CheckActivePage(){
            IntPtr host=Fake(0x00CF0000,IntPtr.Zero),page=Fake(0x00CF0000,IntPtr.Zero);
            SetWindowPos(host,IntPtr.Zero,-30000,-30000,1180,760,0x14);
            try{return Dock.CheckAway(host,page);}
            finally{DestroyWindow(page);DestroyWindow(host);}
        }
        // Taking over a maximized window must neither show nor restore it.
        internal static bool CheckQuietTuck(){
            IntPtr host=Fake(0x00CF0000,IntPtr.Zero),big=Fake(0x01CF0000,IntPtr.Zero);
            var dock=new Dock(null);
            try{return IsZoomed(big)&&dock.Tuck(host,new Target{App="Obsidian",H=big,Pid=me})&&IsZoomed(big)&&!IsWindowVisible(big)&&dock.Live;}
            finally{DestroyWindow(big);dock.Restore();DestroyWindow(host);}
        }
#endif
    }
}
internal sealed partial class Rail {
    // Follow a window opened outside the frame once. If it refuses, leave it.
    readonly HashSet<IntPtr> offered=new HashSet<IntPtr>();
    void Adopt(IEnumerable<Target> open,bool leaving){
        if(preview||closing||!ready||pendingPage!=null)return;
        if(!leaving&&(!IsVisible||WindowState==WindowState.Minimized||sizeMove||held!=null||sizingRail||UsingFolders||!Native.LeftButtonUp()))return;
        for(int i=0;i<names.Length;i++){
            // A launch in progress places its own window.
            if(layout.Holds(i)||(!leaving&&i==waiting))continue;
            var t=chosen[i]!=null&&chosen[i].Alive?chosen[i]:open.FirstOrDefault(o=>o.Platform==i&&Native.Supported(o));
            if(t==null||t.Platform!=i||!Native.Supported(t))continue;
            if(!leaving&&t.H==Native.GetForegroundWindow()){
                // In use right now: put the frame around it, do not hide it.
                if(!offered.Add(t.H))continue;
                chosen[i]=t;Switch(i);return;
            }
            if(layout.Tuck(hwnd,t))chosen[i]=t;
        }
    }
    bool gathered;
    void Gather(){
        if(preview||closing||!ready||gathered)return;
        // Runs while the frame is closing. An error here would end the program
        // and put every window back on the desktop.
        try{
            var open=Native.List(false);
            Adopt(open,true);
            // Also a window that the user bound to a page by hand.
            layout.Stow(open.Concat(chosen.Where(t=>t!=null)));
        }catch(Exception e){Notice(e.Message);}
    }
}
}
