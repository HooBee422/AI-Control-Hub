using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Forms=System.Windows.Forms;

namespace AIRail {
// Closing the frame keeps it in the notification area with its apps hidden.
// Only the menu command ends it, and the attached apps end with it.
internal sealed partial class Rail {
    Forms.NotifyIcon tray;
    bool quitting,sessionEnding;
    WindowState shownState=WindowState.Normal;
    void InstallTray(){
        if(tray!=null||closing)return;
        try{
            System.Drawing.Icon icon;
            using(var file=typeof(Rail).Assembly.GetManifestResourceStream("tray"))
                icon=file==null?System.Drawing.SystemIcons.Application:new System.Drawing.Icon(file,Forms.SystemInformation.SmallIconSize);
            var open=new Forms.MenuItem("打开中控台",delegate{Bring();}){DefaultItem=true};
            var quit=new Forms.MenuItem("退出（同时关闭里面的应用）",delegate{Quit();});
            tray=new Forms.NotifyIcon{Icon=icon,Text="AI中控台",ContextMenu=new Forms.ContextMenu(new[]{open,new Forms.MenuItem("-"),quit})};
            tray.MouseClick+=delegate(object sender,Forms.MouseEventArgs e){if(e.Button==Forms.MouseButtons.Left)Bring();};
            tray.Visible=true;
        }catch(Exception e){
            // Without an icon there is no way back, so closing must exit.
            RemoveTray();Notice(e.Message);
        }
    }
    void RemoveTray(){
        var old=tray;tray=null;
        if(old!=null){old.Visible=false;old.Dispose();}
    }
    void ToTray(){
        FinishWidth(false);FinishFolderDrag(false);CancelPage();FinishDrag(false);
        if(!Starting)waiting=-1;
        // Minimizing first hides the docked app through the usual path.
        if(WindowState!=WindowState.Minimized)WindowState=WindowState.Minimized;
        Hide();
    }
    void Bring(){
        if(closing)return;
        quitLater=false;
        if(!IsVisible)Show();
        if(WindowState==WindowState.Minimized)WindowState=shownState;
        Activate();
        int id=tucked;tucked=-1;
        if(id>=0&&Find(id)!=null)Switch(id);
    }
    // An app that was started just before the frame went away.
    int tucked=-1;
    DateTime tuckedUntil;
    bool Tuck(int id,Target t){
        if(!layout.Tuck(hwnd,t))return false;
        chosen[id]=t;tucked=id;waiting=-1;tuckedUntil=DateTime.Now.AddSeconds(4);
        return true;
    }
    bool quitLater,asking;
    async void Quit(){
        if(closing||asking||quitLater)return;
        asking=true;
        try{
            var apps=layout.Managed.Select(t=>t.Platform).ToArray();
            var busy=(await Working()).Where(id=>apps.Contains(id)).ToArray();
            if(closing)return;
            if(busy.Length>0){
                Bring();
                string text=string.Join("、",busy.Select(id=>names[id]))+" 可能还有任务在运行，退出会把任务停掉。\n\n确定退出吗？";
                if(MessageBox.Show(this,text,"退出 AI中控台",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes||closing)return;
            }
            // Wait for the window of an app that is starting, so that it can
            // be closed with the others instead of appearing afterwards.
            if(Starting){ToTray();quitLater=true;}
            else End();
        }finally{asking=false;}
    }
    void End(){
        if(closing)return;
        quitLater=false;quitting=true;Close();
    }
    // Only a hint. Slow or unreadable records must not keep the user here.
    static async Task<int[]> Working(){
        var scan=Task.Run(()=>{try{return Feed.Working(new Feed().Scan());}catch(Exception){return new int[0];}});
        return await Task.WhenAny(scan,Task.Delay(2500))==scan?scan.Result:new int[0];
    }
    // An app's own tray icon or a notification can show its window while the
    // frame is away. It is still clipped, so bring the frame back around it.
    void FollowSurfaced(){
        if(WindowState!=WindowState.Minimized||sizeMove)return;
        if(tucked>=0&&chosen[tucked]!=null&&DateTime.Now<tuckedUntil)layout.TuckAgain(chosen[tucked]);
        var t=layout.Surfaced();
        if(t==null)return;
        int id=Array.FindIndex(chosen,c=>c!=null&&c.H==t.H&&c.Pid==t.Pid);
        if(id<0)return;
        if(quitLater){layout.TuckAgain(t);return;}
        Bring();
        if(id!=selected)Switch(id);
    }
}
}
