using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace AIRail {
// Small settings files are often open for a moment in an editor, an indexer or
// a virus scanner. Replacing one fails while it is, so try again shortly.
internal static class Disk {
    internal static void Swap(string from,string to){
        for(int left=5;;left--){
            try{
                if(File.Exists(to))File.Replace(from,to,null);else File.Move(from,to);
                return;
            }catch(IOException){
                if(left==0||!File.Exists(from))throw;
                System.Threading.Thread.Sleep(30);
            }
        }
    }
#if TEST
    internal static bool Check(){
        string dir=AppDomain.CurrentDomain.BaseDirectory,to=Path.Combine(dir,"swap-test.txt"),from=to+".tmp";
        try{
            File.WriteAllText(from,"1");Swap(from,to);File.WriteAllText(from,"2");
            var held=new FileStream(to,FileMode.Open,FileAccess.Read,FileShare.Read);
            var free=Task.Run(async()=>{await Task.Delay(70);held.Dispose();});
            Swap(from,to);free.Wait();
            return File.ReadAllText(to)=="2"&&!File.Exists(from);
        }finally{File.Delete(to);File.Delete(from);}
    }
#endif
}
// Claude Code runs inside VS Code. Its conversations are listed once VS Code
// stands in the rail, under Claude's own name, and belong to that page.
internal sealed partial class Rail {
    const int Claude=2;
    static int EditorId(){return AppBook.ByName("Code");}
    // The page that a record belongs to, or -1.
    static int Host(int feed){return feed==Claude?EditorId():feed;}
    bool EditorTasks {get{int id=EditorId();return id>=0&&order.Contains(id)&&taskRows[Claude]>0;}}
    void AddEditorChoice(ItemsControl menu,int id){
        if(id!=EditorId())return;
        var item=new MenuItem{Header="在近期任务里显示 Claude Code",IsCheckable=true,IsChecked=taskRows[Claude]>0};
        item.Click+=delegate{SetRows(Claude,item.IsChecked?1:0);};menu.Items.Add(item);
    }
    // The title of an editor window names its folder between dashes.
    internal static bool ShowsFolder(string caption,string folder){
        string name=Path.GetFileName((folder??"").TrimEnd('\\','/'));
        // The name itself can contain such a dash.
        return name!=""&&new[]{" - "," ("," ["}.Any(end=>(" - "+caption+" - ").IndexOf(" - "+name+end,StringComparison.OrdinalIgnoreCase)>=0);
    }
    // A conversation can only be opened in a window that has its folder open.
    // Anywhere else the link would start an empty one.
    async void OpenEditorTask(Activity task){
        int id=EditorId();if(id<0)return;
        string link=task.Link,folder=task.Folder,failed="未能打开这个对话，请在 "+names[id]+" 里查找";
        var docked=Find(id);
        if(docked==null){Switch(id);Notice(names[id]+" 打开后，再点一次这个对话",12);return;}
        if(link==null||Path.GetFileName(folder.TrimEnd('\\','/'))==""){Switch(id);return;} // also a whole drive
        if(ShowsFolder(Native.TitleOf(docked.H),folder)){OpenLink(id,link,"",failed);return;}
        if(!CanSelectAfterWait(docked))return;
        CancelPage();int ticket=pageVersion;
        Func<Target> look=()=>Native.List(false).FirstOrDefault(t=>t.Platform==id&&ShowsFolder(t.Caption,folder));
        var other=await Task.Run(look);
        if(closing||ticket!=pageVersion)return;
        if(other!=null)Native.Standalone(other);
        else{
            var e=AppBook.At(id);
            string file=e==null?"":Path.Combine(e.Folder,e.Exe+".exe");
            if(!await Task.Run(()=>Directory.Exists(folder)&&File.Exists(file))||closing||ticket!=pageVersion){
                if(!closing&&ticket==pageVersion){Switch(id);Notice(failed);}
                return;
            }
            // The program that is running already opens the window.
            try{using(Process.Start(new ProcessStartInfo(file,"\""+folder.TrimEnd('\\')+"\""){UseShellExecute=true})){ }}
            catch(Exception){Notice(failed);return;}
            Notice("正在新窗口打开 "+Path.GetFileName(folder.TrimEnd('\\')),12);
        }
        // The link goes to the window in front. Do not send it anywhere else.
        for(int n=0;n<60;n++){
            await Task.Delay(250);
            if(closing||ticket!=pageVersion)return;
            var t=other!=null&&other.Alive?other:await Task.Run(look);
            if(t==null||Native.GetForegroundWindow()!=t.H)continue;
            if(other==null)await Task.Delay(1500);
            if(closing||ticket!=pageVersion||Native.GetForegroundWindow()!=t.H)return;
            try{using(Process.Start(new ProcessStartInfo(link){UseShellExecute=true})){ }Notice("");}
            catch(Exception){Notice(failed);}
            return;
        }
        if(!closing&&ticket==pageVersion)Notice(failed);
    }
#if TEST
    internal static bool CheckEditor(){
        if(!ShowsFolder("● a.cs - My-App - Visual Studio Code",@"G:\work\my-app\")||!ShowsFolder("展厅 (工作区) - Visual Studio Code",@"G:\展厅")||
            ShowsFolder("my-app.cs - other - Visual Studio Code",@"G:\work\my-app")||!ShowsFolder("x - 展厅 - 二版 - Visual Studio Code",@"G:\展厅 - 二版")||ShowsFolder("a - b","")||ShowsFolder("a - G: - b",@"G:\")||ShowsFolder(null,@"G:\x"))return false;
        string before=File.Exists(OrderFile)?File.ReadAllText(OrderFile):null;
        var w=new Rail(true);
        try{
            w.Example(false,true);
            var row=new Activity(Claude,DateTime.Now){Title="editor",State="进行中",Source="claude-vscode"};
            if(w.EditorTasks||w.Listed(new[]{row}).Length!=0)return false;
            if(!w.AddApp(new Extra{Name="VS Code",Exe="Code",Launch="x"}))return false;
            int id=EditorId();
            if(!w.EditorTasks||Host(Claude)!=id||w.Listed(new[]{row}).Length!=1)return false;
            if(!w.Destinations(1).Contains(id)||w.Destinations(1).Contains(Claude)||
                w.Destinations(Claude).Contains(id)||Recipient(id)!="Claude Code")return false;
            // The page of the desktop app is not needed, and shows nothing of it.
            w.records=new[]{row};w.PaintTasks();w.SyncLaunchers();
            if(!System.Windows.Automation.AutomationProperties.GetName(w.launchers[id].Button).Contains("进行中")||
                System.Windows.Automation.AutomationProperties.GetName(w.launchers[Claude].Button).Contains("进行中"))return false;
            var changes=new DateTime[5];changes[Claude]=DateTime.UtcNow.AddSeconds(1);w.ApplyCompletions(changes);
            if(!w.unread[id]||w.unread[Claude])return false;
            if(w.RowMenu(-1).Items.Count!=5)return false;
            w.feed=null; // no scan of the real records in a test
            w.SetRows(Claude,0);
            if(w.EditorTasks||LoadRows()[Claude]!=0||w.RowMenu(-1).Items.Count!=4)return false;
            w.RemoveApp(id);
            return Host(Claude)<0;
        }finally{
            w.Close();File.Delete(RowsFile);File.Delete(AppBook.FilePath);AppBook.Load();SyncNames();
            if(before==null)File.Delete(OrderFile);else File.WriteAllText(OrderFile,before);
        }
    }
#endif
}
}
