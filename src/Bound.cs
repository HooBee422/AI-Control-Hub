using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;

// Every window of the apps in the rail belongs to the frame. One per app is docked,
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
        [DllImport("user32.dll")] static extern IntPtr CreateMenu();
        [DllImport("user32.dll")] static extern bool SetMenu(IntPtr h,IntPtr menu);
        internal static bool CheckAdded(){
            // Not 0x80: a tool window is never a main window.
            Func<int,IntPtr> make=style=>NewWindow(0x08000000,"STATIC","Added Test",style,-30000,-30000,640,490,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
            IntPtr host=Fake(0x00CF0000,IntPtr.Zero),main=make(0x00CF0000),login=make(0x00C80000),menu=make(0x00CF0000);
            var layout=new Layout();
            try{
                int id=AppBook.Add(new Extra{Name="Added",Exe="AddedTest",Launch="x"},new string[0]);
                Func<IntPtr,Target> of=h=>new Target{App="AddedTest",H=h,Pid=me};
                SetMenu(menu,CreateMenu());
                if(id!=AppBook.First||!Supported(of(main))||Supported(of(login))||Supported(of(menu)))return false;
                if(!layout.Tuck(host,of(main))||!layout.Holds(id)||layout.Tuck(host,of(login)))return false;
                return layout.ReleaseOne(of(main))&&!layout.Holds(id);
            }finally{
                layout.Restore();foreach(var h in new[]{main,login,menu,host})DestroyWindow(h);
                System.IO.File.Delete(AppBook.FilePath);AppBook.Load();
            }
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
        foreach(int i in order){
            // A launch in progress places its own window.
            if(layout.Holds(i)||(!leaving&&(i==waiting||i==settling)))continue;
            var t=chosen[i]!=null&&chosen[i].Alive?chosen[i]:Best(open.Where(o=>o.Platform==i&&Native.Supported(o)),i);
            if(t==null||t.Platform!=i||!Native.Supported(t))continue;
            if(!leaving&&t.H==Native.GetForegroundWindow()){
                // In use right now: put the frame around it, do not hide it.
                if(!offered.Add(t.H))continue;
                chosen[i]=t;Switch(i);return;
            }
            // This may be a start window that the app replaces in a moment.
            if(!leaving&&JustLaunched(i,15))continue;
            if(layout.Tuck(hwnd,t))chosen[i]=t;
        }
    }
    // Helpers of an added program can have windows too. Prefer its own.
    static Target Best(IEnumerable<Target> open,int id){
        var e=AppBook.At(id);
        return e==null?open.FirstOrDefault():open.OrderByDescending(t=>Native.Supported(t)).ThenByDescending(t=>string.Equals(t.App,e.Exe,StringComparison.OrdinalIgnoreCase)).FirstOrDefault();
    }
    bool gathered;
    void Gather(){
        if(preview||closing||!ready||gathered)return;
        // Runs while the frame is closing. An error here would end the program
        // and put every window back on the desktop.
        try{
            // A removed app is the user's own business again.
            var open=Native.List(false).Where(t=>order.Contains(t.Platform)).ToList();
            Adopt(open,true);
            // Also a window that the user bound to a page by hand.
            layout.Stow(open.Concat(chosen.Where(t=>t!=null)));
        }catch(Exception e){Notice(e.Message);}
    }
}
}
