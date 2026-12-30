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
    System.Drawing.Icon ownedIcon;
    Forms.ContextMenu trayMenu;
    bool quitting,sessionEnding;
    WindowState shownState=WindowState.Normal;
    void InstallTray(){
        if(tray!=null||closing)return;
        try{
            System.Drawing.Icon icon;
            using(var file=typeof(Rail).Assembly.GetManifestResourceStream("tray"))
                icon=file==null?System.Drawing.SystemIcons.Application:(ownedIcon=new System.Drawing.Icon(file,Forms.SystemInformation.SmallIconSize));
            var open=new Forms.MenuItem("打开中控台",delegate{Bring();}){DefaultItem=true};
            var quit=new Forms.MenuItem(QuitLabel(),delegate{Quit();});
            trayMenu=new Forms.ContextMenu(new[]{open,new Forms.MenuItem("-"),quit});
            trayMenu.Popup+=delegate{quit.Text=QuitLabel();};
            tray=new Forms.NotifyIcon();
            tray.Icon=icon;tray.Text="AI中控台";tray.ContextMenu=trayMenu;
            tray.MouseClick+=delegate(object sender,Forms.MouseEventArgs e){if(e.Button==Forms.MouseButtons.Left)Bring();};
            tray.Visible=true;
        }catch(Exception e){
            // Without an icon there is no way back, so closing must exit.
            RemoveTray();Notice(e.Message);
        }
    }
    void RemoveTray(){
        var old=tray;tray=null;
        if(old!=null)old.Dispose();
        if(trayMenu!=null){trayMenu.Dispose();trayMenu=null;}
        if(ownedIcon!=null){ownedIcon.Dispose();ownedIcon=null;}
    }
    void ToTray(){
        FinishWidth(false);FinishFolderDrag(false);CancelPage();FinishDrag(false);
        if(!Starting)waiting=-1;
        // Minimizing first hides the docked app through the usual path.
        if(WindowState!=WindowState.Minimized){
            // Clear the desktop before the frame stops covering it.
            Gather();gathered=true;
            try{WindowState=WindowState.Minimized;}finally{gathered=false;}
        }
        Hide();
    }
    void Bring(){
        if(closing)return;
        quitLater=false;
        if(!IsVisible)Show();
        if(WindowState==WindowState.Minimized)WindowState=shownState;
        Activate();
        ShowTucked();
    }
    void ShowTucked(){
        if(closing||!IsVisible||WindowState==WindowState.Minimized)return;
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
    bool WaitForLaunch(){
        if(!Starting)return false;
        ToTray();quitLater=true;return true;
    }
    void ContinueQuit(){
        if(!quitLater||Starting&&DateTime.Now<until)return;
        waiting=-1;quitLater=false;
        // Tuck may have added another managed window. Check its tasks too.
        Quit();
    }
    int[] AttachedFeeds(){
        int code=EditorId();
        return layout.Managed.Select(t=>t.Platform).Where(id=>id>=0&&!StaysOpen(id)).Select(id=>id==code?Claude:id).Where(id=>id<feeds.Length).Distinct().ToArray();
    }
    static int[] BusyApps(Feed.QuitCheck check,int[] attached){
        if(attached.Length==0)return new int[0];
        if(check==null||attached.Any(id=>!check.Apps.Contains(id)||check.Unreadable.Contains(id)))return null;
        return check.Busy.Intersect(attached).ToArray();
    }
    async void Quit(){
        if(closing||asking||quitLater||WaitForLaunch())return;
        asking=true;
        try{
            int code=EditorId();
            var status=await Working(AttachedFeeds(),code>=0&&!StaysOpen(code)&&layout.Managed.Any(t=>t.Platform==code));
            if(closing||WaitForLaunch())return;
            // The user may have attached or released an app during the scan.
            var busy=BusyApps(status,AttachedFeeds());
            if(busy==null||busy.Length>0){
                Bring();
                string text=busy==null?"无法确认任务状态。退出将关闭已接入的应用，可能中断任务。确定退出吗？":string.Join("、",busy.Select(id=>id==Claude?feeds[id]:names[id]))+" 可能还有任务在运行，退出会把任务停掉。\n\n确定退出吗？";
                if(MessageBox.Show(this,text,"退出 AI中控台",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes||closing)return;
            }
            if(!WaitForLaunch())End();
        }finally{asking=false;}
    }
    void End(){
        if(closing)return;
        quitLater=false;quitting=true;Close();
    }
    // A failed or timed-out scan cannot establish that all apps are idle.
    static async Task<Feed.QuitCheck> Working(int[] apps,bool editor){
        if(apps.Length==0)return null;
        var scan=Task.Run(()=>{
            try{
                var status=new Feed.QuitCheck(apps){Editor=editor};
                status.Busy=Feed.Working(new Feed().Scan(check:status),editor);
                return status;
            }catch(Exception){return null;}
        });
        return await Task.WhenAny(scan,Task.Delay(2500))==scan?scan.Result:null;
    }
#if TEST
    internal static bool CheckQuit(){
        var check=new Feed.QuitCheck(new[]{0,1,4}){Busy=new[]{0}};
        check.Unreadable.Add(4);
        return BusyApps(check,new[]{0,1}).SequenceEqual(new[]{0})&&BusyApps(check,new[]{1}).Length==0&&
            BusyApps(check,new[]{3})==null&&BusyApps(check,new[]{4})==null&&
            BusyApps(null,new[]{1})==null&&BusyApps(null,new int[0]).Length==0;
    }
#endif
    // An app's own tray icon or a notification can show its window while the
    // frame is away. It is still clipped, so bring the frame back around it.
    void FollowSurfaced(){
        if(WindowState!=WindowState.Minimized||sizeMove)return;
        if(tucked>=0&&chosen[tucked]!=null&&DateTime.Now<tuckedUntil)layout.TuckAgain(chosen[tucked]);
        var t=layout.Surfaced();
        if(t==null){layout.StowDocks();return;}
        int id=Array.FindIndex(chosen,c=>c!=null&&c.H==t.H&&c.Pid==t.Pid);
        if(id<0)return;
        if(quitLater){layout.TuckAgain(t);return;}
        Bring();
        if(id!=selected)Switch(id);
    }
}
}
