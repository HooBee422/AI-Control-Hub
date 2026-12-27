using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace AIRail {
internal static partial class Native {
    // A docked window is clipped, and hidden while another page is shown. If
    // this program is killed, nobody is left to undo that. Keep a short list
    // of the windows we hold, and let a second process put them back.
    internal static class Guard {
        static string file;
        static readonly Dictionary<IntPtr,string> held=new Dictionary<IntPtr,string>();
        static string Header(int pid){return (quit?"quit ":"host ")+pid;}
        static bool quit;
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
        internal static void Hold(Target t,Placement p){
            if(file==null||held.ContainsKey(t.H))return;
            held[t.H]=Format(t.H,t.Pid,p);Save();
        }
        internal static void Drop(IntPtr h){if(held.Remove(h))Save();}
        static void Save(){
            if(file==null)return;
            try{
                if(held.Count==0)File.Delete(file);
                else File.WriteAllLines(file,new[]{Header(Process.GetCurrentProcess().Id)}.Concat(held.Values));
            }catch(IOException){}catch(UnauthorizedAccessException){}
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
        // Claim the list. Any header matches when none is given.
        static List<string> Take(string path,string header){
            var left=new List<string>();
            try{
                if(!File.Exists(path))return left;
                if(header!=null&&File.ReadLines(path).FirstOrDefault()!=header)return left;
                // Renaming is atomic, so only one process does the work.
                string mine=path+"."+Process.GetCurrentProcess().Id;
                File.Move(path,mine);
                left=File.ReadAllLines(mine).Skip(1).ToList();
                File.Delete(mine);
            }catch(IOException){}catch(UnauthorizedAccessException){}
            return left;
        }
        static List<string> PutBackAll(List<string> left,TimeSpan patience){
            var clock=Stopwatch.StartNew();
            while(true){
                left.RemoveAll(delegate(string line){
                    IntPtr h;uint pid;Placement p;
                    if(!Parse(line,out h,out pid,out p)||!Same(h,pid))return true;
                    if(Stuck(h,300))return false;
                    PutBack(h,p);return true;
                });
                if(left.Count==0||clock.Elapsed>=patience)return left;
                System.Threading.Thread.Sleep(200);
            }
        }
        internal static void Open(string path){
            foreach(var line in Rescue(path,0,TimeSpan.FromSeconds(1))){
                IntPtr h;uint pid;Placement p;
                if(Parse(line,out h,out pid,out p))held[h]=line;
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
            CloseAll(Take(path,"quit "+host),TimeSpan.FromSeconds(5),TimeSpan.FromSeconds(3));
            return 0;
        }
        // The user ends the frame together with its apps. Called before the
        // frame closes. The first guard may be gone, so always start one.
        internal static bool Quit(){
            if(file==null)return false;
            if(held.Count==0)return true;
            quit=true;Save();
            try{if(File.ReadLines(file).FirstOrDefault()==Header(Process.GetCurrentProcess().Id)&&Start())return true;}
            catch(IOException){}catch(UnauthorizedAccessException){}
            quit=false;Save();return false;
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
                try{found|=new Target{App=p.ProcessName}.Platform==platform&&Closing((uint)p.Id);}catch(InvalidOperationException){}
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
        internal static void CloseAll(List<string> lines,TimeSpan patience,TimeSpan grace,Func<string,bool> known=null){
            if(lines.Count==0)return;
            if(known==null)known=n=>new Target{App=n}.Platform>=0;
            var apps=new List<Leaving>();
            foreach(var line in lines){
                var a=new Leaving{Clock=Stopwatch.StartNew()};
                if(!Parse(line,out a.H,out a.Pid,out a.P)||!Same(a.H,a.Pid))continue;
                try{
                    // Holding the handle keeps the process id from being reused.
                    a.App=Process.GetProcessById((int)a.Pid);var keep=a.App.Handle;
                    if(!known(a.App.ProcessName)||!Same(a.H,a.Pid))a.App=null;
                }catch(Exception){a.App=null;}
                // The name exists as long as this handle does.
                a.Mark=new System.Threading.Mutex(false,Mark+a.Pid);
                apps.Add(a);
            }
            var total=Stopwatch.StartNew();
            while(apps.Count>0&&total.Elapsed<TimeSpan.FromMinutes(10)){
                apps.RemoveAll(delegate(Leaving a){
                    if(!Leave(a,patience,grace))return false;
                    a.Mark.Dispose();return true;
                });
                System.Threading.Thread.Sleep(60);
            }
            foreach(var a in apps)a.Mark.Dispose();
        }
        // True once this app needs no more attention.
        static bool Leave(Leaving a,TimeSpan patience,TimeSpan grace){
            if(a.App!=null&&a.App.HasExited)return true;
            bool there=Same(a.H,a.Pid);
            if(there&&Stuck(a.H))return false;
            if(a.App==null){if(there)PutBack(a.H,a.P);return true;}
            if(!a.Asked){
                Veil(a,true);
                a.Before=new HashSet<IntPtr>(Showing(a.Pid));
                foreach(var h in a.Before.Where(Ordinary).Concat(new[]{a.H}).Distinct())PostMessage(h,0x10,IntPtr.Zero,IntPtr.Zero);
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
