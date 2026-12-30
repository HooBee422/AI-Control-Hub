using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.IO;

namespace AIRail {
internal sealed class Target {
    public IntPtr H;
    public uint Pid;
    public string App, Caption;
    // Set while listing windows, when more than the process name is needed.
    internal Extra Owner;
    public bool Alive { get { return H!=IntPtr.Zero && Native.Same(H,Pid); } }
    // Keep the Chromium input thread and its native paste/IME events intact.
    public bool NativeEditor { get { return Platform>=0&&Platform!=3; } }
    public bool NativeWindow { get { return Platform>=0; } }
    public int Platform {
        get {
            if (App.Equals("ChatGPT",StringComparison.OrdinalIgnoreCase)||App.Equals("Codex",StringComparison.OrdinalIgnoreCase)) return 0;
            if (App.Equals("Antigravity",StringComparison.OrdinalIgnoreCase)) return 1;
            if (App.Equals("Claude",StringComparison.OrdinalIgnoreCase)) return 2;
            if(App.Equals("Muse.Root",StringComparison.OrdinalIgnoreCase)||App.Equals("Muse",StringComparison.OrdinalIgnoreCase)) return 3;
            if(App.Equals("WorkBuddy-app",StringComparison.OrdinalIgnoreCase)||App.Equals("WorkBuddy",StringComparison.OrdinalIgnoreCase)) return 4;
            if(App.Equals("Obsidian",StringComparison.OrdinalIgnoreCase))return 5;
            return Owner!=null?AppBook.IndexOf(Owner):AppBook.ByName(App);
        }
    }
}
internal static partial class Native {
    [StructLayout(LayoutKind.Sequential)] internal struct XY {public int X,Y;}
    [StructLayout(LayoutKind.Sequential)] internal struct Box {
        public int L,T,R,B;
        public int W { get { return R-L; } }
        public int H { get { return B-T; } }
        public Box(int l,int t,int r,int b) {L=l; T=t; R=r; B=b;}
        public override string ToString(){return L+","+T+" "+W+"x"+H;}
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Placement {
        public int len,flags,show;
        public XY min,max;
        public Box normal;
    }
    [StructLayout(LayoutKind.Sequential)] struct Display {public int size; public Box bounds,work; public int flags;}
    delegate bool Visitor(IntPtr h,IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(Visitor cb,IntPtr data);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] internal static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h,int mode);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder s,int n);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h,int index);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h,int fallback);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr h,ref Display di);
    [DllImport("user32.dll")] internal static extern uint GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr h,out Box rc);
    [DllImport("user32.dll")] internal static extern bool SetWindowPos(IntPtr h,IntPtr z,int x,int y,int w,int ht,uint f);
    [DllImport("user32.dll")] internal static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr h);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr h,uint msg,IntPtr w,IntPtr l,uint flags,uint ms,out IntPtr result);
    // Windows needs five seconds to call a window hung. Until then every
    // synchronous move of a busy guest would freeze this frame as well.
    internal const int SwitchProbeMs=16;
    internal static bool Stuck(IntPtr h,int ms=100){
        IntPtr unused;
        return IsHungAppWindow(h)||(SendMessageTimeout(h,0,IntPtr.Zero,IntPtr.Zero,2,(uint)ms,out unused)==IntPtr.Zero&&IsWindow(h));
    }
    // A program that is still starting answers now and then, but blocks for
    // long in between, and everything done to its window waits with it. Let
    // it calm down first. Never call this on the interface thread.
    internal static bool Settle(Target t,int patience=4000){
        try{using(var p=Process.GetProcessById((int)t.Pid))if(DateTime.Now-p.StartTime>TimeSpan.FromSeconds(60))return true;}
        catch(Exception){return true;}
        var clock=Stopwatch.StartNew();int calm=0;
        while(clock.ElapsedMilliseconds<patience&&t.Alive){
            calm=Stuck(t.H,20)?0:calm+1;
            if(calm==5)return true;
            System.Threading.Thread.Sleep(40);
        }
        return false;
    }
    // Keep a window off screen until its first frame has been painted.
    internal static void Cloak(IntPtr h,bool on){int v=on?1:0;DwmSetWindowAttribute(h,13,ref v,4);}
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h,int how);
    [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr h,ref Placement p);
    [DllImport("user32.dll")] static extern bool SetWindowPlacement(IntPtr h,ref Placement p);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h,int attr,out int value,int size);
    [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")] static extern int GetFrame(IntPtr h,int attr,out Box value,int size);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h,int attr,ref int value,int size);
    // A second launch asks the running frame to show itself. In the tray it
    // has no main window to look up, but still receives a broadcast.
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h,int msg,IntPtr w,IntPtr l);
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] internal static extern IntPtr DefWindowProc(IntPtr h,int msg,IntPtr w,IntPtr l);
    internal static readonly int ShowRequest=RegisterWindowMessage("AI.Sidebar.55e4468b.show");
    internal static void AskToShow(){AllowSetForegroundWindow(-1);PostMessage(new IntPtr(0xFFFF),ShowRequest,IntPtr.Zero,IntPtr.Zero);}
    static readonly uint me=(uint)Process.GetCurrentProcess().Id;
    public static bool Same(IntPtr h,uint pid){uint id;return IsWindow(h)&&GetWindowThreadProcessId(h,out id)!=0&&pid==id;}
    public static void Square(IntPtr h){int one=1; DwmSetWindowAttribute(h,33,ref one,4);}
    public static List<Target> List(bool others) {
        var result=new List<Target>();
        var names=new Dictionary<uint,string>();var owners=new Dictionary<uint,Extra>();
        EnumWindows(delegate(IntPtr h,IntPtr p){
            try {
                if (!IsWindowVisible(h) || GetWindow(h,4)!=IntPtr.Zero || (GetWindowLong(h,-20)&0x80)!=0) return true;
                uint id;GetWindowThreadProcessId(h,out id);
                if(id==me || id==0) return true;
                string name;
                if(!names.TryGetValue(id,out name))names[id]=name=AppBook.ProcessName(id);
                if(name==null)return true;
                var t=new Target{Pid=id,H=h,App=name};
                if(t.Platform<0&&AppBook.Any){
                    Extra owner;
                    if(!owners.TryGetValue(id,out owner))owners[id]=owner=AppBook.Owner(name,id);
                    t.Owner=owner;
                }
                if(!others && t.Platform<0)return true;
                if(Guard.Closing(id))return true;
                int cloak;
                if(DwmGetWindowAttribute(h,14,out cloak,4)==0&&cloak!=0)return true;
                Box rect;GetWindowRect(h,out rect);
                if(!IsIconic(h) && (rect.W<240 || rect.H<170))return true;
                var sb=new StringBuilder(400);GetWindowText(h,sb,sb.Capacity);
                if(sb.Length==0) return true;
                t.Caption=sb.ToString().Replace("\r"," ").Replace("\n"," ");
                result.Add(t);
            }catch{}
            return true;
        },IntPtr.Zero);
        return result;
    }
    public static Box Work(IntPtr h) {
        var d=new Display();d.size=Marshal.SizeOf(d);
        if(!GetMonitorInfo(MonitorFromWindow(h,1),ref d))throw new InvalidOperationException("无法确定当前屏幕");
        return d.work;
    }
    // The start size comes from the main screen, but the window opens on the
    // screen with the pointer. On a smaller one the caption would end up
    // above the top edge, where it cannot be dragged.
    internal static Box Inside(Box r,Box work){
        if(r.L>=work.L&&r.T>=work.T&&r.R<=work.R&&r.B<=work.B)return r;
        int w=Math.Min(r.W,(int)(work.W*0.97)),h=Math.Min(r.H,(int)(work.H*0.95));
        int l=work.L+(work.W-w)/2,t=work.T+(work.H-h)/2;
        return new Box(l,t,l+w,t+h);
    }
    // Directly below another window, without activating either.
    internal static void PutBelow(IntPtr h,IntPtr above){SetWindowPos(h,above,0,0,0,0,0x13);}
    internal static bool Ours(IntPtr h){uint pid;GetWindowThreadProcessId(h,out pid);return pid==(uint)System.Diagnostics.Process.GetCurrentProcess().Id;}
    // A new height around the same middle, in a single move.
    internal static void Stretch(IntPtr h,double height){
        Box r;if(!GetWindowRect(h,out r))return;
        int tall=(int)Math.Round(height*GetDpiForWindow(h)/96.0),top=r.T-(tall-r.H)/2;
        var n=Inside(new Box(r.L,top,r.R,top+tall),Work(h));
        SetWindowPos(h,IntPtr.Zero,n.L,n.T,n.W,n.H,0x14);
    }
    internal static void KeepOnScreen(IntPtr h){
        Box r;if(!GetWindowRect(h,out r))return;
        var n=Inside(r,Work(h));
        if(!n.Equals(r))SetWindowPos(h,IntPtr.Zero,n.L,n.T,n.W,n.H,0x14);
    }
    public static Placement Read(IntPtr h) {
        var s=new Placement();s.len=Marshal.SizeOf(s);
        if(!GetWindowPlacement(h,ref s))throw new InvalidOperationException("无法读取这个窗口的位置");
        return s;
    }
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h,out Box r);
    [DllImport("user32.dll")] static extern IntPtr GetDesktopWindow();
    [DllImport("user32.dll")] internal static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll",SetLastError=true)] static extern IntPtr SetParent(IntPtr h,IntPtr parent);
    [DllImport("user32.dll",EntryPoint="SetWindowLongW",SetLastError=true)] static extern int SetBits(IntPtr h,int index,int value);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern IntPtr CreateWindowEx(int ex,string cls,string text,int style,int x,int y,int w,int ht,IntPtr parent,IntPtr menu,IntPtr app,IntPtr param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr SetFocus(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetWindowDpiAwarenessContext(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll",EntryPoint="SetThreadDpiHostingBehavior",ExactSpelling=true)] static extern int SetHosting(int value);
    internal static int SetThreadDpiHostingBehavior(int value){
        try{return SetHosting(value);}catch(EntryPointNotFoundException){return -1;}
    }
    [DllImport("user32.dll")] static extern bool AreDpiAwarenessContextsEqual(IntPtr a,IntPtr b);
    [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr h,IntPtr r,bool redraw);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int l,int t,int r,int b);
    [DllImport("gdi32.dll")] static extern int CombineRgn(IntPtr dest,IntPtr src,IntPtr minus,int mode);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr r);
    [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr h);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h,ref XY p);
    public static Box Client(IntPtr h){
        Box r;GetClientRect(h,out r);XY pt=new XY();ClientToScreen(h,ref pt);return new Box(pt.X,pt.Y,pt.X+r.W,pt.Y+r.H);
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder name,int n);
    [DllImport("user32.dll")] static extern IntPtr GetMenu(IntPtr h);
    internal static string TitleOf(IntPtr h){var s=new StringBuilder(400);GetWindowText(h,s,s.Capacity);return s.ToString();}
    public static bool Supported(Target app){
        if(app==null||app.Platform<0||!app.Alive)return false;
        var name=new StringBuilder(90);GetClassName(app.H,name,name.Capacity);
        // An added program can have any kind of window. Sign-in and other
        // fixed dialogs stay as they are, and a menu bar would be cut off.
        if(app.Platform>=AppBook.First)
            return (Style(app.H)&0x50000)!=0&&(Style(app.H)&0x40000000)==0&&(ExStyle(app.H)&0x80)==0&&GetMenu(app.H)==IntPtr.Zero&&
                name.ToString()!="ApplicationFrameWindow";
        return app.Platform==3 ? name.ToString()=="WinUIDesktopWin32WindowClass" && (ExStyle(app.H)&0x80)==0 : name.ToString()=="Chrome_WidgetWin_1";
    }
    public static void Standalone(Target app){
        if(app==null||!app.Alive)return;
        if(IsIconic(app.H))ShowWindowAsync(app.H,9);
        SetForegroundWindow(app.H);
    }
    [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h,int how);
    public static int Style(IntPtr h){return GetWindowLong(h,-16);}
    public static int ExStyle(IntPtr h){return GetWindowLong(h,-20);}
    static void Change(IntPtr h,int index,int value){
        if(GetWindowLong(h,index)==value)return;
        SetBits(h,index,value);
        int actual=GetWindowLong(h,index);
        int mask=index==-16?unchecked((int)0xC0CF0000):0x40080;
        if(((actual^value)&mask)!=0)throw new InvalidOperationException("窗口样式未生效 "+index+" "+actual.ToString("X8")+"/"+value.ToString("X8"));
    }
    public static void Prepare(IntPtr h){
        Change(h,-16,Style(h)|0x02000000);
    }
    internal static bool LeftButtonUp(){return (GetKeyState(1)&0x8000)==0;}
    internal sealed partial class Layout {
        const int child=0x40000000,visible=0x10000000,chrome=0x00CF0000;
        sealed class Entry {
            internal Target t;
            internal Placement before;
            internal int style,ex;
            internal IntPtr slot;
            internal int x=-1,w=-1,h=-1,dpi=-1;
            internal bool touched,quiet;
        }
        readonly Dictionary<IntPtr,Entry> map=new Dictionary<IntPtr,Entry>();
        Entry active;
        // One dock per platform. Parking an app must not involve its parent
        // window, or the app would be destroyed together with this frame.
        readonly Dock[] docks=new Dock[AppBook.All];
        readonly Func<int> rightInset;
        internal Layout(Action queueLayout=null,Func<int> rightInset=null,Action<Dock.TipShape> drawTip=null,Action<int,int> headerColor=null,Action<int> unknown=null,Func<System.Windows.Media.Brush> filler=null){
            this.rightInset=rightInset;
            for(int i=0;i<docks.Length;i++)docks[i]=new Dock(queueLayout,rightInset,i==0?drawTip:null){HeaderColor=headerColor,Unknown=unknown,Filler=filler};
        }
        internal static int BodyWidth(int width,int left,Func<int> right){
            return Math.Max(0,width-left-(right==null?0:right()));
        }
        Dock DockFor(Target t){
            if(!t.NativeWindow)throw new InvalidOperationException("应用未配置原生窗口");
            return docks[t.Platform];
        }
        internal Dock Floating {get{
            foreach(var dock in docks)if(dock.Active)return dock;
            return docks[0]; // inactive sentinel for window messages
        }}
        public bool Has(IntPtr h){
            foreach(var dock in docks)if(dock.Live&&dock.Target.H==h)return true;
            Entry e;return map.TryGetValue(h,out e)&&e.t.Alive&&GetParent(h)==e.slot;
        }
        public IEnumerable<Target> Managed { get {
            var result=map.Values.Where(e=>e.t.Alive).Select(e=>e.t).ToList();
            foreach(var dock in docks)if(dock.Live)result.Add(dock.Target);
            result.AddRange(extras.Where(t=>t.Alive));
            return result;
        } }
        public IntPtr Current {get{return Floating.Active&&Floating.Live?Floating.Target.H:active==null?IntPtr.Zero:active.t.H;}}
        // Adopt only an exact managed window. An unrelated foreground window,
        // a transient popup or a staged corner must never cause a page switch.
        internal enum ReturnAction {Ignore,Select,Hide}
        internal static ReturnAction OnReturn(IntPtr parent,IntPtr current,IntPtr shown,IntPtr foreground){
            if(foreground==IntPtr.Zero||shown==IntPtr.Zero||current==shown)return ReturnAction.Ignore;
            if(foreground==shown)return ReturnAction.Select;
            return foreground==parent||foreground==current?ReturnAction.Hide:ReturnAction.Ignore;
        }
        internal Target Reconcile(IntPtr parent){
            var foreground=GetForegroundWindow();
            if(foreground==IntPtr.Zero||IsIconic(parent)||!IsWindowVisible(parent)||!IsWindowEnabled(parent))return null;
            var current=Current;
            foreach(var dock in docks){
                if(!dock.Reappeared)continue;
                if(GetForegroundWindow()!=foreground)return null;
                switch(OnReturn(parent,current,dock.Target.H,foreground)){
                    case ReturnAction.Select:return dock.Target;
                    case ReturnAction.Hide:dock.Park();break;
                }
            }
            return null;
        }
        internal Target Surfaced(){
            var fg=GetForegroundWindow();
            foreach(var dock in docks)
                if(dock.Live&&dock.Target.H==fg&&IsWindowVisible(fg)&&!IsIconic(fg))return dock.Target;
            return null;
        }
        internal bool Tuck(IntPtr parent,Target t){return Supported(t)&&DockFor(t).Tuck(parent,t);}
        internal void TuckAgain(Target t){DockFor(t).TuckAgain();}
        // Hide the docked apps and let the guard process close them. False
        // if it is not available, so that the caller restores them instead.
        internal bool Quit(Func<int,bool> stays){
            // The guard gives the windows of these apps back to the desktop.
            var keep=Managed.Where(t=>stays(t.Platform)).Select(t=>t.H).ToArray();
            if(!Guard.Quit(keep))return false;
            foreach(var dock in docks)if(dock.Live&&!keep.Contains(dock.Target.H))ShowWindowAsync(dock.Target.H,0);
            return true;
        }
        // Chromium can leave its Direct3D presentation window at a stale screen
        // offset even while both the app client and the input layer are aligned.
        // Only move a full-size, direct presentation child. Never resize its
        // buffers or touch the renderer/input HWNDs or other child windows.
        internal static bool AlignPresentation(IntPtr app,IntPtr layer){
            if(app==IntPtr.Zero||layer==IntPtr.Zero||GetParent(layer)!=app||
               (Style(layer)&child)==0)return false;
            Box viewport=Client(app),surface;
            if(viewport.W<100||viewport.H<100||!GetWindowRect(layer,out surface))return false;
            if(surface.L==viewport.L&&surface.T==viewport.T)return false;
            // Chromium can keep a larger backing surface (e.g. 1659x1280
            // behind a 1659x890 viewport). Preserve that allocation.
            if(surface.W<viewport.W-2||surface.H<viewport.H-2)return false;
            // Origin in the parent's client coordinates, no activation or z-order
            // change. Let the GPU thread handle the request without blocking WPF.
            return SetWindowPos(layer,IntPtr.Zero,0,0,0,0,0x4615);
        }
        static void CheckPresentation(Entry e){
            if(e==null||!e.t.Alive||GetParent(e.t.H)!=e.slot||!IsWindowVisible(e.t.H))return;
            IntPtr app=e.t.H,layer=IntPtr.Zero;
            for(int i=0;i<8;i++){
                layer=FindWindowEx(app,layer,"Intermediate D3D Window",null);
                if(layer==IntPtr.Zero)return;
                if(IsWindowVisible(layer))AlignPresentation(app,layer);
            }
        }
        public void CheckEmbedded(){
            if(active==null||!Has(active.t.H)||!IsWindowVisible(active.slot))return;
            IntPtr h=active.t.H;
            if(!IsWindowVisible(h)||IsIconic(h)||IsZoomed(h))return;
            var area=Client(active.slot);
            var body=Client(h);
            if(area.W<100||area.H<100||body.W<100||body.H<100)return;
            // A titlebar drag inside an embedded app may also move the frame
            // itself without changing our cached slot size.
            if((body.L!=area.L||body.T!=area.T)&&!Stuck(h)){
                Box outer;
                if(GetWindowRect(h,out outer))
                    SetWindowPos(h,IntPtr.Zero,outer.L-body.L,outer.T-body.T,0,0,0x4615);
            }
            CheckPresentation(active);
        }

        public void Resume(IntPtr parent,int x){
            if(active==null||!Has(active.t.H))return;
            var h=active.t.H;
            if((Style(h)&visible)==0 || IsIconic(h)||IsZoomed(h)){
                ShowWindow(h,9);active.w=-1;
                Size(active,parent,x,false);
            }
        }
        static IntPtr MakeSlot(IntPtr parent,IntPtr app){
            var ctx=GetWindowDpiAwarenessContext(app);
            int hosting=SetThreadDpiHostingBehavior(1);
            var old=SetThreadDpiAwarenessContext(ctx);
            try{
                var slot=CreateWindowEx(0,"STATIC","",child|0x6000000,0,0,1,1,parent,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
                if(slot==IntPtr.Zero)throw new InvalidOperationException("无法创建应用容器");
                if(!AreDpiAwarenessContextsEqual(ctx,GetWindowDpiAwarenessContext(slot))){
                    DestroyWindow(slot);throw new InvalidOperationException("窗口的 DPI 模式不兼容");
                }
                return slot;
            }finally{
                if(old!=IntPtr.Zero)SetThreadDpiAwarenessContext(old);
                if(hosting>=0)SetThreadDpiHostingBehavior(hosting);
            }
        }
        static void Cut(Entry e,int w,int h,int dpi){
            int cw=Buttons(e.t.Platform),ch=ButtonHeight(e.t.Platform);
            if(cw<=0)return;
            IntPtr full=CreateRectRgn(0,0,w,h);
            IntPtr buttons=CreateRectRgn(Math.Max(0,w-(int)Math.Ceiling(cw*dpi/96.0)),0,w,(int)Math.Ceiling(ch*dpi/96.0));
            CombineRgn(full,full,buttons,4);DeleteObject(buttons);
            if(SetWindowRgn(e.slot,full,false)==0)DeleteObject(full);
        }
        public static int Buttons(int app){return app==0?139:app==1?106:app==2?116:app==4?139:app==5?138:0;}
        public static int ButtonHeight(int app){return app==1?40:app==4?31:app==5?30:36;}
        // Position the app's client pixels at the origin of the clipping slot.
        // Some Chromium frames retain resize margins even without a caption.
        internal static Box OuterForClient(Box frame,Box content,int width,int height){
            int l=content.L-frame.L,t=content.T-frame.T,r=frame.R-content.R,b=frame.B-content.B;
            if(content.W<=0||content.H<=0||Math.Min(Math.Min(l,t),Math.Min(r,b))<0||
               Math.Max(Math.Max(l,t),Math.Max(r,b))>64)return new Box(0,0,width,height);
            return new Box(-l,-t,width+r,height+b);
        }
        static Box Desired(IntPtr app,int w,int h){
            Box frame;
            return GetWindowRect(app,out frame)?OuterForClient(frame,Client(app),w,h):new Box(0,0,w,h);
        }
        static void Fill(Entry e,int w,int h,bool first){
            IntPtr app=e.t.H;
            var bounds=first?new Box(0,0,w,h):Desired(app,w,h);
            if(!SetWindowPos(app,IntPtr.Zero,bounds.L,bounds.T,bounds.W,bounds.H,first?0x274u:0x214u))
                throw new InvalidOperationException("应用拒绝调整尺寸");
            // SWP_FRAMECHANGED and DPI changes can alter the non-client margins.
            var after=Desired(app,w,h);
            if((bounds.L!=after.L||bounds.T!=after.T||bounds.R!=after.R||bounds.B!=after.B)
                &&!SetWindowPos(app,IntPtr.Zero,after.L,after.T,after.W,after.H,0x214u))
                throw new InvalidOperationException("无法对齐应用内容区");
        }
        void Size(Entry e,IntPtr parent,int x,bool first){
            var client=Client(parent);int w=BodyWidth(client.W,x,rightInset),h=client.H,dpi=(int)GetDpiForWindow(parent);
            if(w<100||h<100)return;
            if(!first&&e.x==x&&e.w==w&&e.h==h&&e.dpi==dpi)return;
            if(!first&&Stuck(e.t.H)){late=true;return;}
            if(!SetWindowPos(e.slot,IntPtr.Zero,x,0,w,h,0x214))throw new InvalidOperationException("容器尺寸设置失败");
            Cut(e,w,h,dpi);
            Fill(e,w,h,first);
            e.x=x;e.w=w;e.h=h;e.dpi=dpi;late=false;
        }
        // A resize skipped because the guest was busy, to be repeated.
        bool late;
        internal bool Late {get{return Floating.Active?Floating.Late:late&&active!=null;}}
        public void Resize(IntPtr parent,int x){ if(Floating.Active){Floating.Align(x,false);return;}
            if(active!=null&&Has(active.t.H)&&!IsIconic(parent))Size(active,parent,x,false);
        }
        Entry Join(IntPtr parent,Target app,int x){
            var h=app.H;
            if(app.NativeWindow||(app.Pid!=me&&!Supported(app)))throw new InvalidOperationException("此应用使用独立窗口");
            if(!app.Alive||GetParent(h)!=IntPtr.Zero||(Style(h)&child)!=0)throw new InvalidOperationException("请重新选择应用主窗口");
            if(Stuck(h,700)||!IsWindowEnabled(h))throw new InvalidOperationException("应用忙或有弹窗，请先在应用内处理");
            var e=new Entry{t=app,before=Read(h),style=Style(h),ex=ExStyle(h),slot=MakeSlot(parent,h)};
            map[h]=e;
            try {
                // Check access before changing visibility.
                if(SetBits(h,-16,e.style)==0)throw new InvalidOperationException("权限不同，已切到独立窗口");
                e.touched=true;
                if(app.Pid!=me)e.quiet=Dock.SetInstant(h,true);
                if(IsIconic(h)||IsZoomed(h))ShowWindow(h,9);
                if(IsZoomed(h))ShowWindow(h,9);
                ShowWindow(h,0);
                Change(h,-20,(e.ex & ~0x40301)|0x80);
                Change(h,-16,(Style(h)&~(unchecked((int)0x80000000)|chrome|visible|0x21000000))|child|0x04000000);
                SetParent(h,e.slot);
                if(GetParent(h)!=e.slot)throw new InvalidOperationException("此应用未允许嵌入");

                Size(e,parent,x,true);
                return e;
            }catch{
                Release(e);throw;
            }
        }
        // Retain a just-covered child for a few compositor frames. Hiding it
        // in the same call as bringing a top-level client forward may expose
        // the host's empty content area before the next composition.
        Entry covered;
        int coverTicket;
        void ClearCovered(){
            coverTicket++;
            var previous=covered;covered=null;
            if(previous!=null&&previous!=active&&previous!=behind&&IsWindow(previous.slot)
                &&previous.t.Alive&&GetParent(previous.t.H)==previous.slot)
                ShowWindow(previous.slot,0);
        }
        async void Retire(Entry e){
            ClearCovered();
            if(e==null)return;
            covered=e;
            int ticket=coverTicket;
            await System.Threading.Tasks.Task.Delay(65);
            if(ticket!=coverTicket)return;
            if(Floating.Active)Floating.Uncover();
            ClearCovered();
        }
        Entry behind;
        // Its window is on the way in or out, or the program does not answer.
        internal bool Blocked(Target t){return t.NativeWindow&&docks[t.Platform].Moving||Stuck(t.H,SwitchProbeMs);}
        internal System.Threading.Tasks.Task Moved(Target t){return t.NativeWindow?docks[t.Platform].Moved():System.Threading.Tasks.Task.FromResult(0);}
        internal void LookAgain(int id){docks[id].LookAgain();}
        internal System.Threading.Tasks.Task<bool> CheckFirstPaint(Target t){return DockFor(t).CheckFirstPaint();}
        internal int Prime(IntPtr parent,Target t,int x){
            if(t==null||!t.Alive||t.H==Current||IsIconic(parent)||!IsWindowVisible(parent))return 0;
            if(t.NativeWindow){
                var dock=DockFor(t);
                return dock.Prime(parent,t,x,Floating.Active&&Floating.Live?Floating.Target.H:IntPtr.Zero)?8:0;
            }
            // Only expose a slot under a current top-level client. Embedded to
            // embedded switches already complete in a single paint.
            Entry e;
            if(!Floating.Active||!Floating.Live||!map.TryGetValue(t.H,out e)||GetParent(t.H)!=e.slot||
               IsWindowVisible(e.slot)||Stuck(t.H))return 0;
            Size(e,parent,x,false);
            if(!SetWindowPos(e.slot,IntPtr.Zero,0,0,0,0,0x253))return 0;
            behind=e;CheckPresentation(e);
            return 16;
        }
        internal void CancelPrime(){
            foreach(var dock in docks)dock.CancelPrime();
            var prior=behind;behind=null;
            if(prior!=null&&prior!=active&&IsWindow(prior.slot))ShowWindow(prior.slot,0);
        }

        // A busy guest is retryable. Never retire the current window on this path.
        public bool TrySwitch(IntPtr parent,Target app,int x,bool focus){
            if(!app.Alive)throw new InvalidOperationException("窗口已关闭");
            if(Stuck(app.H,SwitchProbeMs))return false;
            if(app.H==Current&&IsWindowVisible(app.H)&&!IsIconic(app.H)&&!IsZoomed(app.H)&&Has(app.H)){
                Resize(parent,x);
                if(focus){
                    if(Floating.Active)Floating.Raise();
                    else if(GetForegroundWindow()==parent)SetFocus(app.H);
                }
                return true;
            }
            if(app.NativeWindow){
                if(!Supported(app))throw new InvalidOperationException("未找到应用主窗口");
                var nextDock=DockFor(app);
                if(!nextDock.TryJoin(parent,app,x,focus))return false;
                foreach(var dock in docks)if(dock!=nextDock)dock.Park();

                var outgoing=active;active=null;Retire(outgoing);
                if(focus){
                    RecoverFocus(parent);
                    if(GetForegroundWindow()==parent)nextDock.Raise();
                }
                return true;
            }
            Entry next;
            if(!map.TryGetValue(app.H,out next)||!next.t.Alive)next=Join(parent,app,x);
            if(GetParent(app.H)!=next.slot)throw new InvalidOperationException("应用已脱离，请还原后重试");
            if(IsIconic(app.H)||IsZoomed(app.H)){
                ShowWindow(app.H,9);next.w=-1;
            }
            Size(next,parent,x,false);
            if((Style(app.H)&visible)==0)ShowWindow(app.H,8);
            // A slot must be visible and ready behind any outgoing top-level
            // window before it is uncovered. Do not park the old app first.
            var prev=active;
            if((active!=next&&behind!=next)||!IsWindowVisible(next.slot)){
                if(!SetWindowPos(next.slot,IntPtr.Zero,0,0,0,0,0x253))
                    throw new InvalidOperationException("无法切换到应用窗口");
            }
            active=next;ClearCovered();CheckPresentation(next);
            if(prev!=null&&prev!=next&&IsWindow(prev.slot))ShowWindow(prev.slot,0);
            foreach(var dock in docks)dock.Park();
            if(focus){RecoverFocus(parent);if(GetForegroundWindow()==parent)SetFocus(app.H);}
            return true;
        }
        // Foreground activation of another process completes asynchronously.
        // Windows can report the previous (now hidden) dock as foreground.
        // Only recover this exact case; leave other apps and dialogs alone.
        internal void RecoverFocus(IntPtr parent){
            var fg=GetForegroundWindow();
            if(fg==IntPtr.Zero||fg==parent||IsWindowVisible(fg)||IsIconic(parent)||!IsWindowVisible(parent))return;
            foreach(var old in docks){
                if(old.Active||old.Target==null||old.Target.H!=fg||!old.Live)continue;
                var target=Current;
                if(target==IntPtr.Zero||!IsWindowVisible(target)||!IsWindowEnabled(target)||
                    IsIconic(target)||Stuck(target,SwitchProbeMs)||GetForegroundWindow()!=fg)return;
                if(Floating.Active){
                    SetWindowPos(target,IntPtr.Zero,0,0,0,0,0x213);
                    if(GetForegroundWindow()==fg||GetForegroundWindow()==parent)SetForegroundWindow(target);
                }else if(GetForegroundWindow()==fg){
                    SetForegroundWindow(parent);
                    if(GetForegroundWindow()==parent)SetFocus(target);
                }
                return;
            }
        }
        public void Reap(){foreach(var dock in docks)if(dock.Target!=null&&!dock.Live)dock.Restore();
            foreach(var e in map.Values.Where(v=>!v.t.Alive).ToArray())Release(e);
        }
        bool Release(Entry e){
            if(e==covered)ClearCovered();
            IntPtr h=e.t.H;
            if(e.touched&&e.t.Alive){
                if(Stuck(h,700))return false;
                if(GetParent(h)==e.slot){
                    ShowWindow(h,0);
                    SetParent(h,IntPtr.Zero);
                    if(GetParent(h)==e.slot){ShowWindow(h,8);return false;}
                }
                if(GetParent(h)==IntPtr.Zero||GetParent(h)==GetDesktopWindow()){
                    int normal=e.style&~(visible|0x21000000);
                    SetBits(h,-16,normal);
                    SetBits(h,-20,e.ex);
                    SetWindowPos(h,IntPtr.Zero,0,0,0,0,0x237);
                    if(e.quiet){Dock.SetInstant(h,false);e.quiet=false;}
                    var p=e.before;if((e.style&visible)==0)p.show=0;
                    if(!SetWindowPlacement(h,ref p))return false;
                    if((e.style&visible)!=0&&!IsWindowVisible(h))ShowWindow(h,8);
                }
            }
            if(e.slot!=IntPtr.Zero&&IsWindow(e.slot))DestroyWindow(e.slot);
            if(e==active)active=null;
            map.Remove(h);return true;
        }
        // Let go of a window that its app has hidden, and leave it hidden.
        internal bool Discard(Target t){
            foreach(var dock in docks)if(dock.Target!=null&&t.H==dock.Target.H)return dock.Restore(true);
            return true;
        }
        public bool ReleaseOne(Target t){
            foreach(var dock in docks)if(dock.Target!=null&&t.H==dock.Target.H)return dock.Restore();
            Entry e;return !map.TryGetValue(t.H,out e)||Release(e);
        }
        public bool Restore(){
            CancelPrime();ClearCovered();
            Unstow(IntPtr.Zero);
            bool ok=extras.Count==0;foreach(var dock in docks)ok&=dock.Restore();
            foreach(var e in map.Values.OrderBy(e=>e==active?1:0).ToArray()){
                try{if(!Release(e))ok=false;}catch{ok=false;}
            }
            return ok;
        }
    }
}
}
