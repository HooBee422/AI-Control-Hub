using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace AIRail {
internal static partial class Native {
    // A docked window is clipped, and hidden while another page is shown. If
    // this program is killed, nobody is left to undo that. Keep a short list
    // of the windows we hold, and let a second process put them back.
    internal static class Guard {
        static string file;
        static readonly Dictionary<IntPtr,string> held=new Dictionary<IntPtr,string>();
        // An unresponsive survivor of a previous session is owed a restore,
        // never a close request unless this session actually adopts it.
        const string RestoreOnly="restore ";
        static string Record(string line){
            return line.StartsWith(RestoreOnly,StringComparison.Ordinal)?line.Substring(RestoreOnly.Length):line;
        }
        internal static string Format(IntPtr h,uint pid,Placement p){
            return string.Join(" ",new long[]{h.ToInt64(),pid,p.flags,p.show,p.min.X,p.min.Y,p.max.X,p.max.Y,p.normal.L,p.normal.T,p.normal.R,p.normal.B});
        }
        internal static bool Parse(string line,out IntPtr h,out uint pid,out Placement p){
            h=IntPtr.Zero;pid=0;p=new Placement();
            var v=new List<long>();
            foreach(var s in line.Split(' ')){long n;if(!long.TryParse(s,out n))return false;v.Add(n);}
            if(v.Count!=12||v[1]<=0||v[1]>uint.MaxValue||v.Skip(2).Any(n=>n<int.MinValue||n>int.MaxValue))return false;
            h=new IntPtr(v[0]);pid=(uint)v[1];
            p.len=System.Runtime.InteropServices.Marshal.SizeOf(p);p.flags=(int)v[2];p.show=(int)v[3];
            p.min=new XY{X=(int)v[4],Y=(int)v[5]};p.max=new XY{X=(int)v[6],Y=(int)v[7]};
            p.normal=new Box((int)v[8],(int)v[9],(int)v[10],(int)v[11]);
            return true;
        }
        // Call before changing the window, so that no change goes unrecorded.
        internal static Placement Hold(Target t,Placement p){
            if(file==null)return p;
            string prior;
            if(held.TryGetValue(t.H,out prior)){
                IntPtr h;uint pid;Placement original;
                if(Parse(Record(prior),out h,out pid,out original)&&pid==t.Pid)p=original;
            }
            held[t.H]=Format(t.H,t.Pid,p);
            if(Save())return p;
            if(prior==null)held.Remove(t.H);else held[t.H]=prior;
            throw new InvalidOperationException("无法保存窗口恢复记录，请检查中控台目录是否可写");
        }
        internal static void Drop(IntPtr h){if(held.Remove(h))Save();}
        static bool Save(bool quit=false){
            if(file==null)return false;
            try{
                if(held.Count==0){File.Delete(file);return true;}
                // A portable install has no build directory. Publish the whole
                // list at once, retaining the last good copy on write failure.
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file)));
                string tmp=file+".tmp";
                File.WriteAllLines(tmp,new[]{(quit?"quit ":"host ")+me}.Concat(held.Values));
                Disk.Swap(tmp,file);
                return true;
            }catch(IOException){}catch(UnauthorizedAccessException){}
            return false;
        }
        // Undo everything Dock changes, without knowing which steps were done.
        static void PutBack(IntPtr h,Placement p){
            SetWindowRgn(h,IntPtr.Zero,true);
            int normal=0;DwmSetWindowAttribute(h,2,ref normal,4);
            Dock.SetInstant(h,false);
            SetWindowPlacement(h,ref p);
            if(!IsWindowVisible(h))ShowWindow(h,8);
            Dock.Popups(h,true);
            Dock.ShowTab(h);
        }
        // Returns lines for windows that did not respond in time.
        internal static List<string> Rescue(string path,int host,TimeSpan patience){
            return PutBackAll(Take(path,host==0?null:"host "+host),patience);
        }
        // Two guards and a new instance can race. Serialize the header check,
        // claim and per-process marks. Never wait for a guest under this lock.
        static List<string> Take(string path,string header,List<Leaving> closing=null,bool deferQuit=false){
            using(var gate=new Mutex(false,@"Local\AI.Sidebar.55e4468b.journal")){
                try{gate.WaitOne();}catch(AbandonedMutexException){}
                try{
                    if(!File.Exists(path))return new List<string>();
                    var lines=File.ReadAllLines(path);
                    string first=lines.FirstOrDefault()??"";
                    if(header!=null&&first!=header)return new List<string>();
                    if(deferQuit&&first.StartsWith("quit ",StringComparison.Ordinal))return null;
                    File.Delete(path);
                    var records=lines.Skip(1).ToList();
                    if(closing!=null)PrepareClose(records,closing);
                    return records;
                }catch(IOException){}catch(UnauthorizedAccessException){}
                finally{gate.ReleaseMutex();}
                return new List<string>();
            }
        }
        static List<string> PutBackAll(List<string> left,TimeSpan patience){
            var clock=Stopwatch.StartNew();
            while(true){
                left.RemoveAll(delegate(string line){
                    IntPtr h;uint pid;Placement p;
                    if(!Parse(Record(line),out h,out pid,out p)||!Same(h,pid))return true;
                    if(Stuck(h,300))return false;
                    PutBack(h,p);return true;
                });
                if(left.Count==0||clock.Elapsed>=patience)return left;
                System.Threading.Thread.Sleep(200);
            }
        }
        internal static void Open(string path){
            // Give a just-exited host's guard a chance to claim its quit list.
            // An abandoned quit list can only restore windows at next startup.
            var clock=Stopwatch.StartNew();
            List<string> pending;
            while((pending=Take(path,null,deferQuit:clock.ElapsedMilliseconds<1000))==null)Thread.Sleep(25);
            foreach(var line in PutBackAll(pending,TimeSpan.FromSeconds(1))){
                IntPtr h;uint pid;Placement p;
                if(Parse(Record(line),out h,out pid,out p))held[h]=RestoreOnly+Record(line);
            }
            file=path;if(held.Count>0)Save();
        }
        internal static bool Start(){
            try{
                using(var me=Process.GetCurrentProcess())
                using(var p=Process.Start(new ProcessStartInfo(me.MainModule.FileName,"--guard "+me.Id){UseShellExecute=false,
                    WorkingDirectory=Environment.GetFolderPath(Environment.SpecialFolder.Windows)})){}
                return true;
            }catch(Exception){return false; /* The next launch still repairs the windows. */ }
        }
        internal static int Watch(string pid,string path){
            int host;if(!int.TryParse(pid,out host)||host<=0)return 1;
            try{using(var p=Process.GetProcessById(host))p.WaitForExit();}catch(ArgumentException){}
            Rescue(path,host,TimeSpan.FromMinutes(10));
            // The user can have added programs since this process started.
            AppBook.Load();
            var apps=new List<Leaving>();
            Take(path,"quit "+host,apps);
            CloseAll(apps,TimeSpan.FromSeconds(5),TimeSpan.FromSeconds(3));
            return 0;
        }
        // The user ends the frame together with its apps. Called before the
        // frame closes. The first guard may be gone, so always start one.
        internal static bool Quit(IEnumerable<IntPtr> stay){
            if(file==null)return false;
            if(held.Count==0)return true;
            Keep(stay);
            if(!Save(true))return false;
            if(Start())return true;
            Save();return false;
        }
        // These windows are only put back when the frame ends.
        static void Keep(IEnumerable<IntPtr> stay){
            foreach(var h in stay)if(held.ContainsKey(h))held[h]=RestoreOnly+Record(held[h]);
        }
        // A new launch must not attach to an app that is being closed. Each
        // one is marked separately, so that one stuck app holds up nothing.
        const string Mark=@"Local\AI.Sidebar.55e4468b.closing.";
        internal static bool Closing(uint pid){
            System.Threading.Mutex m;
            try{
                if(!System.Threading.Mutex.TryOpenExisting(Mark+pid,out m))return false;
                m.Dispose();return true;
            }catch(UnauthorizedAccessException){return true;}
        }
        internal static bool AppClosing(int platform){
            bool found=false;
            foreach(var p in Process.GetProcesses())using(p)
                try{found|=new Target{App=p.ProcessName,Owner=platform<AppBook.First?null:AppBook.Owner(p.ProcessName,(uint)p.Id)}.Platform==platform&&Closing((uint)p.Id);}catch(InvalidOperationException){}
            return found;
        }
        sealed class Leaving {
            internal IntPtr H;internal uint Pid;internal Placement P;internal Process App;
            internal HashSet<IntPtr> Before;
            internal Stopwatch Clock;
            internal System.Threading.Mutex Mark;
            internal bool Asked,Gone;
        }
        static List<IntPtr> Showing(uint pid){
            var all=new List<IntPtr>();
            EnumWindows(delegate(IntPtr h,IntPtr d){
                uint id;GetWindowThreadProcessId(h,out id);
                Box r;int cloak;
                if(id==pid&&IsWindowVisible(h)&&GetWindowRect(h,out r)&&r.W>=100&&r.H>=60&&
                    !(DwmGetWindowAttribute(h,14,out cloak,4)==0&&cloak!=0))all.Add(h);
                return true;
            },IntPtr.Zero);
            return all;
        }
        static bool Ordinary(IntPtr h){return GetWindow(h,4)==IntPtr.Zero&&(ExStyle(h)&0x80)==0&&GetWindowText(h,new System.Text.StringBuilder(8),8)>0;}
        // Visible to the app, so that it can tell us whether it has closed,
        // but with nothing left to see. Move it back first: many apps save
        // their position when they close.
        static void Veil(Leaving a,bool first){
            if(first){var p=a.P;p.show=0;SetWindowPlacement(a.H,ref p);}
            var none=CreateRectRgn(0,0,0,0);
            if(SetWindowRgn(a.H,none,false)==0)DeleteObject(none);
            if(first){ShowWindow(a.H,8);Dock.ShowTab(a.H,false);}
        }
        static bool Veiled(IntPtr h){
            var r=CreateRectRgn(0,0,1,1);
            try{return GetWindowRgn(h,r)==1;}finally{DeleteObject(r);} // NULLREGION
        }
        // Ask politely, as the close button does. Several apps only retreat
        // to the notification area: once nothing of them is left on screen,
        // end the process. An app that still shows something is asking the
        // user a question, so it is given back instead.
        static void PrepareClose(List<string> lines,List<Leaving> apps){
            foreach(var line in lines){
                var a=new Leaving{Clock=Stopwatch.StartNew()};
                string row=Record(line);
                if(!Parse(row,out a.H,out a.Pid,out a.P)||!Same(a.H,a.Pid))continue;
                if(row==line){
                    Process candidate=null;
                    try{
                        // Holding the handle keeps the process id from being reused.
                        candidate=Process.GetProcessById((int)a.Pid);var keep=candidate.Handle;
                        int platform=new Target{App=candidate.ProcessName,Owner=AppBook.Owner(candidate.ProcessName,a.Pid)}.Platform;
                        if(platform>=0&&Same(a.H,a.Pid))a.App=candidate;
                    }catch(Exception){}
                    finally{if(a.App==null&&candidate!=null)candidate.Dispose();}
                }
                // The name exists as long as this handle does.
                a.Mark=new System.Threading.Mutex(false,Mark+a.Pid);
                apps.Add(a);
            }
        }
        static void ReleaseMark(Leaving a){
            a.Mark.Dispose();
            if(a.App!=null)a.App.Dispose();
        }
        static void CloseAll(List<Leaving> apps,TimeSpan patience,TimeSpan grace){
            var total=Stopwatch.StartNew();
            while(apps.Count>0&&total.Elapsed<TimeSpan.FromMinutes(10)){
                apps.RemoveAll(delegate(Leaving a){
                    if(!Leave(a,patience,grace))return false;
                    ReleaseMark(a);return true;
                });
                System.Threading.Thread.Sleep(60);
            }
            foreach(var a in apps)ReleaseMark(a);
        }
        // True once this app needs no more attention.
        static bool Leave(Leaving a,TimeSpan patience,TimeSpan grace){
            if(a.App!=null&&a.App.HasExited)return true;
            bool there=Same(a.H,a.Pid);
            if(there&&Stuck(a.H))return false;
            if(a.App==null){if(there)PutBack(a.H,a.P);return true;}
            if(!a.Asked){
                // A replacement window in the same process is not the window
                // that was attached. Do not send it the stale close request.
                if(!there||!Same(a.H,a.Pid))return true;
                if(!IsWindowEnabled(a.H)){PutBack(a.H,a.P);return true;}
                Veil(a,true);
                if(!Same(a.H,a.Pid))return true;
                a.Before=new HashSet<IntPtr>(Showing(a.Pid));
                foreach(var h in a.Before.Where(Ordinary).Concat(new[]{a.H}).Distinct())
                    if(Same(h,a.Pid))PostMessage(h,0x10,IntPtr.Zero,IntPtr.Zero);
                a.Asked=true;a.Clock.Restart();return false;
            }
            bool open=there&&IsWindowVisible(a.H);
            if(open&&!Veiled(a.H))Veil(a,false);
            // A floating accessory that was there before does not count.
            open|=Showing(a.Pid).Any(h=>h!=a.H&&(!a.Before.Contains(h)||Ordinary(h)));
            if(open==a.Gone){a.Gone=!open;a.Clock.Restart();return false;}
            if(open){
                if(a.Clock.Elapsed<patience)return false;
                if(there)PutBack(a.H,a.P);
                return true;
            }
            if(a.Clock.Elapsed<grace)return false;
            try{a.App.Kill();}catch(Exception){}
            return true;
        }
#if TEST
        internal static bool CheckPortable(IntPtr h){
            string dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"guard-"+Guid.NewGuid().ToString("N"));
            string path=Path.Combine(dir,"attached.txt");
            var target=new Target{H=h,Pid=me,App="Codex"};
            var before=Read(h);
            var marked=new List<Leaving>();
            try{
                Open(path);Hold(target,before);
                if(!File.Exists(path)||File.ReadAllLines(path).Length!=2)return false;
                // A failed second write must leave the first record usable.
                bool refused=false;
                using(var locked=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.None)){
                    try{Hold(new Target{H=(IntPtr)15,Pid=me},before);}catch(InvalidOperationException){refused=true;}
                }
                if(!refused||held.Count!=1||File.ReadAllLines(path)[1]!=Format(h,me,before))return false;
                Keep(new[]{h,(IntPtr)15});Keep(new[]{h});
                if(held.Count!=1||held[h]!=RestoreOnly+Format(h,me,before))return false;
                if(!Save(true)||Take(path,null,deferQuit:true)!=null||!File.Exists(path))return false;
                var lines=Take(path,"quit "+me,marked);
                if(lines.Count!=1||!lines[0].StartsWith(RestoreOnly)||marked.Count!=1||marked[0].App!=null||
                    !Closing(me)||Take(path,"quit "+me).Count!=0)return false;
                var adopted=Hold(target,new Placement());
                if(!adopted.normal.Equals(before.normal)||held[h]!=Format(h,me,before))return false;
                using(var proc=Process.GetCurrentProcess()){
                    var stale=new Leaving{H=IntPtr.Zero,Pid=me,App=proc};
                    return Leave(stale,TimeSpan.Zero,TimeSpan.Zero)&&!stale.Asked;
                }
            }finally{
                foreach(var a in marked)ReleaseMark(a);
                held.Clear();file=null;
                if(Directory.Exists(dir)){File.Delete(path);File.Delete(path+".tmp");Directory.Delete(dir);}
            }
        }
        internal static bool Check(IntPtr h,string path){
            var before=Read(h);
            Placement p;IntPtr id;uint pid;
            if(!Parse(Format(h,me,before),out id,out pid,out p)||id!=h||pid!=me||!p.normal.Equals(before.normal)||p.show!=before.show)return false;
            if(Parse("1 2 x",out id,out pid,out p)||Parse("",out id,out pid,out p))return false;
            try{
                file=path;Hold(new Target{H=h,Pid=me,App="Codex"},before);
                if(!File.Exists(path))return false;
                SetWindowRgn(h,CreateRectRgn(0,0,2,2),false);
                SetWindowPos(h,IntPtr.Zero,-6200,-6100,300,200,0x294);
                // A guard for another instance must leave this list alone.
                Rescue(path,1,TimeSpan.Zero);
                if(!File.Exists(path)||IsWindowVisible(h))return false;
                if(Rescue(path,(int)me,TimeSpan.Zero).Count!=0||File.Exists(path))return false;
                var r=CreateRectRgn(0,0,1,1);bool clear=GetWindowRgn(h,r)==0;DeleteObject(r);
                return clear&&IsWindowVisible(h)&&Read(h).normal.Equals(before.normal);
            }finally{Drop(h);file=null;held.Clear();}
        }
#endif
    }
}
}
