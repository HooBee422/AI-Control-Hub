using System;
using System.Linq;
using System.Runtime.InteropServices;

namespace AIRail {
internal static partial class Native {
    // Keep the native focus/IME thread of the Chromium apps and the WinUI root for Muse. Dock each live
    // client area without changing its parent, styles or input ownership.
    [ComImport,Guid("56FDF342-FD6D-11D0-958A-006097C9A090"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ITaskbarList {
        void HrInit();
        void AddTab(IntPtr hwnd);
        void DeleteTab(IntPtr hwnd);
        void ActivateTab(IntPtr hwnd);
        void SetActiveAlt(IntPtr hwnd);
    }
    [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr h,IntPtr r);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr p,IntPtr last,string cls,string title);
    [DllImport("user32.dll")] static extern short GetKeyState(int code);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(XY point);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window,int flags);
    internal sealed class Dock {
        // During activation Windows can raise the frame one composition
        // before Uncover runs. Mirror the live client under itself while
        // docked, without capturing or keeping a copy of any screen pixels.
        [StructLayout(LayoutKind.Sequential)] struct Thumb {
            public uint flags;
            public Box dst,src;
            public byte opacity;
            public int show,client;
        }
        [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr dst,IntPtr src,out IntPtr handle);
        [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr handle,ref Thumb props);
        [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr handle);
        IntPtr underHeader,underBody;
        void Drop(ref IntPtr thumb){
            if(thumb!=IntPtr.Zero){DwmUnregisterThumbnail(thumb);thumb=IntPtr.Zero;}
        }
        void RemoveBackdrop(){DropTip();Drop(ref underHeader);Drop(ref underBody);}
        void Mirror(ref IntPtr thumb,Box src){
            if(src.W<=0||src.H<=0){Drop(ref thumb);return;}
            if(thumb==IntPtr.Zero&&DwmRegisterThumbnail(host,Target.H,out thumb)!=0){thumb=IntPtr.Zero;return;}
            // Always counted from the outer window. Asking for the client area
            // only is ignored for these windows, and the picture then sat as
            // far to the right as their invisible border is wide.
            var from=new Box(src.L+trimLeft,src.T+trimTop,src.R+trimLeft,src.B+trimTop);
            var prop=new Thumb{flags=31,src=from,dst=new Box(src.L+left,src.T,src.R+left,src.B),opacity=255,client=0,show=1};
            if(DwmUpdateThumbnailProperties(thumb,ref prop)!=0)Drop(ref thumb);
        }
        void Backdrop(){
            if(!Active||hidden||!Live||!IsWindowVisible(Target.H)||last.H<=cutHeight)return;
            // Never repeat the application's own window controls.
            Mirror(ref underHeader,new Box(0,TopLine,last.W-cutWidth,cutHeight));
            Mirror(ref underBody,new Box(0,cutHeight,last.W,last.H));
        }
        // Reconstruct only the rounded padding under the cut-out. Drawing
        // a single continuous arc keeps its tangent smooth at the seam.
        // All letters and shortcuts are still rendered by the native client.
        internal sealed class TipShape {
            internal int width,from,to,top,bottom,join,chipL,chipR,chipTop,chipBottom;
            internal uint fill,chip;
            internal static int Inset(int height,double distance){
                double radius=height*0.5;
                double dy=Math.Max(0,radius-distance);
                return (int)Math.Round(radius-Math.Sqrt(Math.Max(0,radius*radius-dy*dy)));
            }
            internal static TipShape Detect(int[] light,uint[] colors,int cursor,int unit,int caption,double scale){
                int a,b;
                if(!TipSpan(light,cursor,unit,out a,out b))return null;
                var t=new TipShape{width=light.Length,top=(int)Math.Round(13.6*scale),
                    join=(int)Math.Round(23.2*scale),bottom=(int)Math.Round(43*scale)};
                int bg=BackgroundLevel(light);
                int darkest=a;
                for(int j=a;j<b;j++)
                    if(Math.Abs(light[j]-bg)>Math.Abs(light[darkest]-bg))darkest=j;
                int tone=light[darkest],threshold=Math.Abs(bg-tone)/2;
                while(a<b&&Math.Abs(bg-light[a])<threshold)a++;
                while(b>a&&Math.Abs(bg-light[b-1])<threshold)b--;
                if(b-a<unit||t.join>=caption)return null;
                int inset=Inset(t.bottom-t.top,t.bottom-caption-1.5);
                t.from=a-inset;t.to=b+inset;t.fill=colors[darkest];
                // A separately shaded keyboard shortcut is inside the same
                // pill. Infer its rounded top from the lower colour boundary.
                t.chipTop=(int)Math.Round(19.2*scale);
                t.chipBottom=t.top+t.bottom-t.chipTop;
                int best=0;
                for(int j=a+2;j<b-2;){
                    int first=j++;
                    if(Math.Abs(light[first]-tone)<25)continue;
                    while(j<b-2&&Math.Abs(light[j]-tone)>=25)j++;
                    if(j-first<2*unit||j-first<=best)continue;
                    best=j-first;
                    int pad=Inset(t.chipBottom-t.chipTop,t.chipBottom-caption-1.5);
                    t.chipL=first-pad;t.chipR=j+pad;t.chip=colors[first+best/2];
                }
                return t;
            }
            internal bool Same(TipShape t){
                return t!=null&&width==t.width&&from==t.from&&to==t.to&&top==t.top&&join==t.join&&
                    fill==t.fill&&chipL==t.chipL&&chipR==t.chipR&&chip==t.chip;
            }
        }
        TipShape currentTip;
        void DropTip(){
            if(currentTip==null)return;
            currentTip=null;if(drawTip!=null)drawTip(null);
        }
        // Change stacking only. Keep each window's native input thread and
        // normal (non-topmost) status.
        const uint StackOnly=0x213; // NOSIZE | NOMOVE | NOACTIVATE | NOOWNERZORDER
        const int NextWindow=2;
        static void Lift(IntPtr h){SetWindowPos(h,IntPtr.Zero,0,0,0,0,StackOnly);}
        const uint ForegroundEvent=3;
        delegate void ForegroundHandler(IntPtr hook,uint code,IntPtr window,int obj,int part,uint thread,uint time);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr dll,ForegroundHandler callback,uint pid,uint thread,uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
        readonly ForegroundHandler onForeground;
        readonly Action queueLayout;
        IntPtr foregroundHook;
        readonly Func<int> rightInset;
        readonly Action<TipShape> drawTip;
        // Hiding waits for the other process too. A busy guest gets a posted
        // request instead and disappears as soon as it responds again.
        const uint HideOnly=0x297,Posted=0x4000;
        bool hideLater;
        int hidePosted;
        // Let the posted hide drain before considering a visible HWND a new
        // activation. Otherwise every fast switch queues one more hide.
        bool HidePending {get{return Hiding||hideLater&&unchecked((uint)(Environment.TickCount-hidePosted))<450;}}
        // Another process hides its own window, and this waits until it has.
        // The next page already covers it, so let another thread do that.
        System.Threading.Tasks.Task hiding;
        bool Hiding {get{return hiding!=null&&!hiding.IsCompleted;}}
        // The same for showing it early, on press.
        System.Threading.Tasks.Task staging;
        bool Staging {get{return staging!=null&&!staging.IsCompleted;}}
        internal bool Moving {get{return Hiding||Staging;}}
        internal System.Threading.Tasks.Task Moved(){
            return System.Threading.Tasks.Task.WhenAll(new[]{hiding,staging}.Where(t=>t!=null));
        }
        Func<int[]> parting;
        void Remember(){parting=Camera();}
        void Conceal(bool aside=false){
            var look=parting;parting=null;
            var h=Target.H;
            if(!IsWindowVisible(h)||Hiding||Staging)return;
            if(aside&&Target.Pid!=me){
                hidePosted=Environment.TickCount;hideLater=true;
                hiding=System.Threading.Tasks.Task.Run(delegate{
                    // How full it looks, to know when it is painted next time.
                    if(look!=null){var px=look();if(px!=null)fullness=Fullness(px);}
                    SetWindowPos(h,IntPtr.Zero,0,0,0,0,HideOnly);
                });
                return;
            }
            if(Stuck(h,SwitchProbeMs)){
                hidePosted=Environment.TickCount;
                hideLater=SetWindowPos(h,IntPtr.Zero,0,0,0,0,HideOnly|Posted);
            }else{
                hideLater=false;
                SetWindowPos(h,IntPtr.Zero,0,0,0,0,HideOnly);
            }
        }
        // Windows hides the dialogs of a minimized app with it, and remembers
        // in each of them that it has to come back. False if one is busy.
        [DllImport("user32.dll")] static extern bool ShowOwnedPopups(IntPtr h,bool show);
        internal static bool Popups(IntPtr h,bool show){
            bool any=false,busy=false;
            EnumWindows(delegate(IntPtr w,IntPtr d){
                if(GetWindow(w,4)!=h||IsWindowVisible(w)==show)return true;
                any=true;busy=Stuck(w);return !busy;
            },IntPtr.Zero);
            if(busy)return false;
            if(any)ShowOwnedPopups(h,show);
            return true;
        }
        bool popupsDown;
        // The app hid its own window, as some do when they are closed.
        int absent;
        internal bool Retreated {get{return Active&&!hidden&&Live&&absent>=2;}}
        internal Dock(Action queueLayout,Func<int> rightInset=null,Action<TipShape> drawTip=null){
            this.queueLayout=queueLayout;this.rightInset=rightInset;this.drawTip=drawTip;onForeground=GuestActivated;
        }
        void WatchGuest(bool enable){
            if(!enable){
                if(foregroundHook!=IntPtr.Zero)UnhookWinEvent(foregroundHook);
                foregroundHook=IntPtr.Zero;
            }else if(foregroundHook==IntPtr.Zero&&Target.Pid!=0){
                // Out-of-context, on this dispatcher, only the selected app.
                foregroundHook=SetWinEventHook(ForegroundEvent,ForegroundEvent,IntPtr.Zero,onForeground,Target.Pid,0,0);
            }
        }
        void GuestActivated(IntPtr hook,uint code,IntPtr h,int obj,int part,uint thread,uint time){
            if(hook!=foregroundHook||Target==null||Target.H!=h||primed)return;
            // EVENT_SYSTEM_FOREGROUND can precede the actual z-order change.
            // Check again on the next layout frame, after activation settles.
            if(Active)FollowGuest();
            if(queueLayout!=null)queueLayout();
        }
        void FollowGuest(){
            if(working||!Active||hidden||!Live||IsIconic(host)||!IsWindowVisible(host)||!IsWindowEnabled(host))return;
            var h=Target.H;
            if(!IsWindowVisible(h)||IsIconic(h)||GetWindow(h,NextWindow)==host||GetForegroundWindow()!=h)return;
            working=true;
            try{SetWindowPos(host,h,0,0,0,0,StackOnly);}
            finally{working=false;}
        }
        internal Target Target;
        internal bool Active {get;private set;}
        internal bool Late {get;private set;}
        internal bool Live {get{return Target!=null&&Target.Alive;}}
        internal bool Reappeared {
            get{return !Active&&!primed&&!working&&!Staging&&!HidePending&&Live&&IsWindowVisible(Target.H)&&
                !IsIconic(Target.H)&&IsWindowEnabled(Target.H);}
        }
        Placement original;
        IntPtr host;
        Box last;
        int left,cutWidth,cutHeight,trimLeft,trimRight,trimTop,trimBottom;
        bool masked,taskHidden,working,hidden,frameChanged;
        ITaskbarList bar;
        int tries;
        uint maskDpi;
        bool transitionsDisabled;
        // DWMWA_TRANSITIONS_FORCEDISABLED is per window. Apply only for
        // the attached lifetime, not to Explorer or the desktop settings.
        internal static bool SetInstant(IntPtr h,bool instant){
            int value=instant?1:0;
            return DwmSetWindowAttribute(h,3,ref value,4)==0;
        }
        internal static void ShowTab(IntPtr h,bool show=true){
            try{
                var bar=(ITaskbarList)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("56FDF344-FD6D-11D0-958A-006097C9A090")));
                bar.HrInit();if(show)bar.AddTab(h);else bar.DeleteTab(h);
            }catch{}
        }
        void TaskButton(bool hide){
            if(!Live)return;
            try{
                if(bar==null){
                    bar=(ITaskbarList)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("56FDF344-FD6D-11D0-958A-006097C9A090")));
                    bar.HrInit();
                }
                if(hide)bar.DeleteTab(Target.H);
                else if(taskHidden)bar.AddTab(Target.H);
                taskHidden=hide;
            }catch{}
        }
        static bool Unmasked(IntPtr h){
            IntPtr r=CreateRectRgn(0,0,1,1);
            if(r==IntPtr.Zero)return false;
            try{return GetWindowRgn(h,r)==0;}finally{DeleteObject(r);}
        }
        static int Pad(int v){return v>=0&&v<=64?v:0;}
        // Programs drop the shape of their window for a moment while they are
        // being resized, each in its own way, and their buttons flash up. Hold
        // a small plate in the colour of the header in front until it is over.
        internal Func<System.Windows.Media.Brush> Filler;
        System.Windows.Interop.HwndSource plate;
        int plateTicket;
        bool plateUp;
        internal void Shield(){
            if(!Active||hidden||!Live||!masked||cutWidth<=0||cutHeight<=0||Filler==null||IsIconic(host)||!IsWindowVisible(host))return;
            var fg=GetForegroundWindow();if(fg!=host&&fg!=Target.H)return;
            var c=Client(host);int w=Layout.BodyWidth(c.W,left,rightInset);
            if(w<300||c.H<200)return;
            if(plate==null||plate.IsDisposed){
                plate=new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("",cutWidth,cutHeight){
                    WindowStyle=unchecked((int)0x80000000),ExtendedWindowStyle=0x08000080,ParentWindow=host});
                plate.RootVisual=new System.Windows.Controls.Border();
            }
            var fill=(System.Windows.Controls.Border)plate.RootVisual;fill.Background=Filler();
            int right=c.L+left+w;
            SetWindowPos(plate.Handle,IntPtr.Zero,right-cutWidth,c.T,cutWidth,cutHeight,0x250); // show at the top, no activation
            plateUp=true;Unshield(++plateTicket);
        }
        async void Unshield(int ticket){
            await System.Threading.Tasks.Task.Delay(330);
            if(ticket!=plateTicket)return;
            KeepClip();HidePlate();
        }
        void HidePlate(){
            if(!plateUp)return;
            plateUp=false;plateTicket++;
            if(plate!=null&&!plate.IsDisposed)SetWindowPos(plate.Handle,IntPtr.Zero,0,0,0,0,HideOnly);
        }
        void Measure(){
            var h=Target.H;Box frame;
            if(!GetWindowRect(h,out frame))throw new InvalidOperationException("窗口不可用");
            var body=Client(h);
            trimLeft=Pad(body.L-frame.L);trimRight=Pad(frame.R-body.R);
            trimTop=Pad(body.T-frame.T);trimBottom=Pad(frame.B-body.B);
            var ctrl=FindWindowEx(h,IntPtr.Zero,"ReunionWindowingCaptionControls",null);
            Box buttons;
            if(ctrl!=IntPtr.Zero&&GetWindowRect(ctrl,out buttons)&&buttons.W>0&&buttons.W<body.W/2&&buttons.H>0&&buttons.H<100){
                cutWidth=buttons.W;cutHeight=buttons.H;
            }else{
                double scale=GetDpiForWindow(h)/96.0;
                cutWidth=(int)Math.Ceiling((Target.Platform==3?139:Layout.Buttons(Target.Platform))*scale);
                cutHeight=(int)Math.Ceiling((Target.Platform==3?32:Layout.ButtonHeight(Target.Platform))*scale);
                if(Target.Platform>=AppBook.First){
                    own=Covers.Of(Target.App);
                    cutWidth=own==null?0:(int)Math.Ceiling(own.Width*scale);cutHeight=own==null?0:(int)Math.Ceiling(own.Height*scale);
                }
            }
        }
        // The buttons of an added program as cut out now, see Covers.
        Caption.Found own;
        IntPtr verified;
        int captionEpoch;
        internal Action<int,int> HeaderColor;
        // An added program whose own buttons were not recognized.
        internal Action<int> Unknown;
        async void FindButtons(){
            int epoch=++captionEpoch;
            if(Target.Platform>=AppBook.First)FollowColor(epoch);
            // Looking takes the program's time as well. Once per window.
            if(Target.Platform<AppBook.First||verified==Target.H)return;
            foreach(int ms in new[]{120,500,1200,2500,5000,10000}){
                await System.Threading.Tasks.Task.Delay(ms);
                if(epoch!=captionEpoch||!Active||!Live)return;
                if(hidden||working||!IsWindowVisible(Target.H))continue;
                try{if(await LookForButtons(()=>epoch==captionEpoch&&Active&&!hidden&&!working&&Live)){verified=Target==null?IntPtr.Zero:Target.H;return;}}
                catch(InvalidOperationException){maskDpi=0;}
            }
            // Nothing found although it has no ordinary title bar. Say what can
            // be done, instead of leaving the user with doubled buttons.
            if(epoch==captionEpoch&&Active&&!hidden&&Live&&trimTop<16&&Covers.Unseen(Target.App)&&Unknown!=null)Unknown(Target.Platform);
        }
        // The header does not keep its colour: a start screen is often dark and
        // the page after it light, and themes change. Keep reading the few
        // pixels beside the gap, as the screen shows them, while in front.
        async void FollowColor(int epoch){
            int before=-1;bool changing=false;long since=Environment.TickCount;
            while(true){
                await System.Threading.Tasks.Task.Delay(changing?80:unchecked(Environment.TickCount-since)<8000?250:500);
                if(epoch!=captionEpoch||!Active||!Live)return;
                changing=false;
                if(hidden||working||!masked||cutWidth<=0||cutHeight<=TopLine+4||IsIconic(host)||!IsWindowVisible(host)){before=-1;continue;}
                int w=Math.Max(8,(int)(14*maskDpi/96.0)),h=cutHeight-TopLine-1,x=last.R-cutWidth-w-1,y=last.T+TopLine+1;
                if(x<=last.L)continue;
                var guest=Target.H;string app=Target.App;int color=-1;
                try{
                    color=await System.Threading.Tasks.Task.Run(delegate{
                        // Not when a menu or another program is in front.
                        foreach(var p in new[]{new XY{X=x,Y=y},new XY{X=x+w-1,Y=y+h-1},new XY{X=x+w/2,Y=y+h/2}})
                            if(GetAncestor(WindowFromPoint(p),2)!=guest)return -1;
                        var px=new int[w*h];
                        return ReadScreen(x,y,w,h,px)?Caption.Single(px):-1;
                    });
                }catch(Exception){}
                if(epoch!=captionEpoch||!Active||!Live)return;
                if(color<0||last.R-cutWidth-w-1!=x||last.T+TopLine+1!=y){before=-1;continue;}
                // Twice the same, so that a fade is not followed step by step.
                if(color!=before){before=color;changing=true;continue;}
                Covers.Learn(app,null,color);
                if(HeaderColor!=null)HeaderColor(Target.Platform,color);
            }
        }
        async System.Threading.Tasks.Task<bool> LookForButtons(Func<bool> current){
            var h=Target.H;string app=Target.App;double scale=GetDpiForWindow(h)/96.0;
            int right=trimRight,top=trimTop,w=(int)(230*scale),rows=(int)(56*scale),color=-1;
            Caption.Found seen=null;
            await System.Threading.Tasks.Task.Run(delegate{
                if(Stuck(h))return;
                seen=Caption.Ask(h,scale);
                var px=Caption.Read(h,right,top,w,rows);if(px==null)return;
                // Buttons that are cut out already may be missing in the picture.
                if(seen==null)seen=Covers.Known(app)?Covers.Of(app):Caption.Detect(px,w,rows,scale);
                if(seen!=null)color=Caption.Beside(px,w,scale,seen);
            });
            if(seen==null||!current()||Target.H!=h)return false;
            Covers.Learn(app,seen,color);
            if(!Recut())return false;
            if(color>=0&&HeaderColor!=null)HeaderColor(Target.Platform,color);
            return color>=0;
        }
        // A window without a title bar of its own still gets the 1 px border of
        // Windows, inside its client area at the top. Added programs can be of
        // any kind, so never show their first row. The header colour is behind.
        int TopLine {get{return Target.Platform==3||Target.Platform>=AppBook.First?1:0;}}
        // Follow what is known about the buttons now.
        internal bool Recut(){
            if(!Active||hidden||working||!Live||last.W<=0||Target.Platform<AppBook.First)return false;
            var next=Covers.Of(Target.App);
            if(next==null?own==null:next.Near(own))return true;
            if(Stuck(Target.H,SwitchProbeMs))return false;
            working=true;
            try{Measure();Mask(last.W+trimLeft+trimRight,last.H+trimTop+trimBottom);}finally{working=false;}
            Backdrop();return true;
        }
        internal void LookAgain(){verified=IntPtr.Zero;if(Active&&Live){Recut();FindButtons();}}
        void Mask(int w,int h,int tipStart=0,int tipEnd=0,int padding=0){
            int firstRow=trimTop+TopLine;
            var body=CreateRectRgn(trimLeft,firstRow,w-trimRight,h-trimBottom);
            var buttons=CreateRectRgn(w-trimRight-cutWidth,0,w,trimTop+cutHeight);
            IntPtr tip=IntPtr.Zero;
            try{
                if(body==IntPtr.Zero||buttons==IntPtr.Zero||CombineRgn(body,body,buttons,4)==0)
                    throw new InvalidOperationException("无法对齐窗口按钮");
                // The Codex tooltip is painted into the same client as its
                // caption buttons. Retain the portion crossing the cut-out.
                if(tipEnd>tipStart&&Target.Platform==0){
                    tip=CreateRectRgn(trimLeft+tipStart,firstRow+padding,trimLeft+tipEnd,trimTop+cutHeight);
                    if(tip==IntPtr.Zero||CombineRgn(body,body,tip,2)==0)
                        throw new InvalidOperationException("无法显示工具提示");
                }else DropTip();
                var copy=CreateRectRgn(0,0,1,1);CombineRgn(copy,body,copy,5);
                if(SetWindowRgn(Target.H,body,true)==0){DeleteObject(copy);throw new InvalidOperationException("无法对齐窗口按钮");}
                ForgetClip();clip=copy;
                visibleStart=tipStart;visibleEnd=tipEnd;
                body=IntPtr.Zero;masked=true;maskDpi=GetDpiForWindow(Target.H);
            }finally{
                if(tip!=IntPtr.Zero)DeleteObject(tip);
                if(buttons!=IntPtr.Zero)DeleteObject(buttons);
                if(body!=IntPtr.Zero)DeleteObject(body);
            }
        }
        // Muse sets its own rounded window region while it starts up, and
        // Chromium can reset the region when its frame changes. Either
        // silently replaces ours and exposes its frame and buttons. Compare
        // with what we applied. Bounded, so two owners can never flicker.
        [DllImport("gdi32.dll")] static extern bool EqualRgn(IntPtr a,IntPtr b);
        const int MaxReclips=8;
        IntPtr clip;
        int reclips,clipEpoch;
        void ForgetClip(){if(clip!=IntPtr.Zero)DeleteObject(clip);clip=IntPtr.Zero;}
        bool ClipIntact(){
            if(clip==IntPtr.Zero)return true;
            var now=CreateRectRgn(0,0,1,1);
            if(now==IntPtr.Zero)return true;
            try{return GetWindowRgn(Target.H,now)!=0&&EqualRgn(now,clip);}finally{DeleteObject(now);}
        }
        void KeepClip(){
            if(working||!Active||hidden||primed||!masked||!Live||last.W<=0||reclips>=MaxReclips||
                ClipIntact()||Stuck(Target.H,SwitchProbeMs))return;
            reclips++;working=true;
            try{Mask(last.W+trimLeft+trimRight,last.H+trimTop+trimBottom);}
            catch(InvalidOperationException){maskDpi=0;}
            finally{working=false;}
        }
        // Do not leave the exposed frame until the next half-second tick.
        async void SettleClip(){
            int epoch=++clipEpoch;
            foreach(int ms in new[]{50,120,250}){
                await System.Threading.Tasks.Task.Delay(ms);
                if(epoch!=clipEpoch)return;
                KeepClip();
            }
        }
        // A parked native window can lose its swap chain. Let it start
        // presenting behind the opaque host before it becomes interactive.
        bool primed;
        [DllImport("user32.dll")]internal static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")]internal static extern int ReleaseDC(IntPtr hwnd,IntPtr dc);
        [DllImport("gdi32.dll")]static extern uint GetPixel(IntPtr dc,int x,int y);
        [DllImport("user32.dll")]static extern bool GetCursorPos(out XY point);
        [DllImport("gdi32.dll")]internal static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [StructLayout(LayoutKind.Sequential)]
        internal struct BitmapInfo {
            public int size,width,height;
            public ushort planes,bits;
            public int compression,imageBytes,xPixels,yPixels,used,important;
        }
        [DllImport("gdi32.dll")]internal static extern IntPtr CreateDIBSection(IntPtr dc,ref BitmapInfo info,uint usage,out IntPtr pixels,IntPtr section,uint offset);
        [DllImport("gdi32.dll")]internal static extern bool GdiFlush();
        [DllImport("gdi32.dll")]internal static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
        [DllImport("gdi32.dll")]internal static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")]static extern bool BitBlt(IntPtr dst,int x,int y,int w,int h,IntPtr src,int sx,int sy,uint op);
        int visibleStart,visibleEnd;
        System.Windows.Threading.DispatcherTimer hover;
        void WatchToolbar(bool enable){
            sampleEpoch++;
            if(!enable){if(hover!=null)hover.Stop();return;}
            if(Target.Platform!=0)return;
            if(hover==null){
                hover=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(45)};
                hover.Tick+=CheckToolbar;
            }
            hover.Start();
        }
        // Read a single horizontal line immediately below the caption, only
        // while pointing at the exposed toolbar. A contrasting band at
        // the pointer is the lower edge of the tooltip, in either theme.
        // The DC and its one-line bitmap never outlive this call.
        static bool ToolbarLine(int x,int y,int[] light,uint[] colors){
            if(!ReadScreen(x,y,light.Length,1,light))return false;
            for(int i=0;i<light.Length;i++){
                int c=light[i],r=(c>>16)&255,g=(c>>8)&255,b=c&255;
                colors[i]=(uint)(r|(g<<8)|(b<<16));
                light[i]=(r*3+g*6+b)/10;
            }
            return true;
        }
        static bool ReadScreen(int x,int y,int w,int h,int[] into){
            var screen=GetDC(IntPtr.Zero);
            if(screen==IntPtr.Zero)return false;
            IntPtr dc=IntPtr.Zero,row=IntPtr.Zero,prev=IntPtr.Zero;
            try{
                dc=CreateCompatibleDC(screen);
                var info=new BitmapInfo{size=Marshal.SizeOf(typeof(BitmapInfo)),width=w,height=-h,planes=1,bits=32};
                IntPtr pixels;row=CreateDIBSection(screen,ref info,0,out pixels,IntPtr.Zero,0);
                if(dc==IntPtr.Zero||row==IntPtr.Zero||pixels==IntPtr.Zero)return false;
                prev=SelectObject(dc,row);
                if(prev==IntPtr.Zero||!BitBlt(dc,0,0,w,h,screen,x,y,0xCC0020))return false;
                // One contiguous copy, rather than hundreds of GetPixel
                // calls per frame. DIB pixels are BGRX, not COLORREF.
                GdiFlush();Marshal.Copy(pixels,into,0,w*h);
                return true;
            }finally{
                if(prev!=IntPtr.Zero)SelectObject(dc,prev);
                if(row!=IntPtr.Zero)DeleteObject(row);
                if(dc!=IntPtr.Zero)DeleteDC(dc);
                ReleaseDC(IntPtr.Zero,screen);
            }
        }
        // The far right may be covered by a desktop notification. Sample
        // the plain toolbar on the left, outside the widest of the tools.
        static int BackgroundLevel(int[] line){
            int a=line[0],b=line[1],c=line[2];
            return a+b+c-Math.Min(a,Math.Min(b,c))-Math.Max(a,Math.Max(b,c));
        }
        internal static bool TipSpan(int[] line,int cursor,int unit,out int lo,out int hi){
            lo=hi=0;
            if(unit<1||line.Length<unit*4||cursor<0||cursor>=line.Length)return false;
            int bg=BackgroundLevel(line),best=0;
            for(int i=0;i<line.Length;){
                int start=i,tone=line[i++];
                if(Math.Abs(tone-bg)<65)continue;
                // A shortcut chip is lighter than the rest of a dark
                // tooltip (and vice versa), but still contrasts with the bar.
                while(i<line.Length&&(tone<bg?bg-line[i]:line[i]-bg)>=65)i++;
                if(i-start<unit*2||i-start<=best||cursor<start-unit||cursor>=i+unit)continue;
                best=i-start;lo=Math.Max(0,start-unit/2);hi=Math.Min(line.Length,i+unit/2);
            }
            return best!=0;
        }
#if TEST
        internal static bool CheckBusyJoin(IntPtr parent,Target guest){
            var dock=new Dock(null){host=parent,Target=guest};
            return !dock.TryJoin(parent,guest,70,false)&&dock.Late&&!dock.Active&&!IsWindowVisible(guest.H);
        }
        internal static bool CheckSwitchCycle(IntPtr parent,IntPtr h,string app){
            var guest=new Target{App=app,H=h,Pid=me};
            var dock=new Dock(null,()=>154){host=parent,Target=guest};
            try{
                if(!dock.TryJoin(parent,guest,96,false)||!dock.ClipIntact())return false;
                dock.Park();
                if(IsWindowVisible(h))return false;
                // The previous posted hide has already been delivered.
                dock.hideLater=true;dock.hidePosted=Environment.TickCount;
                if(!dock.Prime(parent,guest,96)||!dock.ClipIntact())return false;
                dock.CancelPrime();
                if(IsWindowVisible(h)||!dock.ClipIntact())return false;
                if(!dock.Prime(parent,guest,96)||!dock.TryJoin(parent,guest,96,false))return false;
                var area=Client(parent);var body=Client(h);
                return dock.Active&&IsWindowVisible(h)&&!dock.primed&&dock.ClipIntact()&&
                    body.L==area.L+96&&body.R==area.R-154&&body.T==area.T&&body.B==area.B;
            }finally{
                dock.clipEpoch++;dock.WatchGuest(false);dock.WatchToolbar(false);
                dock.Active=false;dock.RemoveBackdrop();dock.ForgetClip();
            }
        }
        // A real window of its own, off screen, with drawn buttons.
        internal static bool CheckOwnButtons(IntPtr parent){
            // Creating a form replaces where this thread's awaits continue.
            var context=System.Threading.SynchronizationContext.Current;
            int id=AppBook.Add(new Extra{Name="Painted",Exe="PaintedTest",Launch="x"},new string[0]);
            var form=new System.Windows.Forms.Form{FormBorderStyle=System.Windows.Forms.FormBorderStyle.None,ShowInTaskbar=false,
                StartPosition=System.Windows.Forms.FormStartPosition.Manual,Left=-20000,Top=-20000,Width=900,Height=600};
            form.Paint+=delegate(object sender,System.Windows.Forms.PaintEventArgs e){
                double s=GetDpiForWindow(form.Handle)/96.0;int w=(int)(230*s),h=(int)(56*s);
                var px=Caption.Sample(w,h,s,34,18,0xE6EBFB,0x303030);
                using(var bmp=new System.Drawing.Bitmap(w,h)){
                    for(int i=0;i<px.Length;i++)bmp.SetPixel(i%w,i/w,System.Drawing.Color.FromArgb(px[i]|unchecked((int)0xFF000000)));
                    e.Graphics.Clear(System.Drawing.Color.White);e.Graphics.DrawImage(bmp,form.ClientSize.Width-w,0,w,h);
                }
            };
            var dock=new Dock(null){host=parent,Target=new Target{App="PaintedTest",H=form.Handle,Pid=me}};
            int color=-1;dock.HeaderColor=(p,c)=>{if(p==id)color=c;};
            var region=CreateRectRgn(0,0,1,1);
            try{
                if(!dock.TryJoin(parent,dock.Target,96,false))return false;
                dock.captionEpoch++; // run the look below by hand
                form.Refresh();
                var frame=new System.Windows.Threading.DispatcherFrame();
                var look=dock.LookForButtons(()=>true);
                look.ContinueWith(delegate{frame.Continue=false;});
                System.Windows.Threading.Dispatcher.PushFrame(frame);
                if(!look.Result||color!=0xE6EBFB||GetWindowRgn(form.Handle,region)==0)return false;
                double z=GetDpiForWindow(form.Handle)/96.0;int right=dock.last.W;
                Func<double,double,bool> shown=(x,y)=>PtInRegion(region,right-(int)(x*z),(int)(y*z));
                // Minimize, maximize and close are gone, the icon beside them stays.
                return !PtInRegion(region,200,0)&&PtInRegion(region,200,1)&&!shown(18,16)&&!shown(52,16)&&!shown(86,16)&&shown(132,16)&&shown(18,45)&&dock.ClipIntact();
            }finally{
                dock.clipEpoch++;dock.captionEpoch++;dock.WatchGuest(false);dock.WatchToolbar(false);
                dock.Active=false;dock.RemoveBackdrop();dock.ForgetClip();DeleteObject(region);form.Dispose();
                System.Threading.SynchronizationContext.SetSynchronizationContext(context);
                System.IO.File.Delete(AppBook.FilePath);AppBook.Load();
            }
        }
        internal static bool CheckAway(IntPtr parent,IntPtr h){
            var guest=new Target{App="Claude",H=h,Pid=me};
            var dock=new Dock(null){host=parent,Target=guest};
            try{
                if(!dock.TryJoin(parent,guest,96,false))return false;
                dock.Away(true);
                if(!IsWindowVisible(h))return false; // the frame is still there
                dock.hidden=true;dock.Away(true);
                return dock.Active&&!IsWindowVisible(h);
            }finally{
                dock.clipEpoch++;dock.WatchGuest(false);dock.WatchToolbar(false);
                dock.Active=false;dock.RemoveBackdrop();dock.ForgetClip();
            }
        }
        [DllImport("gdi32.dll")] static extern bool PtInRegion(IntPtr r,int x,int y);
        internal static bool CheckClipRecovery(IntPtr h){
            var d=new Dock(null){Target=new Target{App="Muse",H=h,Pid=me},Active=true,cutWidth=174,cutHeight=40,
                trimLeft=9,trimRight=9,trimBottom=9,last=new Box(0,0,1013,890)};
            Action steal=()=>SetWindowRgn(h,CreateRectRgn(0,0,1031,899),false);
            try{
                d.Mask(1031,899);
                if(!d.ClipIntact())return false;
                d.KeepClip();if(d.reclips!=0)return false;
                steal();
                if(d.ClipIntact())return false;
                d.KeepClip();
                if(!d.ClipIntact()||d.reclips!=1)return false;
                for(int i=0;i<20;i++){steal();d.KeepClip();}
                return d.reclips==MaxReclips&&!d.ClipIntact();
            }finally{SetWindowRgn(h,IntPtr.Zero,false);d.ForgetClip();}
        }
        internal static bool CheckTipMask(IntPtr h){
            var d=new Dock(null){Target=new Target{App="Codex",H=h},cutWidth=174,cutHeight=45};
            IntPtr region=CreateRectRgn(0,0,1,1);
            try{
                d.Mask(1261,861);
                if(GetWindowRgn(h,region)==0||PtInRegion(region,1210,25)||!PtInRegion(region,1210,46))return false;
                d.Mask(1261,861,1087,1254);
                if(GetWindowRgn(h,region)==0||!PtInRegion(region,1087,22)||!PtInRegion(region,1253,31)||PtInRegion(region,1255,25))return false;
                d.Mask(1261,861,1087,1254,29);
                if(GetWindowRgn(h,region)==0||PtInRegion(region,1087,28)||!PtInRegion(region,1087,29)||
                    !PtInRegion(region,1253,44)||PtInRegion(region,1254,44)||!PtInRegion(region,1254,45))return false;
                d.Mask(1261,861);
                return GetWindowRgn(h,region)!=0&&!PtInRegion(region,1210,25)&&PtInRegion(region,1086,25);
            }finally{
                SetWindowRgn(h,IntPtr.Zero,false);
                DeleteObject(region);
            }
        }
#endif
        // The active area is a small strip above the three Codex tools.
        // Skip all screen reads outside it. Avoid a blocking GPU readback
        // on the dispatcher, and discard stale work on switch or resize.
        bool readingTip;
        int sampleEpoch;
        bool OnToolbar(XY p,int unit){
            return p.X>=last.R-cutWidth-unit*2&&p.X<last.R&&
                p.Y>=last.T+cutHeight&&p.Y<last.T+cutHeight+6*unit&&
                GetAncestor(WindowFromPoint(p),2)==Target.H;
        }
        async void CheckToolbar(object sender,EventArgs e){
            if(working||!Active||hidden||!masked||readingTip||!Live||IsIconic(host))return;
            int unit=Math.Max(1,(int)Math.Round(maskDpi/12.0));
            int width=Math.Min(last.W,cutWidth+unit*14);
            XY p=new XY();
            bool over=width>0&&GetCursorPos(out p)&&OnToolbar(p,unit);
            int ms=over||currentTip!=null?16:55;
            if(hover.Interval.TotalMilliseconds!=ms)hover.Interval=TimeSpan.FromMilliseconds(ms);
            TipShape tip=null;
            if(over&&GetAncestor(WindowFromPoint(new XY{X=p.X,Y=last.T+cutHeight+1}),2)==Target.H){
                int epoch=sampleEpoch,x=last.R-width,y=last.T+cutHeight+1;
                int cursor=p.X-x,caption=cutHeight;double scale=maskDpi/96.0;
                readingTip=true;
                try{
                    tip=await System.Threading.Tasks.Task.Run(delegate{
                        var line=new int[width];var colors=new uint[width];
                        return ToolbarLine(x,y,line,colors)?TipShape.Detect(line,colors,cursor,unit,caption,scale):null;
                    });
                }catch(Exception){return;}
                finally{readingTip=false;}
                if(epoch!=sampleEpoch||working||!Active||hidden||!Live||IsIconic(host)||last.R-width!=x||last.T+cutHeight+1!=y)return;
                XY now;
                if(!GetCursorPos(out now)||!OnToolbar(now,unit)||Math.Abs(now.X-p.X)>unit||Math.Abs(now.Y-p.Y)>unit)
                    tip=null;
            }
            if(tip==null?currentTip==null:tip.Same(currentTip))return;
            if(Stuck(Target.H,SwitchProbeMs))return;
            int lo=0,hi=0;
            if(tip!=null){
                lo=Math.Max(last.W-cutWidth,last.W-width+tip.from-3*unit);
                hi=Math.Min(last.W,last.W-width+tip.to+3*unit);
                if(hi<=lo){tip=null;lo=hi=0;}
            }
            working=true;
            try{
                if(currentTip==null||tip==null||lo!=visibleStart||hi!=visibleEnd||currentTip.join!=tip.join)
                    Mask(last.W+trimLeft+trimRight,last.H+trimTop+trimBottom,lo,hi,tip==null?0:tip.join);
                currentTip=tip;
                if(drawTip!=null)drawTip(tip);
            }catch(InvalidOperationException){maskDpi=0;}
            finally{working=false;}
        }
        // A window is visible well before its page is painted, and after a new
        // size it is laid out again. It is shown right behind the page in view
        // meanwhile, so look at its own picture until there is something in it
        // that no longer changes. Only a few pixels are compared, none kept.
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h,IntPtr dc,uint flags);
        int[] picture;
        // The share of its most common colour when it was last in view.
        volatile int fullness=-1;
        static int[] Picture(IntPtr h,int l,int t,int w,int rows){
            Box r;const int Step=12;
            if(w<Step*4||rows<Step*4||!GetWindowRect(h,out r)||r.W<l+w||r.H<t+rows||r.W>8000||r.H>8000)return null;
            IntPtr screen=GetDC(IntPtr.Zero),dc=IntPtr.Zero,map=IntPtr.Zero,prev=IntPtr.Zero,bits;
            if(screen==IntPtr.Zero)return null;
            try{
                dc=CreateCompatibleDC(screen);
                var info=new BitmapInfo{size=Marshal.SizeOf(typeof(BitmapInfo)),width=r.W,height=-r.H,planes=1,bits=32};
                map=CreateDIBSection(screen,ref info,0,out bits,IntPtr.Zero,0);
                if(dc==IntPtr.Zero||map==IntPtr.Zero)return null;
                prev=SelectObject(dc,map);
                if(!PrintWindow(h,dc,2))return null;
                GdiFlush();
                int nx=w/Step,ny=rows/Step;var px=new int[nx*ny];var line=new int[w];
                for(int y=0;y<ny;y++){
                    // Shifted from row to row, so that thin lines are met too.
                    Marshal.Copy(bits+((t+y*Step+y%5)*r.W+l)*4,line,0,w);
                    for(int x=0;x<nx;x++)px[y*nx+x]=line[x*Step+y*5%Step]&0xFFFFFF;
                }
                return px;
            }finally{
                if(prev!=IntPtr.Zero)SelectObject(dc,prev);
                if(map!=IntPtr.Zero)DeleteObject(map);
                if(dc!=IntPtr.Zero)DeleteDC(dc);
                ReleaseDC(IntPtr.Zero,screen);
            }
        }
        // In tenths of a percent.
        internal static int Fullness(int[] px){return px.GroupBy(c=>c).Max(g=>g.Count())*1000/px.Length;}
        internal static bool Painted(int[] before,int[] now,int usual){
            if(before==null||before.Length!=now.Length)return false;
            int one=Fullness(now),moved=0;
            // Nearly one colour is an empty page, unless it looked so before.
            if(usual<940&&one>=(usual<0?970:Math.Max(700,usual+60)))return false;
            for(int i=0;i<now.Length;i++)if(before[i]!=now[i])moved++;
            return moved*100<=now.Length*2;
        }
        Func<int[]> Camera(){
            var h=Target.H;int l=trimLeft,t=trimTop+cutHeight+TopLine,w=last.W,rows=last.H-cutHeight-TopLine;
            return ()=>Picture(h,l,t,w,rows);
        }
        // True as long as it is worth waiting.
        internal async System.Threading.Tasks.Task<bool> CheckFirstPaint(){
            if(!primed||!Live||last.W<=0)return false;
            var h=Target.H;var before=picture;
            var now=await System.Threading.Tasks.Task.Run(Camera());
            if(!primed||!Live||Target.H!=h||now==null)return false;
            picture=now;
            return !Painted(before,now,fullness);
        }
        internal bool Prime(IntPtr parent,Target t,int x,IntPtr front=default(IntPtr)){
            if(Active||!Live||working||Hiding||Target.H!=t.H||host!=parent||IsWindowVisible(t.H)||
               IsIconic(t.H)||IsZoomed(t.H)||Stuck(t.H,SwitchProbeMs)||!IsWindowEnabled(t.H))return false;
            // A hidden HWND has already consumed any previous posted hide.
            hideLater=false;primed=true;picture=null;
            try {
                hidden=false;
                if(!Align(x,!masked||maskDpi!=GetDpiForWindow(t.H)||!last.Equals(Client(t.H)))){
                    CancelPrime();return false;
                }
                // Between the page in view and the frame. Chromium stops painting
                // behind the opaque frame, but not behind a window with a shape,
                // which the page in view always has.
                var above=front!=IntPtr.Zero&&IsWindowVisible(front)&&!IsIconic(front)?front:parent;
                if(t.Pid!=me){
                    var h=t.H;
                    staging=System.Threading.Tasks.Task.Run(delegate{SetWindowPos(h,above,0,0,0,0,0x253);});
                    TaskButton(true);
                    return true;
                }
                if(!SetWindowPos(t.H,above,0,0,0,0,0x253)){CancelPrime();return false;}
                TaskButton(true);
                return true;
            }catch{CancelPrime();return false;}
        }
        internal void CancelPrime(){
            if(!primed)return;
            primed=false;
            if(Staging){Unstage(Target.H);return;}
            Unprime();
        }
        // Given up while the program was still showing it.
        async void Unstage(IntPtr h){
            try{await staging;}catch(Exception){}
            if(!primed&&!Active&&!Staging&&Live&&Target.H==h)Unprime();
        }
        void Unprime(){
            if(!Active&&Live&&IsWindowVisible(Target.H))
                Conceal();
        }
        internal bool TryJoin(IntPtr parent,Target t,int x,bool focus){
            if(!t.Alive||!t.NativeWindow||GetParent(t.H)!=IntPtr.Zero||!IsWindowEnabled(t.H))
                throw new InvalidOperationException("请先处理应用中的弹窗");
            if(Target!=null&&(!Live||Target.H!=t.H)&&!Restore())throw new InvalidOperationException("请先还原原窗口");
            if(!Live)Capture(parent,t);
            // Its last hide has not finished. It would arrive after the show.
            if(Hiding||Staging)return false;
            try{
                absent=0;
                if(IsIconic(t.H)||IsZoomed(t.H))ShowWindow(t.H,9);
                if(IsZoomed(t.H))ShowWindow(t.H,9);
                // Keep the same client and clip between visits. A forced resize
                // invalidates the window's backing store even if nothing moved.
                bool prepared=primed;
                bool resized=!masked||maskDpi!=GetDpiForWindow(t.H)||!last.Equals(Client(t.H))||(!prepared&&visibleEnd>visibleStart);
                // Leave the previous dock active until the new layout succeeds.
                if(!Align(x,resized,joining:true))return false;
                primed=false;Active=true;hidden=false;
                if(!IsWindowVisible(t.H)){
                    hideLater=false;
                    if(!SetWindowPos(t.H,IntPtr.Zero,0,0,0,0,0x253))
                        throw new InvalidOperationException("应用未能显示");
                }else Lift(t.H);
                WatchGuest(true);WatchToolbar(true);
                if(focus){
                    if(GetForegroundWindow()!=t.H)SetForegroundWindow(t.H);
                    if(GetForegroundWindow()==host)Uncover();else FollowGuest();
                }
                Backdrop();if(!prepared)TaskButton(true);
                KeepClip();SettleClip();FindButtons();
                tries=1;
                return true;
            }catch{Restore();throw;}
        }
        // Take over a window that opened while the frame is away, without
        // showing it. It then counts as attached, and Join can show it later.
        internal bool Tuck(IntPtr parent,Target t){
            if(Live)return Target.H==t.H;
            if(!t.Alive||!t.NativeWindow||GetParent(t.H)!=IntPtr.Zero||Stuck(t.H)||!IsWindowEnabled(t.H))return false;
            try{Capture(parent,t,true);}catch(InvalidOperationException){return false;}
            Conceal();TaskButton(true);
            return true;
        }
        // It can show itself again while it is still starting.
        internal void TuckAgain(){if(Live&&(!Active||hidden))Conceal();}
        // With the frame away its own dialogs must not stay behind either.
        // The page in view is handled by HostState.
        internal void Away(bool away){
            if(!Live)return;
            if(Active){
                // It can also show itself again after HostState has hidden it.
                if(away&&!HidePending)TuckAgain();
                return;
            }
            if(away){
                if(!HidePending)TuckAgain();
                if(!popupsDown)popupsDown=Popups(Target.H,false);
            }else if(popupsDown)popupsDown=!Popups(Target.H,true);
        }
        // Quiet: restoring a maximized window would show and activate it.
        // Join does that later, when the user opens the page.
        void Capture(IntPtr parent,Target t,bool quiet=false){
                // Writing the same style back only checks our access to it.
                if(SetBits(t.H,-16,Style(t.H))==0)throw new InvalidOperationException("它以管理员身份运行，中控台接不进来。请退出它，再从中控台打开");
                original=Read(t.H);
                // Chromium clips a maximized window itself. Judge the region
                // only after the window is back to its normal state.
                bool big=IsZoomed(t.H);
                if(big&&!quiet)ShowWindow(t.H,9);
                if(!(big&&quiet)&&!Unmasked(t.H)){
                    // Only undo our own change. Setting a placement activates
                    // the window, and a refused one is offered again and again.
                    if(big){var p=original;SetWindowPlacement(t.H,ref p);}
                    throw new InvalidOperationException("已有自定义窗口形状，使用原窗口");
                }
                try{original=Guard.Hold(t,original);}
                catch(InvalidOperationException){
                    // Unmaximizing for the shape check was the only change so far.
                    if(original.show==3&&t.Alive&&!Stuck(t.H,SwitchProbeMs))SetWindowPlacement(t.H,ref original);
                    throw;
                }
                Target=t;host=parent;
                transitionsDisabled=SetInstant(t.H,true);
                int enabled;
                if(DwmGetWindowAttribute(t.H,1,out enabled,4)==0&&enabled!=0){
                    int disabled=1;frameChanged=DwmSetWindowAttribute(t.H,2,ref disabled,4)==0;
                }
        }
        // Pure moves arrive inside the Windows sizing loop, which can starve
        // WPF timers. Use the committed client origin and keep the last size.
        internal static Box FollowBounds(Box content,int sidebar,Box previous){
            int x=content.L+sidebar;
            return new Box(x,content.T,x+previous.W,content.T+previous.H);
        }
        internal void Follow(){
            if(working||!Active||hidden||!Live||last.W<=0||IsIconic(host))return;
            var frame=Client(host);
            if(frame.W<=left||frame.H<=0)return;
            var next=FollowBounds(frame,left,last);
            if(next.L==last.L&&next.T==last.T)return;
            var h=Target.H;
            if(IsIconic(h)||!IsWindowVisible(h))return;
            if(Stuck(h)){Late=true;return;}
            working=true;
            try {
                // NOSIZE | NOZORDER | NOACTIVATE | NOOWNERZORDER | NOSENDCHANGING
                // Keep this synchronous. An async move can arrive a frame late.
                if(SetWindowPos(h,IntPtr.Zero,next.L-trimLeft,next.T-trimTop,0,0,0x615))
                    last=next;
            }finally{working=false;}
        }
        internal static bool CanSwap(IntPtr frame,IntPtr guest){
            return guest!=IntPtr.Zero&&GetWindow(frame,NextWindow)==guest;
        }
        bool OverHost(){
            int n=0;
            for(var w=GetWindow(Target.H,NextWindow);w!=IntPtr.Zero&&n++<2000;w=GetWindow(w,NextWindow))if(w==host)return true;
            return false;
        }
        // Whether the frame may stay where it is while a dialog of it comes up.
        internal bool Settled {get{return !working&&Active&&!hidden&&Live&&IsWindowVisible(Target.H)&&!IsIconic(Target.H)&&OverHost();}}
        // A dialog of the frame takes the frame along to the front, over the
        // docked window. The frame is disabled then, so Front does not help.
        internal void OverFrame(){
            if(working||!Active||hidden||!Live||IsIconic(host)||!IsWindowVisible(host))return;
            var h=Target.H;
            if(!IsWindowVisible(h)||IsIconic(h))return;
            Func<bool> done=OverHost;
            if(done()||Stuck(h,SwitchProbeMs))return;
            working=true;
            try{
                Lift(h);
                // Windows can refuse that. Exchange the two instead.
                if(done())return;
                if(!CanSwap(host,h))SetWindowPos(h,host,0,0,0,0,StackOnly);
                if(CanSwap(host,h))SetWindowPos(host,h,0,0,0,0,StackOnly);
            }finally{working=false;}
        }
        internal void Uncover(){Front(false);}
        internal void Raise(){
            if(Active&&Live&&GetForegroundWindow()==Target.H){FollowGuest();return;}
            Front(true);
        }
        void Front(bool focus){
            if(working||!Active||hidden||!Live||last.W<=0||IsIconic(host)||!IsWindowEnabled(host)||GetForegroundWindow()!=host)return;
            var h=Target.H;
            if(!IsWindowVisible(h)||!IsWindowEnabled(h)||IsIconic(h))return;
            var p=new XY{X=last.L+last.W/2,Y=last.T+last.H/2};
            var top=GetAncestor(WindowFromPoint(p),2);
            focus=focus&&(GetKeyState(1)&0x8000)==0;
            if(top!=host&&(!focus||(!Target.NativeEditor&&top==h)))return;
            if(Stuck(h,SwitchProbeMs)||GetForegroundWindow()!=host)return;
            working=true;
            try{
                if(top==host){
                    Lift(h);
                    // Never lower the frame past an intervening window.
                    if(GetForegroundWindow()!=host)return;
                    if(GetAncestor(WindowFromPoint(p),2)==host){
                        if(!CanSwap(host,h))SetWindowPos(h,host,0,0,0,0,StackOnly);
                        if(CanSwap(host,h)&&GetForegroundWindow()==host)
                            SetWindowPos(host,h,0,0,0,0,StackOnly);
                    }
                }
            }finally{working=false;}
            if(focus&&(Target.NativeEditor||GetAncestor(WindowFromPoint(p),2)!=h)&&GetForegroundWindow()==host)
                SetForegroundWindow(h);
        }

        internal bool Align(int x,bool force,bool joining=false){
            if((!joining&&((!Active&&!primed)||hidden))||!Live||working||IsIconic(host))return false;
            working=true;
            try{
                var c=Client(host);int w=Layout.BodyWidth(c.W,x,rightInset),h=c.H;
                if(w<300||h<200)return false;
                int l=c.L+x,top=c.T;
                if(!force&&last.L==l&&last.T==top&&last.W==w&&last.H==h){left=x;Late=false;return true;}
                if(Stuck(Target.H,SwitchProbeMs)){Late=true;return false;}
                left=x;
                Late=false;
                bool resize=force||last.W!=w||last.H!=h;
                if(resize){sampleEpoch++;if(!joining&&last.W>0)Shield();Measure();}
                if(!SetWindowPos(Target.H,IntPtr.Zero,l-trimLeft,top-trimTop,w+trimLeft+trimRight,h+trimTop+trimBottom,resize?0x214u:0x615u))
                    throw new InvalidOperationException("应用窗口暂时不能移动");
                if(resize){
                    Measure();
                    Box rect;GetWindowRect(Target.H,out rect);
                    // NOSENDCHANGING: do not let the app apply its minimum size.
                    if(rect.L!=l-trimLeft||rect.T!=top-trimTop||rect.W!=w+trimLeft+trimRight||rect.H!=h+trimTop+trimBottom)
                        SetWindowPos(Target.H,IntPtr.Zero,l-trimLeft,top-trimTop,w+trimLeft+trimRight,h+trimTop+trimBottom,0x614);
                    Mask(w+trimLeft+trimRight,h+trimTop+trimBottom);
                }
                last=new Box(l,top,l+w,top+h);if(resize&&underBody!=IntPtr.Zero)Backdrop();
                if(resize){reclips=0;SettleClip();}
                return true;
            }finally{working=false;}
        }
        internal void Park(){
            // A notification or a project link can show the parked HWND again.
            // Keep the PID-scoped foreground event until we release the window.
            if(!Active&&!Reappeared)return;
            WatchToolbar(false);RemoveBackdrop();HidePlate();Active=false;captionEpoch++;
            absent=0;
            if(!Live)return;
            if(!IsIconic(host)&&masked&&last.W>0)Remember();
            Conceal(true);
            if(popupsDown)popupsDown=!Popups(Target.H,true);
        }
        internal void HostState(){
            if(!Active||!Live||working)return;
            if(IsIconic(host)){
                if(!hidden){RemoveBackdrop();HidePlate();hidden=true;Conceal();}
                if(!popupsDown)popupsDown=Popups(Target.H,false);
            }else{
                // Still busy: stay hidden, the next tick tries again.
                if(hidden){
                    if(!Align(left,true,joining:true))return;
                    if(!IsWindowVisible(Target.H))hideLater=false;
                    if(!SetWindowPos(Target.H,IntPtr.Zero,0,0,0,0,0x253))return;
                    hidden=false;absent=0;TaskButton(true);Backdrop();
                }
                if(popupsDown)popupsDown=!Popups(Target.H,true);
            }
        }
        internal void Tick(){
            if(!Live||!Active||working)return;
            HostState();if(hidden)return;
            KeepClip();
            IntPtr h=Target.H;var fg=GetForegroundWindow();
            if(tries>0){TaskButton(true);tries--;}
            // Not ours to undo, unless our own late request has hidden it.
            if(!IsWindowVisible(h)&&!hideLater){absent++;return;}
            absent=0;
            if(hideLater&&!HidePending&&IsWindowVisible(h)&&!Stuck(h,SwitchProbeMs))hideLater=false;
            if(fg!=host&&fg!=h)return;
            if(!IsWindowVisible(h)||IsIconic(h)||IsZoomed(h)){
                if(Stuck(h,SwitchProbeMs))return;
                hideLater=false;ShowWindow(h,9);Align(left,true);TaskButton(true);
            }
            if(fg==host)Raise();
            if(fg==h)FollowGuest();
            if((GetKeyState(1)&0x8000)==0){
                var b=Client(h);
                if(Math.Abs(b.L-last.L)+Math.Abs(b.T-last.T)+Math.Abs(b.W-last.W)+Math.Abs(b.H-last.H)>2)
                    Align(left,true);
            }
        }
        internal bool Restore(bool leaveHidden=false){
            if(working||Live&&Moving)return false;
            if(Live){
                if(Stuck(Target.H,700))return false;
                var h=Target.H;
                if(masked&&SetWindowRgn(h,IntPtr.Zero,true)==0)return false;
                masked=false;
                if(frameChanged){int normal=0;DwmSetWindowAttribute(h,2,ref normal,4);frameChanged=false;}
                var p=original;if(leaveHidden)p.show=0;
                if(!SetWindowPlacement(h,ref p))return false;
                if(!leaveHidden){
                    if(!IsWindowVisible(h))ShowWindow(h,8);
                    if(popupsDown)Popups(h,true);
                    TaskButton(false);
                }
                if(transitionsDisabled)SetInstant(h,false);
            }
            if(Target!=null)Guard.Drop(Target.H);
            ForgetClip();clipEpoch++;captionEpoch++;reclips=0;Late=false;
            WatchToolbar(false);WatchGuest(false);RemoveBackdrop();HidePlate();Target=null;fullness=-1;primed=false;transitionsDisabled=false;maskDpi=0;frameChanged=false;Active=false;taskHidden=false;masked=false;hidden=false;popupsDown=false;hideLater=false;absent=0;tries=0;last=new Box();
            return true;
        }
    }
}
}
