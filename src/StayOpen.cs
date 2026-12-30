using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;

namespace AIRail {
// Apps end together with the frame, unless the user says otherwise for one.
internal sealed partial class Rail {
    static string StayFile {
        get {
#if TEST
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"stay-open-test.txt");
#else
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"stay-open.txt");
#endif
        }
    }
    HashSet<string> staying=LoadStaying();
    static HashSet<string> LoadStaying(){
        var found=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try{
            if(File.Exists(StayFile)&&new FileInfo(StayFile).Length<=16384)
                foreach(string line in File.ReadAllLines(StayFile,Encoding.UTF8))if(line.Trim()!="")found.Add(line.Trim());
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return found;
    }
    bool StaysOpen(int id){return id>=0&&id<names.Length&&names[id]!=""&&staying.Contains(names[id]);}
    void SetStaysOpen(int id,bool stay){
        if(StaysOpen(id)==stay)return;
        var next=new HashSet<string>(staying,StringComparer.OrdinalIgnoreCase);
        if(stay)next.Add(names[id]);else next.Remove(names[id]);
        try{
            if(next.Count==0)File.Delete(StayFile);
            else{
                string tmp=StayFile+".tmp";
                File.WriteAllLines(tmp,next,new UTF8Encoding(false));
                Disk.Swap(tmp,StayFile);
            }
        }catch(IOException){Notice("没能保存，请检查程序目录是否可写");return;}
         catch(UnauthorizedAccessException){Notice("没能保存，请检查程序目录是否可写");return;}
        staying=next;
    }
    string QuitLabel(){
        var stay=order.Where(StaysOpen).ToArray();
        return stay.Length==0?"退出（同时关闭里面的应用）":stay.Length==order.Length?"退出（应用都保留）":"退出（保留"+string.Join("、",stay.Select(id=>names[id]))+"，关闭其他应用）";
    }

    // Many programs first show a start or sign-in window and then replace it.
    // Go on to the next window at once, not at the next regular look.
    readonly DateTime[] launchedAt=new DateTime[names.Length];
    bool JustLaunched(int id,int seconds=60){return DateTime.UtcNow-launchedAt[id]<TimeSpan.FromSeconds(seconds);}
    // A new window that Switch is waiting for. Adopt must not hide it.
    int settling=-1;
    async void FollowWindow(int id,Target old){
        int page=pageVersion,launch=launchVersion;
        var limit=DateTime.UtcNow.AddSeconds(JustLaunched(id)?10:1.2);
        try{
            while(DateTime.UtcNow<limit){
                await Task.Delay(150);
                var fresh=await Task.Run(()=>Native.List(false));
                if(closing||page!=pageVersion||launch!=launchVersion||selected>=0||waiting>=0||!order.Contains(id)||
                    !IsVisible||WindowState==WindowState.Minimized)return;
                var next=Best(fresh.Where(t=>t.Platform==id&&(old==null||t.H!=old.H)&&Native.Supported(t)),id);
                if(next==null)continue;
                if(old!=null&&old.Alive&&!layout.Discard(old))continue;
                available=fresh;chosen[id]=next;
                if(CanSelectAfterWait(next,true))Switch(id);
                return;
            }
        }catch(Exception e){Notice(e.Message);}
    }
#if TEST
    internal static bool CheckStaying(){
        File.Delete(StayFile);
        var w=new Rail(true);
        try{
            if(w.StaysOpen(0)||!w.QuitLabel().Contains("同时关闭"))return false;
            w.SetStaysOpen(5,true);w.SetStaysOpen(0,true);w.SetStaysOpen(0,false);
            if(!w.StaysOpen(5)||w.StaysOpen(0)||!w.QuitLabel().Contains("Obsidian")||!LoadStaying().SetEquals(new[]{"Obsidian"}))return false;
            w.SetStaysOpen(5,false);
            return !File.Exists(StayFile)&&!w.StaysOpen(5);
        }finally{w.Close();File.Delete(StayFile);}
    }
#endif
}
}
