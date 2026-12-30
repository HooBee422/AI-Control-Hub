using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Web.Script.Serialization;
using J=System.Collections.Generic.Dictionary<string,object>;

[assembly:System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly:System.Reflection.AssemblyTitle("AI中控台")]
[assembly:System.Reflection.AssemblyProduct("AI中控台")]
[assembly:System.Reflection.AssemblyVersion("0.8.35.0")]
namespace AIRail {
internal static class Program {
    [STAThread]
    static int Main(string[] args) {
        string held=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"build","attached.txt");
        if(args.Length==2&&args[0]=="--guard")return Native.Guard.Watch(args[1],held);
        try{
            // Precompile the methods used by the previous launch in the background.
            string work=Path.GetDirectoryName(held);
            Directory.CreateDirectory(work);
            System.Runtime.ProfileOptimization.SetProfileRoot(work);
            System.Runtime.ProfileOptimization.StartProfile("startup.jit");
        }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}catch(NotSupportedException){}
        Native.SetThreadDpiHostingBehavior(1);
        try{
#if TEST
            Check.Run();
#else
            bool first;
            using(var single=new Mutex(true,@"Local\AI.Sidebar.55e4468b",out first)){
                if(!first){
                    Native.AskToShow();
                    return 0;
                }
                AppBook.Load();
                Native.Guard.Open(held);
                var program=new Application();
                var shell=new Rail(false);
                try{program.Run(shell);}finally{shell.RestoreForExit();}
            }
#endif
            return 0;
        }catch(Exception e){
#if TEST
            File.AppendAllText("check.log",e.ToString(),Encoding.UTF8);
#else
            MessageBox.Show("AI中控台无法继续运行。\n"+e.Message,"AI中控台");
#endif
            return 1;
        }
    }
}
#if TEST
internal static class Check {
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr CreateWindowEx(int style,string cls,string caption,int flags,int x,int y,int w,int h,IntPtr parent,IntPtr menu,IntPtr instance,IntPtr param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    static void Log(string s){File.AppendAllText("check.log",s+Environment.NewLine,Encoding.UTF8);}
    static void Test(bool ok,string name){if(!ok)throw new Exception(name+" failed");Log("pass "+name);}
    static void Draw(int width,int height,string path,bool feed){
        var w=new Rail(true);var u=w.Example(width==56,feed);
        u.Measure(new Size(width,height));u.Arrange(new Rect(0,0,width,height));u.UpdateLayout();
        var bmp=new RenderTargetBitmap(width*2,height*2,192,192,PixelFormats.Pbgra32);bmp.Render(u);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
        using(var f=File.Create(path))png.Save(f);
        w.Close();
    }
    // Real, separate Win32 message queue. Never block a user's application
    // or show a test window. The worker deliberately ignores WM_NULL first.
    static void CheckSlowWindow(Native.Layout mgr,IntPtr parent,Target next){
        var guest=new Target{App="Codex",Pid=(uint)Process.GetCurrentProcess().Id};
        using(var ready=new ManualResetEvent(false))
        using(var resume=new ManualResetEvent(false))
        using(var stop=new ManualResetEvent(false)){
            var worker=new Thread(delegate(){
                guest.H=CreateWindowEx(0x80,"STATIC","Busy Test",0x00CF0000,-6000,-6000,640,490,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
                try{
                    ready.Set();
                    if(resume.WaitOne(5000))
                        while(!stop.WaitOne(1))System.Windows.Forms.Application.DoEvents();
                }finally{if(guest.H!=IntPtr.Zero)DestroyWindow(guest.H);}
            });
            worker.IsBackground=true;worker.Start();
            try{
                Test(ready.WaitOne(3000)&&guest.Alive,"independent Win32 test queue");
                var prior=mgr.Current;
                var clock=Stopwatch.StartNew();
                bool switched=mgr.TrySwitch(parent,guest,70,false);
                clock.Stop();
                Log("busy window UI probe ms "+clock.ElapsedMilliseconds);
                Test(!switched&&mgr.Current==prior&&clock.ElapsedMilliseconds<350,"busy window leaves current page in place without a long wait");
                Test(Native.Dock.CheckBusyJoin(parent,guest),"busy during alignment cannot show or activate a partial dock");
                var retry=Rail.RetryBusy(()=>!Native.Stuck(guest.H,700),()=>mgr.Current==prior);
                Test(mgr.TrySwitch(parent,next,70,false)&&mgr.Current==next.H&&next.H!=prior,"new selection succeeds while previous guest is blocked");
                resume.Set();
                Test(retry.Wait(2000)&&!retry.Result&&!Native.Stuck(guest.H,700),"recovered guest cannot displace a newer selection");
            }finally{resume.Set();stop.Set();worker.Join();}
        }
    }
    static void Simulate(){
        int right=0;
        var mgr=new Native.Layout(null,()=>right);
        var wins=new System.Collections.Generic.List<Target>();
        var parent=CreateWindowEx(0x80,"STATIC","Host Test",0x02CF0000,28,30,1280,790,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
        try{
            for(int i=0;i<6;i++){
                var h=CreateWindowEx(0x80,"STATIC","Sidebar Test",0x00CF0000,122+i*50,121,640,490,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
                Test(h!=IntPtr.Zero,"test window "+i);
                wins.Add(new Target{H=h,Pid=(uint)Process.GetCurrentProcess().Id,App="Test"});
            }
            // A different app can still be above the docked editor while
            // Windows has already activated the frame. Use hidden windows
            // to exercise the real z-order without changing desktop focus.
            var guest=wins[0].H;var cover=wins[1].H;
            Test(Rail.OwnsFocus(parent,parent,wins[0],wins[1])&&Rail.OwnsFocus(guest,parent,wins[0],wins[1])&&
                Rail.OwnsFocus(cover,parent,wins[0],wins[1])&&!Rail.OwnsFocus(wins[2].H,parent,wins[0],wins[1])&&
                !Rail.OwnsFocus(IntPtr.Zero,parent,wins[0],wins[1]),"delayed switch respects an unrelated foreground window");
            Test(Native.Layout.OnReturn(parent,guest,cover,cover)==Native.Layout.ReturnAction.Select,
                "reactivated managed window follows its actual page");
            Test(Native.Layout.OnReturn(parent,guest,cover,parent)==Native.Layout.ReturnAction.Hide&&
                Native.Layout.OnReturn(parent,guest,cover,guest)==Native.Layout.ReturnAction.Hide,
                "stale guest cannot cover a new page or the folder pane");
            Test(Native.Layout.OnReturn(parent,guest,cover,wins[2].H)==Native.Layout.ReturnAction.Ignore&&
                Native.Layout.OnReturn(parent,guest,guest,guest)==Native.Layout.ReturnAction.Ignore,
                "no change for unrelated or already selected windows");
            // Below the topmost helper windows of other programs.
            foreach(var each in new[]{guest,cover,parent})Native.SetWindowPos(each,new IntPtr(1),0,0,0,0,0x213);
            Test(Native.SetWindowPos(cover,parent,0,0,0,0,0x213)&&Native.SetWindowPos(guest,cover,0,0,0,0,0x213)
                &&Native.Dock.CanSwap(parent,cover)&&!Native.Dock.CanSwap(parent,guest),"never lower frame past an intervening window");
            Test(Native.SetWindowPos(guest,parent,0,0,0,0,0x213)&&Native.Dock.CanSwap(parent,guest)
                &&!Native.Dock.CanSwap(parent,cover),"allow adjacent frame and guest exchange");
            Test(!Native.Dock.CanSwap(parent,IntPtr.Zero),"ignore a missing guest during activation");
            Test(Native.Dock.CheckClipRecovery(guest),"restore the clip an app replaced, without fighting over it forever");
            Test(Native.Dock.CheckTipMask(guest),"Codex real window region hides controls, reveals tip and restores the cut");
            var frame=CreateWindowEx(0x08000080,"STATIC","Dock Test",0x00CF0000,-30000,-30000,1180,760,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
            try{
                foreach(var name in new[]{"Codex","Muse"}){
                    var h=CreateWindowEx(0x08000080,"STATIC","Dock Guest",0x00CF0000,-30000,-30000,640,490,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
                    try{
                        Native.Cloak(h,true);
                        Test(Native.Dock.CheckSwitchCycle(frame,h,name),name+" offscreen dock: park, stage, cancel, reselect, restore clip and both edges");
                        if(name=="Muse")Test(Native.Dock.CheckOwnButtons(frame),"the own window buttons and top border of an added program are cut out, the icon beside them stays");
                    }finally{DestroyWindow(h);}
                }
            }finally{DestroyWindow(frame);}
            var orphan=CreateWindowEx(0x80,"STATIC","Guard Test",0x00CF0000,-6000,-6000,640,490,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
            try{
                Test(Native.Guard.CheckPortable(orphan),"fresh recovery directory, locked file, quit handoff, restore-only survivors and stale handles");
                Test(Native.Guard.Check(orphan,"guard-test.txt"),"windows left by a killed frame are shown whole again, once, by the right guard");
            }finally{DestroyWindow(orphan);}
            var bits=wins.Select(w=>Native.Style(w.H)).ToArray();var init=wins.Select(w=>Native.Read(w.H).normal).ToArray();
            foreach(var t in wins){
                if(!mgr.TrySwitch(parent,t,70,false))throw new Exception("test guest busy");
                Test(Native.GetParent(Native.GetParent(t.H))==parent&&(Native.Style(t.H)&0x40cf0000)==0x40000000&&(Native.ExStyle(t.H)&0x40000)==0,"child without system chrome or taskbar");
            }
            Test(mgr.Current==wins.Last().H,"only requested child is selected");
            mgr.CancelPrime();
            Test(mgr.Current==wins.Last().H,"cancel keeps visible page");
            CheckSlowWindow(mgr,parent,wins[0]);
            var sw=Stopwatch.StartNew();
            for(int i=0;i<200;i++)if(!mgr.TrySwitch(parent,wins[i%wins.Count],70,false))throw new Exception("local switch failed");
            Log("200 local switches ms "+sw.ElapsedMilliseconds);
            var item=wins.Last();mgr.TrySwitch(parent,item,70,false);Native.Box a,b;
            Test(mgr.Current==item.H&&wins.Count(t=>(Native.Style(Native.GetParent(t.H))&0x10000000)!=0)==1,"one slot after 200 rapid switches");
            Native.GetWindowRect(item.H,out a);
            Native.SetWindowPos(parent,IntPtr.Zero,80,61,1280,790,0x214);
            Native.GetWindowRect(item.H,out b);
            Test(b.L-a.L==52&&b.T-a.T==31,"native drag with no manual sync");
            mgr.Resize(parent,226);
            Native.GetWindowRect(item.H,out b);
            Test(b.W==Native.Client(parent).W-226,"wide layout");
            right=270;mgr.Resize(parent,226);
            Test(Native.Client(item.H).W==Native.Client(parent).W-226-right,"embedded app reserves folder pane");
            right=55;mgr.Resize(parent,226);
            Test(Native.Client(item.H).W==Native.Client(parent).W-281,"collapsed folder pane gives back space");
            right=0;mgr.Resize(parent,226);
            // Simulate a perfectly aligned input HWND with an independent GPU
            // surface displaced by the measured offset on a 125% display.
            var app=wins.Last().H;
            var view=Native.Client(app);
            var layer=CreateWindowEx(0,"STATIC","GPU test",0x58000000,-95,-84,view.W,view.H,app,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
            try{
                Test(layer!=IntPtr.Zero&&Native.Client(layer).L==view.L-95&&Native.Client(layer).T==view.T-84,"reproduce clipped upper left");
                Test(Native.Layout.AlignPresentation(app,layer)&&Native.Client(layer).Equals(view),"realign presentation layer only");
                Test(!Native.Layout.AlignPresentation(app,layer),"no redraw for correct presentation layer");
                Native.SetWindowPos(layer,IntPtr.Zero,15,20,view.W,view.H,0x214);
                Test(Native.Layout.AlignPresentation(app,layer)&&Native.Client(layer).Equals(view),"correct positive offset");
                Native.SetWindowPos(layer,IntPtr.Zero,-95,-84,view.W,view.H+390,0x214);
                Test(Native.Layout.AlignPresentation(app,layer)&&Native.Client(layer).L==view.L&&Native.Client(layer).T==view.T&&Native.Client(layer).H==view.H+390,"preserve oversized presentation buffer");
                Native.SetWindowPos(layer,IntPtr.Zero,20,25,60,60,0x214);
                Test(!Native.Layout.AlignPresentation(app,layer)&&Native.Client(layer).L==view.L+20,"leave small child controls untouched");
                Test(!Native.Layout.AlignPresentation(parent,layer),"ignore nested unrelated child");
            }finally{if(layer!=IntPtr.Zero)DestroyWindow(layer);}

            Test(mgr.Restore(),"restore");
            for(int i=0;i<wins.Count;i++) Log("restored "+Native.GetParent(wins[i].H)+" "+Native.Read(wins[i].H).normal+" / "+init[i]+" style "+Native.Style(wins[i].H).ToString("X")+" / "+bits[i].ToString("X"));
            for(int i=0;i<wins.Count;i++)Test(Native.GetParent(wins[i].H)==IntPtr.Zero&&Native.Read(wins[i].H).normal.Equals(init[i])&&Native.Style(wins[i].H)==bits[i],"restore placement & styles "+i);
        }finally{mgr.Restore();foreach(var win in wins)DestroyWindow(win.H);DestroyWindow(parent);}
    }

    static void Pair(){
        var a=new Rail(true);var b=new Rail(true);var c=new Rail(true);
        var left=a.Example(false,true);var right=b.Example(true,true);var folders=c.FolderExample();
        var size=new Size(256,826);var small=new Size(56,826);
        left.Measure(size);left.Arrange(new Rect(size));left.UpdateLayout();
        right.Measure(small);right.Arrange(new Rect(small));right.UpdateLayout();
        var pane=new Size(216,826);
        folders.Measure(pane);folders.Arrange(new Rect(pane));folders.UpdateLayout();
        var v=new DrawingVisual();var bg=new SolidColorBrush(Color.FromRgb(228,233,239));
        using(var dc=v.RenderOpen()){
            dc.DrawRectangle(bg,null,new Rect(0,0,620,904));
            var font=new Typeface(new FontFamily("Microsoft YaHei UI"),FontStyles.Normal,FontWeights.Medium,FontStretches.Normal);
            dc.DrawText(new FormattedText("展开",System.Globalization.CultureInfo.CurrentCulture,FlowDirection.LeftToRight,font,13,Brushes.SlateGray,2),new Point(24,17));
            dc.DrawText(new FormattedText("收窄",System.Globalization.CultureInfo.CurrentCulture,FlowDirection.LeftToRight,font,13,Brushes.SlateGray,2),new Point(302,17));
            dc.DrawText(new FormattedText("右侧文件夹",System.Globalization.CultureInfo.CurrentCulture,FlowDirection.LeftToRight,font,13,Brushes.SlateGray,2),new Point(380,17));
            dc.DrawRectangle(new VisualBrush(left),null,new Rect(24,49,256,826));
            dc.DrawRectangle(new VisualBrush(right),null,new Rect(302,49,56,826));
            dc.DrawRectangle(new VisualBrush(folders),null,new Rect(380,49,216,826));
        }
        var bmp=new RenderTargetBitmap(1240,1808,192,192,PixelFormats.Pbgra32);bmp.Render(v);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bmp));
        using(var f=File.Create("preview.png"))encoder.Save(f);
        a.Close();b.Close();c.Close();
    }
    // Rasterize each size on its own pixel grid. One rounded white square
    // is cut by two straight black seams through the exact center.
    static bool InSquare(double x,double y,double side,double radius){
        if(x>side||y>side)return false;
        double dx=Math.Max(0,x-side+radius),dy=Math.Max(0,y-side+radius);
        return dx*dx+dy*dy<=radius*radius;
    }
    static byte[] IconFrame(int size){
        int center=size/2;
        int margin=size<=20?(size==16?2:3):(int)Math.Round(size*0.18);
        // Half the seam width. Subpixel coverage keeps a fine, centered
        // cross at shell sizes instead of rounding back to two solid pixels.
        double line=size<=48?0.75:size*0.022;
        int side=center-margin;
        double radius=side*0.34;
        const int grid=8,area=grid*grid;
        var pixels=new byte[size*size*4];
        for(int y=0;y<size;y++)for(int x=0;x<size;x++){
            int black=0,white=0;
            for(int j=0;j<grid;j++)for(int i=0;i<grid;i++){
                double ax=Math.Abs(x+(i+0.5)/grid-center);
                double ay=Math.Abs(y+(j+0.5)/grid-center);
                if(!InSquare(ax,ay,center,size*0.225))continue;
                if(ax>=line&&ay>=line&&InSquare(ax,ay,side,radius))white++;
                else black++;
            }
            int p=(y*size+x)*4,total=black+white;
            if(total==0)continue;
            byte ink=(byte)((white*255+total/2)/total);
            pixels[p]=pixels[p+1]=pixels[p+2]=ink;
            pixels[p+3]=(byte)((total*255+area/2)/area);
        }
        int sample=(int)((margin+center-line)/2);
        int cross=(sample*size+center)*4,quad=(sample*size+sample)*4;
        double width=0;
        for(int i=margin;i<size-margin;i++){
            int v=pixels[(sample*size+i)*4];
            if(v!=pixels[(i*size+sample)*4]||v!=pixels[(sample*size+size-1-i)*4])
                throw new InvalidOperationException("Uneven icon cross");
            width+=(255-v)/255.0;
        }
        Test(pixels[3]==0&&pixels[quad]==255&&pixels[quad+3]==255&&
             pixels[cross]<90&&pixels[cross+3]==255&&Math.Abs(width-line*2)<0.14&&
             width<2*Math.Max(1,Math.Round(size*0.029)),
             "centered thin cross "+size+" width "+width.ToString("0.##"));
        var bmp=BitmapSource.Create(size,size,96,96,PixelFormats.Bgra32,null,pixels,size*4);
        var encoder=new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using(var mem=new MemoryStream()){encoder.Save(mem);return mem.ToArray();}
    }
    static void MakeIcon(){
        var sizes=new[]{16,20,24,28,32,40,48,56,64,80,96,128,256};
        var frames=sizes.Select(IconFrame).ToArray();
        using(var w=new BinaryWriter(File.Create("app.ico"))){
            w.Write((ushort)0);w.Write((ushort)1);w.Write((ushort)frames.Length);
            int offset=6+16*frames.Length;
            for(int i=0;i<frames.Length;i++){
                byte size=(byte)(sizes[i]==256?0:sizes[i]);
                w.Write(new byte[]{size,size,0,0});w.Write((ushort)1);w.Write((ushort)32);
                w.Write(frames[i].Length);w.Write(offset);offset+=frames[i].Length;
            }
            foreach(var frame in frames)w.Write(frame);
        }
    }
    static async Task CheckSwitchTiming(){
        var none=CancellationToken.None;
        int probes=0;
        var gate=new TaskCompletionSource<bool>();
        var slow=Rail.RetryBusy(()=>gate.Task.Result,()=>false);
        Test(!slow.IsCompleted,"busy probe leaves dispatcher available");
        gate.SetResult(true);
        Test(!await slow,"late response cannot reclaim focus after switching away");
        Test(await Rail.RetryBusy(()=>true,()=>true),"responsive retry can finish selection");
        Test(!await Rail.RetryBusy(()=>false,()=>true),"busy timeout skips selection");
        var early=Rail.WaitForPage(1,delegate{probes++;return Task.FromResult(false);},none);
        await early;
        Test(probes==1,"first composed frame completes preparation without more probes");
        probes=0;
        var clock=Stopwatch.StartNew();
        await Rail.WaitForPage(15,delegate{probes++;return Task.FromResult(true);},none);
        Log("white page preparation ms "+clock.ElapsedMilliseconds+" samples "+probes);
        Test(probes>2&&clock.ElapsedMilliseconds<Rail.PaintLimit+250,"an empty page is waited for, but not for ever");
        Func<int,int,int[]> page=(ink,seed)=>Enumerable.Range(0,1000).Select(i=>i<ink?i*37+seed:0xFFFFFF).ToArray();
        Test(!Native.Dock.Painted(null,page(400,1),-1)&&Native.Dock.Painted(page(400,1),page(400,1),-1)&&!Native.Dock.Painted(page(400,1),page(400,2),-1)&&
            !Native.Dock.Painted(page(10,1),page(10,1),-1)&&!Native.Dock.Painted(page(60,1),page(60,1),610)&&Native.Dock.Painted(page(0,1),page(0,1),1000),
            "a page counts as painted once it is as full as before and stands still");
        var stuck=new TaskCompletionSource<bool>();
        var timeout=Rail.WaitForPage(1,()=>stuck.Task,none);
        Test(await Task.WhenAny(timeout,Task.Delay(700))==timeout,"a stalled pixel read cannot block a click");
        using(var cancel=new CancellationTokenSource()){
            probes=0;
            var old=Rail.WaitForPage(100,delegate{probes++;return stuck.Task;},cancel.Token);
            cancel.Cancel();await old;
            Test(probes==0,"a superseded page does not start sampling");
        }
        using(var cancel=new CancellationTokenSource()){
            var reading=new TaskCompletionSource<bool>();
            var old=Rail.WaitForPage(1,delegate{reading.TrySetResult(true);return stuck.Task;},cancel.Token);
            await Task.WhenAny(reading.Task,old);
            cancel.Cancel();await old;
            stuck.SetResult(false);
            Test(old.IsCompleted,"late frame is discarded after a page change");
        }
    }
    internal static void Run(){
        File.WriteAllText("check.log","",Encoding.UTF8);
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        Task.Run((Func<Task>)CheckSwitchTiming).GetAwaiter().GetResult();
        Test(Rail.CheckLaunchTracking(),"launch tracking rejects stale lookups and respects tray, minimize and foreground ownership");
        Test(Rail.CheckQuit(),"quit checks the current attached set and flags missing, failed and timed-out scans");
        Test(Native.Layout.CheckStow(),"second windows, dialogs and resurfaced docks leave and return with the frame");
        Test(Native.Layout.CheckRefusal(),"a shaped window is refused without showing or activating it");
        Test(Native.Layout.CheckActivePage(),"the page in view is hidden again if it resurfaces while the frame is away");
        Test(Native.Layout.CheckQuietTuck(),"a maximized window is taken over without showing or restoring it");
        Test(Rail.CheckStaying(),"choose per app whether it ends with the frame, saved and shown in the tray menu");
        Test(Covers.Check(),"remember where the buttons of a program are, or leave them alone if the user says so");
        Test(Native.Caption.Check(),"find the window buttons of any program by shape, in light and dark, at four scales");
        Test(AppBook.Check(),"added programs: list entries, own folder, packaged apps, names, limits, restart and banned shell");
        Test(Rail.CheckAddApps(),"add, remove and restore programs in the rail, with their tasks and saved order");
        Test(Rail.CheckTaskOrder(),"drag tasks to a place of their own, kept for the app's next conversation");
        Test(Native.Layout.CheckAdded(),"an added program docks with any resizable window, but not a fixed dialog or a menu bar");
        Test(Disk.Check(),"a settings file that is open elsewhere is saved a moment later");
        Test(Rail.CheckEditor(),"Claude Code conversations belong to VS Code: rows, dot, alert, count, off switch and folder titles");
        Test(Feed.CheckFolders(),"a conversation keeps the folder it was started in, also after a large jump or without it at the start");
        Test(Rail.CheckRows(),"row counts survive a restart, bad values fall back to one, menus offer 1 to 5");
        Test(Feed.CheckLatestRows(),"chosen number of rows per app plus running ones, past helper sessions, with names");
        string talk="0199aaaa-1111-7222-8333-444455556666";
        Func<int,string,string> rowLink=(feedId,id)=>new Activity(feedId,DateTime.Now){Id=id}.Link;
        Test(rowLink(0,talk)=="codex://threads/"+talk&&rowLink(4,talk)=="workbuddy://chat/"+talk&&rowLink(1,talk)==null&&rowLink(3,talk)==null&&
            rowLink(0,"")==null&&rowLink(0,"new?prompt=x")==null&&rowLink(4,talk+"?x=1")==null,"a row links to its own conversation, only with a plain id");
        Test(Feed.CheckLogTimes(),"order and age from log rows, long tasks block quitting, resumed chats once, open logs current, helpers left out");
        Test(Feed.CheckQuitScan(),"quit detects a running sixth session without a title and reports a locked record");
        Log("visible platforms: "+string.Join(",",Native.List(false).Select(t=>t.App)));
        Log("area: "+Native.Work(Native.GetForegroundWindow()));
        string[] ids={"ChatGPT","Antigravity","Claude","Muse.Root","WorkBuddy-app","Obsidian"};
        for(int i=0;i<ids.Length;i++){
            var t=new Target{App=ids[i]};var info=Rail.LaunchInfo(i);
            Test(t.NativeEditor==(i!=3),"native IME and clipboard routing "+ids[i]);
            Test(t.NativeWindow,"native dock routing "+ids[i]);
            Test(t.Platform==i&&File.Exists(info.FileName),"window mapping "+ids[i]+" "+info.Arguments);
        }
        var second=new Native.Box(-1440,0,0,850);
        var opened=Native.Inside(new Native.Box(-1651,-44,211,893),second);
        Test(opened.L>=second.L&&opened.T>=second.T&&opened.R<=second.R&&opened.B<=second.B&&opened.W>1300&&opened.H>780,"caption stays reachable when opened on a smaller second screen "+opened);
        var roomy=new Native.Box(29,46,1891,983);
        Test(Native.Inside(roomy,new Native.Box(0,0,1920,1030)).Equals(roomy),"window that already fits is not moved");
        var frame=new Native.Box(245,80,1886,970);
        var inset=new Native.Box(253,80,1878,962);
        var fitted=Native.Layout.OuterForClient(frame,inset,1641,890);
        Test(fitted.Equals(new Native.Box(-8,0,1649,898)),"compensate 8 px on both sides and bottom");
        Test(Native.Layout.OuterForClient(frame,frame,1641,890).Equals(new Native.Box(0,0,1641,890)),"zero inset unchanged");
        Test(Native.Layout.OuterForClient(new Native.Box(-900,0,0,700),new Native.Box(-894,0,-6,694),840,600).Equals(new Native.Box(-6,0,846,606)),"different DPI and negative coordinates");
        Test(Native.Layout.Buttons(4)>0 && Native.Layout.ButtonHeight(4)>0,"WorkBuddy caption clip");
        Test(Native.Layout.Buttons(3)==0,"WinUI bypasses child frame treatment");
        Test(Native.Layout.Buttons(1)==106&&Native.Layout.ButtonHeight(1)==40,"Antigravity keeps native caption cut");
        int start,end;
        foreach(int u in new[]{8,10,12,16}){
            var row=Enumerable.Repeat(248,22*u).ToArray();
            Test(!Native.Dock.TipSpan(row,19*u,u,out start,out end),"no caption exposure on empty toolbar "+u);
            for(int i=u;i<21*u;i++)row[i]=28;
            Test(Native.Dock.TipSpan(row,19*u,u,out start,out end)&&start<=u&&end>=21*u,"wide Codex tooltip "+u);
        }
        var darkRow=Enumerable.Repeat(33,224).ToArray();
        var shortcutRow=Enumerable.Repeat(246,234).ToArray();
        for(int i=14;i<221;i++)shortcutRow[i]=(i>=123&&i<=210)?84:27;
        Test(Native.Dock.TipSpan(shortcutRow,199,10,out start,out end)&&start<=14&&end>=224,"include label and shortcut in one Codex tooltip");
        var capsule=Native.Dock.TipShape.Detect(shortcutRow,new uint[234],199,10,45,1.25);
        Test(capsule!=null&&capsule.top==17&&capsule.bottom==54&&capsule.join==29&&capsule.from==10&&capsule.to==225&&capsule.chipR>capsule.chipL,
            "continuous Codex tooltip curve and keyboard shortcut at 125 percent");
        for(int i=229;i<234;i++)shortcutRow[i]=146;
        var obstructed=Native.Dock.TipShape.Detect(shortcutRow,new uint[234],199,10,45,1.25);
        Test(capsule.Same(obstructed),"ignore a desktop notification at the far right");
        for(int i=85;i<132;i++)darkRow[i]=244;
        Test(Native.Dock.TipSpan(darkRow,96,10,out start,out end)&&start==80&&end==137,"short tooltip on dark toolbar");
        Test(!Native.Dock.TipSpan(darkRow,189,10,out start,out end),"ignore contrast away from pointer");
        Test(Native.InputPosition.IsInputFrame("Microsoft.IME.UIManager.CandidateWindow.Host")&&Native.InputPosition.IsInputFrame("CiceroUIWndFrame")&&!Native.InputPosition.IsInputFrame("Chrome_WidgetWin_1"),"IME current and legacy candidate windows only");
        var primary=new Native.Box(0,0,1920,1030);
        var caret=new Native.Box(700,850,701,873);
        Test(Native.InputPosition.Anchor(primary,caret,65,96).Equals(new Native.Box(700,877,765,973)),"Pinyin below real caret");
        var lower=Native.InputPosition.Anchor(primary,new Native.Box(1880,976,1881,999),125,96);
        Test(lower.B<976&&lower.R<1920,"Pinyin avoids taskbar at bottom right");
        var leftMonitor=Native.InputPosition.Anchor(new Native.Box(-1920,0,0,1030),new Native.Box(-1200,80,-1199,100),65,96);
        Test(leftMonitor.L==-1200&&leftMonitor.T==104,"Pinyin on left monitor");
        var sequence=Rail.DecodeOrder(new string[0]);
        Test(sequence.SequenceEqual(new[]{0,1,2,4,3,5}),"WorkBuddy before Muse plus Obsidian");
        Rail.MoveApp(sequence,5,1);
        Test(sequence.SequenceEqual(new[]{0,5,1,2,4,3}),"move from bottom to top");
        Rail.WriteOrder("sort-test.txt",sequence);
        Test(Rail.DecodeOrder(File.ReadAllLines("sort-test.txt")).SequenceEqual(sequence),"saved order round trip");
        Rail.MoveApp(sequence,1,5);
        Test(sequence.SequenceEqual(new[]{0,1,2,4,3,5}),"move from top to bottom");
        Test(Rail.DecodeOrder(new[]{"Muse","Muse","missing","CODEX"}).SequenceEqual(new[]{3,0,1,2,4,5}),"recover missing or duplicate entries");
        Test(Native.Layout.Buttons(5)>0&&Native.Layout.ButtonHeight(5)>0,"Obsidian caption clip");
        Test(Rail.CheckWidth(),"rail width drag, limits, cancel, reload and fold");
        Test(Rail.CheckFolders(),"folder pane, deduplication, settings roundtrip and folding");
        var projectDir=Directory.GetParent(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\')).FullName;
        var link=new Uri(Rail.ProjectLink(projectDir));
        Test(link.Scheme=="codex"&&link.Host=="new"&&link.Query.StartsWith("?path=")&&
            Uri.UnescapeDataString(link.Query.Substring(6))==projectDir,"new project chat targets the exact local project folder");
        string nestedPath=@"G:\设计 资料\A&B #1+%&prompt=other";
        var nestedLink=new Uri(Rail.ProjectLink(nestedPath));
        Test(nestedLink.Query.IndexOf('&')<0&&nestedLink.Fragment==""&&
            Uri.UnescapeDataString(nestedLink.Query.Substring(6))==nestedPath,"spaces, Chinese and punctuation cannot introduce a prompt");
        Test(new[]{null,"",@"G:\",@"\\example\folder",@"..\other","https://example.org"}.All(path=>Rail.ProjectLink(path)==null),
            "new chats reject ambiguous, drive, remote and relative targets");
        bool folderChecks=true;
        Rail.CheckFolderRegressions(delegate(bool ok,string message){
            if(!ok){folderChecks=false;Log("FAIL "+message);}else Test(true,message);
        });
        if(!folderChecks)throw new Exception("Folder regression");
        Test(Rail.CheckReorder(true),"compact WPF drag, outside cancel, save and reload, active highlight");
        Test(Rail.CheckReorder(false),"wide WPF drag, outside cancel, save and reload, active highlight");
        Log("sessions with completion markers: "+string.Join(",",Feed.CheckSamples()));
        Test(Rail.FolderStart(@"G:\work").FileName==@"G:\work\"&&Rail.FolderStart(@"G:\").FileName==@"G:\",
            "opening a folder never resolves to a sibling program");
        Test(Feed.CheckRedaction(),"hide quoted and spoken passwords, full keys and grouped numbers, keep dates and sizes");
        Test(Feed.CheckProjectFacts(),"find the project folder and files changed during a conversation");
        Test(Feed.CheckChatReader(),"read visible conversation turns from the selected local log");
        Test(AiSummary.Check(),"bounded prompt, quoting and refusal of error text for the handoff summary");
        Test(ChatPrivacy.Check(),"mask sensitive values without flattening chat text");
        Test(Rail.CheckHandoff(),"chat actions, app routing, scope, editable preview and Markdown");
        Test(Feed.VerifyCompletions(),"ignore history and tool records, detect each reply once across startup and split UTF-8 rows");
        var oldWindow=new Target{H=(IntPtr)5,App="ChatGPT",Caption="before"};
        var liveWindow=new Target{H=(IntPtr)5,App="ChatGPT",Caption="now"};
        var secondWindow=new Target{H=(IntPtr)6,App="ChatGPT",Caption="now"};
        Test(Rail.WindowChoices(new[]{oldWindow},new[]{liveWindow,secondWindow}).SequenceEqual(new[]{liveWindow,secondWindow}),"window choice dedup by handle, retain second window");
        Test(Rail.CheckFeedRefresh(),"age label in place, toggle while loading, empty and failed states");
        Test(Rail.CheckUnread(),"no popup or launcher rebuild on refresh, unread survives collapse, clears per app, rearms");
        var prevDock=new Native.Box(490,89,1899,979);
        Test(Native.Dock.FollowBounds(new Native.Box(129,114,1858,1004),320,prevDock).Equals(new Native.Box(449,114,1858,1004)),"expanded rail synchronous move");
        Test(Native.Dock.FollowBounds(new Native.Box(-1250,-75,229,815),70,prevDock).Equals(new Native.Box(-1180,-75,229,815)),"compact rail and negative coordinates");
        Simulate();
        var js=new JavaScriptSerializer();var a=new Activity(0,DateTime.Now);
        Action<string> emit=s=>Feed.Event(a,js.Deserialize<J>(s.Replace('\'','"')));
        emit("{'type':'event_msg','payload':{'type':'task_started'}}");
        emit("{'type':'event_msg','payload':{'type':'item_completed','item':{'type':'UserMessage','content':[{'type':'text','text':'test prompt'}]}}}");
        Test(a.Title=="test prompt"&&a.Running,"Codex running");
        emit("{'type':'event_msg','payload':{'type':'task_complete','last_agent_message':'test result'}}");
        Test(a.Text=="test result"&&a.State=="已回复","Codex reply");
        emit("{'type':'event_msg','payload':{'type':'turn_aborted'}}");Test(a.State=="已中断","aborted");
        a=new Activity(1,DateTime.Now);
        emit("{'type':'USER_INPUT','source':'USER_EXPLICIT','content':'<USER_REQUEST>ag test</USER_REQUEST><ADDITIONAL_METADATA>nothing</ADDITIONAL_METADATA>'}");
        emit("{'type':'PLANNER_RESPONSE','status':'DONE','tool_calls':[{}],'content':'tool'}");
        Test(a.Title=="ag test"&&a.Running&&a.Text=="","Antigravity tool");
        emit("{'type':'PLANNER_RESPONSE','status':'DONE','content':'reply'}");Test(a.Text=="reply"&&!a.Running,"Antigravity reply");
        a=new Activity(2,DateTime.Now);
        emit("{'type':'user','message':{'content':'cc test'}}");
        emit("{'type':'assistant','message':{'stop_reason':'end_turn','content':[{'type':'text','text':'a result'}]}}");
        Test(a.Title=="cc test"&&a.Text=="a result"&&a.State=="已回复","Claude Code reply");
        emit("{'type':'user','entrypoint':'claude-vscode','message':{'content':'next'}}");
        Test(a.Running&&Feed.Working(new[]{a}).Length==0&&Feed.Working(new[]{a},true).Length==1,"a task in the editor holds up quitting only when the editor closes too");
        Test(a.Link==null,"a row without a plain id has no link");a.Id="0199aaaa-1111-7222-8333-444455556666";
        Test(a.Link=="vscode://anthropic.claude-code/open?session="+a.Id,"an editor conversation has its own link");
        emit("{'type':'user','isCompactSummary':true,'message':{'content':'This session is being continued'}}");
        emit("{'type':'user','timestamp':'2026-01-02T03:04:05Z','message':{'content':[{'type':'text','text':'<ide_opened_file>x</ide_opened_file>'},{'type':'text','text':'real one'}]}}");
        Test(a.Title=="real one"&&a.Time.ToUniversalTime()==new DateTime(2026,1,2,3,4,5,DateTimeKind.Utc),"the title is what the user typed, the age is that of the row");
        emit("{'type':'assistant','isApiErrorMessage':true,'message':{'stop_reason':'stop_sequence','content':[{'type':'text','text':'API Error'}]}}");
        Test(a.State=="异常"&&!a.Running,"an API error ends the turn");
        emit("{'type':'user','entrypoint':'claude-desktop','message':{'content':'next'}}");
        Test(Feed.Working(new[]{a,new Activity(0,DateTime.Now){State="进行中"},new Activity(4,DateTime.Now){State="已回复"}}).SequenceEqual(new[]{2,0}),"ask before quitting only for apps at work");
        a=new Activity(4,DateTime.Now);
        emit("{'type':'message','role':'user','content':[{'type':'input_text','text':'<system-reminder>ignore</system-reminder>'},{'type':'input_text','text':'<user_query>test WB</user_query>'}]}");
        Test(a.Title=="test WB"&&a.Running,"WorkBuddy prompt");
        emit("{'type':'message','role':'assistant','status':'completed','content':[{'type':'output_text','text':'reply WB'}]}");
        Test(a.Text=="reply WB"&&a.State=="已回复","WorkBuddy answer");
        emit("{'type':'message','role':'assistant','status':'completed','content':[{'type':'output_text','text':'验证码 123456'}]}");
        Test(a.Text=="敏感信息已隐藏","sensitive content hidden");
        a=Feed.MuseEvent(true,"outbox","{\"action\":\"sms_recent\",\"ok\":true,\"sms\":\"private\"}",DateTime.Now);
        Test(a.State=="已完成"&&!a.Text.Contains("private")&&!a.Title.Contains("private"),"Muse result metadata only");
        a=Feed.MuseEvent(false,"running","{\"action\":\"prompt\",\"agent\":\"codex\"}",DateTime.Now);
        Test(a.Running&&a.Title.Contains("Codex"),"Muse task in progress");
        a=Feed.MuseEvent(true,"outbox","{\"status\":\"cancelled\",\"data\":{\"ok\":true}}",DateTime.Now);
        Test(a.State=="已中断","Muse cancel overrides nested result");
        Draw(256,820,"wide.png",true);Draw(56,640,"small.png",true);Draw(256,660,"start.png",false);
        Log("render OK");
        MakeIcon();Pair();
        var live=new Rail(false){Opacity=0,ShowActivated=false,ShowInTaskbar=false};
        live.Show();live.UpdateLayout();
        var handle=new System.Windows.Interop.WindowInteropHelper(live).Handle;
        Native.Box r;Native.GetWindowRect(handle,out r);
        var desk=Native.Work(handle);
        Test(r.W>800&&r.H>480&&live.ResizeMode==ResizeMode.CanResize,"resizable host "+r);
        var old=Native.Client(handle);live.Left+=26;live.Width-=35;live.UpdateLayout();
        var now=Native.Client(handle);Test(now.L>old.L&&now.W<old.W,"drag and resize bounds "+now);
        live.Close();
        Log("closed");
        var feed=new Feed();var sw=Stopwatch.StartNew();
        foreach(var x in feed.Scan())Log("local app #"+x.App+" "+x.State+" title chars="+x.Title.Length+" text chars="+x.Text.Length+" link="+(x.Link!=null));
        Log("scan ms="+sw.ElapsedMilliseconds);sw.Restart();
        Test(feed.Scan(includeClaude:false).Select(x=>x.App).Distinct().OrderBy(i=>i).SequenceEqual(new[]{0,1,3,4}),
            "sidebar skips Claude while quit checks retain the full feed");
        Log("repeat ms="+sw.ElapsedMilliseconds);
        Log("DONE");
    }
}
#endif
}
