using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Windows.Markup;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using System.Diagnostics;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace AIRail {
internal sealed partial class Rail : Window {
    const string Ink="#20242B", Gray="#66707A", Soft="#EAEDEF", Bg="#FAFAFB", Blue="#1C62C5";
    static readonly string[] feeds={"Codex","反重力","Claude Code","Muse","WorkBuddy"};
    static readonly BrushConverter bcv=new BrushConverter();
    static Brush B(string s){return (Brush)bcv.ConvertFromString(s);}
    static readonly ControlTemplate button=(ControlTemplate)XamlReader.Parse(
        @"<ControlTemplate TargetType='Button' xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
        <Grid Background='Transparent'>
          <Border Background='{TemplateBinding Background}' CornerRadius='9' IsHitTestVisible='False'/>
          <Border x:Name='roll' CornerRadius='9' Background='#13294262' Opacity='0' IsHitTestVisible='False'/>
          <Border x:Name='press' CornerRadius='9' Background='Transparent' Padding='{TemplateBinding Padding}' IsHitTestVisible='False'>
            <ContentPresenter HorizontalAlignment='Stretch' VerticalAlignment='Center'/>
          </Border>
        </Grid>
        <ControlTemplate.Triggers>
          <Trigger Property='IsMouseOver' Value='True'>
            <Trigger.EnterActions><BeginStoryboard><Storyboard>
              <DoubleAnimation Storyboard.TargetName='roll' Storyboard.TargetProperty='Opacity' BeginTime='0:0:0.08' Duration='0:0:0.10' To='1'/>
            </Storyboard></BeginStoryboard></Trigger.EnterActions>
            <Trigger.ExitActions><BeginStoryboard><Storyboard>
              <DoubleAnimation Storyboard.TargetName='roll' Storyboard.TargetProperty='Opacity' Duration='0:0:0.11' To='0'/>
            </Storyboard></BeginStoryboard></Trigger.ExitActions>
          </Trigger>
          <Trigger Property='IsPressed' Value='True'><Setter TargetName='press' Property='Background' Value='#172C68B5'/></Trigger>
        </ControlTemplate.Triggers></ControlTemplate>");

    internal static TextBlock Text(string s,double size,string color,bool bold=false){
        return new TextBlock { Text=s,FontSize=size,Foreground=B(color),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center,
            TextTrimming=TextTrimming.CharacterEllipsis };
    }
    static Button Clicker(UIElement view,string hint,Action action,Thickness pad) {
        var b=new Button{Focusable=false,Template=button,Content=view,Padding=pad,Background=Brushes.Transparent,Cursor=Cursors.Hand,ToolTip=hint};
        System.Windows.Automation.AutomationProperties.SetName(b,hint);
        b.Click+=delegate{action();};ToolTipService.SetInitialShowDelay(b,760);ToolTipService.SetBetweenShowDelay(b,0);
        return b;
    }
    static TextBlock Glyph(string code,string color,double size) {
        var t=Text(code,size,color);t.FontFamily=new FontFamily("Segoe MDL2 Assets");t.HorizontalAlignment=HorizontalAlignment.Center;return t;
    }
    static Button Tiny(string code,string hint,Action act) {
        var b=Clicker(Glyph(code,Gray,14),hint,act,new Thickness(0));b.Width=30;b.Height=30;return b;
    }
    static Border Rule(){return new Border{Background=B("#E1E5E9"),Height=1,Margin=new Thickness(10,11,10,11)};}
    static void Docked(DockPanel row,UIElement elm,Dock side){DockPanel.SetDock(elm,side);row.Children.Add(elm);}
    static StackPanel Row(){return new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};}
    readonly Border rail=new Border();
    readonly Border canvas=new Border();
    readonly TipCap tipCap=new TipCap{IsHitTestVisible=false};
    void DrawTip(Native.Dock.TipShape shape){tipCap.Shape=shape;tipCap.InvalidateVisual();}
    sealed class TipCap:FrameworkElement {
        internal Native.Dock.TipShape Shape;
        static SolidColorBrush Sample(uint color){
            return new SolidColorBrush(Color.FromRgb((byte)color,(byte)(color>>8),(byte)(color>>16)));
        }
        protected override void OnRender(DrawingContext dc){
            var s=Shape;if(s==null)return;
            double scale=VisualTreeHelper.GetDpi(this).DpiScaleX;
            dc.PushTransform(new TranslateTransform(ActualWidth-s.width/scale,0));
            dc.PushTransform(new ScaleTransform(1/scale,1/scale));
            double radius=(s.bottom-s.top)/2.0;
            var pill=new Rect(s.from,s.top,s.to-s.from,s.bottom-s.top);
            for(int i=4;i>0;i--){
                var shade=pill;shade.Inflate(i*scale*1.6,i*scale*1.6);shade.Y+=3*scale;
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(5,0,0,0)),null,shade,radius+i*scale,radius+i*scale);
            }
            dc.DrawRoundedRectangle(Sample(s.fill),null,pill,radius,radius);
            if(s.chipR>s.chipL){
                var badge=new Rect(s.chipL,s.chipTop,s.chipR-s.chipL,s.chipBottom-s.chipTop);
                dc.DrawRoundedRectangle(Sample(s.chip),null,badge,badge.Height/2,badge.Height/2);
            }
            dc.Pop();dc.Pop();
        }
    }
    Target currentApp;
    bool ready;
    
    // Before other static fields: they are sized by it.
    static readonly string[] builtIn={"Codex","Antigravity","Claude","Muse","WorkBuddy","Obsidian"};
    static readonly string[] names=builtIn.Concat(Enumerable.Repeat("",AppBook.Room)).ToArray();
    static readonly ImageSource[] pictures=new ImageSource[names.Length];
    static Canvas LetterMark(string name){
        var tile=new Canvas{Width=26,Height=26,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
        var letter=Text(name==""?"?":name.Substring(0,1),13,"#FFFFFF",true);letter.HorizontalAlignment=HorizontalAlignment.Center;
        var box=new Border{Width=24,Height=24,CornerRadius=new CornerRadius(6),Background=B("#7D8CA1"),Child=letter};
        Canvas.SetLeft(box,1);Canvas.SetTop(box,1);tile.Children.Add(box);return tile;
    }
    static Canvas Mark(int id){
        if(id>=AppBook.First&&pictures[id]==null){
            pictures[id]=AppBook.Icon(AppBook.At(id));
            if(pictures[id]==null)return LetterMark(names[id]);
        }
        if(pictures[id]==null){
            using(var file=typeof(Rail).Assembly.GetManifestResourceStream("logo"+id)){
                var bitmap=new System.Windows.Media.Imaging.BitmapImage();
                bitmap.BeginInit();bitmap.StreamSource=file;bitmap.CacheOption=System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;bitmap.EndInit();
                bitmap.Freeze();pictures[id]=bitmap;
            }
        }
        var c=new Canvas{Width=26,Height=26,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
        var img=new Image{Source=pictures[id],Width=24,Height=24};
        RenderOptions.SetBitmapScalingMode(img,BitmapScalingMode.HighQuality);
        Canvas.SetLeft(img,1);Canvas.SetTop(img,1);c.Children.Add(img);return c;
    }

    readonly Native.InputPosition inputPosition=new Native.InputPosition();
    readonly Native.Layout layout;
    readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(530)};
    readonly StackPanel apps=new StackPanel(),tasks=new StackPanel(),header=new StackPanel(),footer=new StackPanel();
    readonly ScrollViewer scrolling=new ScrollViewer(),appList=new ScrollViewer{Focusable=false};
    readonly TextBlock status=Text("",12,Gray);
    readonly Target[] chosen=new Target[names.Length];
    List<Target> available=new List<Target>();
    Activity[] records=new Activity[0];Feed feed;
    int selected=-1,beat;
    bool compact,busy,preview,closing;
    IntPtr hwnd;


    string lastSignature="";
    DateTime clearAt;
    public Rail(bool testing) {
        layout=new Native.Layout(QueueResize,FolderPixels,DrawTip,FillHeader,id=>Notice(names[id]+" 的窗口按钮没认出来。如果重复了，右键它的图标，勾选“遮住它自带的窗口按钮”",20),()=>canvas.Background);
        SyncNames();preview=testing;order=LoadOrder(testing);
        Title="AI中控台";WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;WindowStartupLocation=WindowStartupLocation.Manual;
        Left=0;Top=0;Width=256;Height=860;Background=B(Bg);FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI");
        UseLayoutRounding=true;SnapsToDevicePixels=true;TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
        var root=new DockPanel{Margin=new Thickness(6,8,6,8)};
        Content=new Border{Background=B(Bg),BorderBrush=B("#E4E6E9"),BorderThickness=new Thickness(0,0,1,0),Child=root};
        Docked(root,header,Dock.Top);Docked(root,appList,Dock.Top);Docked(root,footer,Dock.Bottom);
        // Many added programs must not push the tasks out of the window.
        appList.Content=apps;appList.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;appList.HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;
        root.SizeChanged+=delegate{appList.MaxHeight=Math.Max(260,root.ActualHeight*0.64);};
        tasks.MouseLeave+=delegate{if(taskRefreshDeferred){taskRefreshDeferred=false;Dispatcher.BeginInvoke(new Action(delegate{if(!closing)PaintTasks();}));}};
        scrolling.Content=tasks;scrolling.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
        scrolling.HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled;root.Children.Add(scrolling);
        status.Margin=new Thickness(9,2,9,4);status.TextWrapping=TextWrapping.Wrap;
        if(testing)return;resize.Tick+=ResizeNow;
        var sidebar=(Border)Content;Content=null;
        InstallDivider(sidebar);
        var outer=new DockPanel();Docked(outer,rail,Dock.Left);
        InstallFolders(outer);
        var empty=new StackPanel{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center};
        marks.HorizontalAlignment=HorizontalAlignment.Center;PaintMarks();
        var label=Text("从左侧选择应用",17,Gray,true);label.HorizontalAlignment=HorizontalAlignment.Center;label.Margin=new Thickness(0,14,0,0);
        empty.Children.Add(marks);empty.Children.Add(label);canvas.Child=empty;empty.Visibility=Visibility.Hidden;canvas.Background=Brushes.White;
        var center=new Grid{ClipToBounds=true};center.Children.Add(canvas);center.Children.Add(tipCap);outer.Children.Add(center);Content=outer;
        WindowStyle=WindowStyle.SingleBorderWindow;ResizeMode=ResizeMode.CanResize;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        // Allow both expanded rails, the working area and the window frame
        // to fit at the smallest size, even at fractional display scales.
        MinWidth=Math.Min(MinExpanded+MinFolders+MinWorkspace+24,SystemParameters.WorkArea.Width);
        MinHeight=590;
        Width=Math.Max(MinWidth,Math.Min(SystemParameters.WorkArea.Width*0.97,SystemParameters.WorkArea.Width*0.91+FolderWidth));
        Height=Math.Max(MinHeight,SystemParameters.WorkArea.Height*0.91);
        SourceInitialized+=delegate{hwnd=new WindowInteropHelper(this).Handle;Native.Cloak(hwnd,true);Native.Prepare(hwnd);HwndSource.FromHwnd(hwnd).AddHook(FrameMessage);};
        Loaded+=delegate{
            if(ShowActivated)Native.KeepOnScreen(hwnd);
            Paint();ready=true;
            // Never stay invisible if the first frame is not reported.
            var fallback=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1.5)};
            fallback.Tick+=delegate{fallback.Stop();Reveal();};fallback.Start();
            if(!ShowActivated)return;
            timer.Tick+=Tick;timer.Start();CheckCompletions();RefreshFolders();WatchCard(LastAttachment());
        };
        ContentRendered+=delegate{Reveal();};
        outer.SizeChanged+=delegate{FitFolders();ApplyWidth();QueueResize();};
        DpiChanged+=delegate{QueueResize();};
        StateChanged+=delegate{if(WindowState!=WindowState.Minimized)shownState=WindowState;FinishWidth(false);FinishFolderDrag(false);CancelPage();
            // The guest can close while the frame is being restored.
            try{layout.Floating.HostState();if(WindowState==WindowState.Minimized)Gather();else layout.Unstow(hwnd);}catch(InvalidOperationException e){Notice(e.Message);}
            QueueResize();};

        Activated+=delegate{
            if(ready&&!closing&&layout.Floating.Active)QueueResize();
            // Restored from the taskbar, so not through Bring.
            if(tucked>=0)Dispatcher.BeginInvoke(new Action(ShowTucked));
        };
        if(Application.Current!=null)Application.Current.SessionEnding+=delegate{sessionEnding=true;};
        Closed+=delegate{RemoveTray();};
        Closing+=delegate(object sender,System.ComponentModel.CancelEventArgs e){
            if(tray!=null&&!quitting&&!sessionEnding){e.Cancel=true;ToTray();return;}
            closing=true;FinishWidth(false);FinishFolderDrag(false);CancelPage();FinishDrag(false);timer.Stop();resize.Stop();inputPosition.Watch(null);
            // An app that does not respond keeps its own window. The guard
            // process puts it back once it recovers, so never refuse to exit.
            if(!quitting||!layout.Quit(StaysOpen))layout.Restore();
        };
        PreviewKeyDown+=delegate(object sender,KeyEventArgs e){
            if(e.Key==Key.Escape&&draggedPin!=null){EndPinDrag(-1);e.Handled=true;}
            else if(e.Key==Key.Escape&&sizingRail){FinishWidth(false);e.Handled=true;}
            else if(e.Key==Key.Escape&&folderSizing){FinishFolderDrag(false);e.Handled=true;}
            else if(e.Key==Key.Escape && held!=null){FinishDrag(false);e.Handled=true;}else if(e.Key==Key.Escape && feed!=null){ToggleFeed();e.Handled=true;}
            else if(e.Key==Key.F1){Help();e.Handled=true;}
        };
    }
    bool revealed;
    void Reveal(){
        if(revealed||closing)return;
        revealed=true;Native.Cloak(hwnd,false);
        if(!ShowActivated)return;
        InstallTray();RefreshAsync(true);Task.Run(()=>Native.Guard.Start());
    }
    bool sizeMove;
    IntPtr FrameMessage(IntPtr window,int code,IntPtr w,IntPtr l,ref bool handled){
        const int Enter=0x231,Exit=0x232,Position=0x47,Activate=0x06,MouseActivate=0x21,CaptionDown=0xA1;
        if(!ready||closing)return IntPtr.Zero;
        if(code==0x86&&!preview){
            // Leaving for the docked window or for another program? Only the
            // second one may show, and that is not known yet.
            if(w==IntPtr.Zero&&captionOn&&layout.Floating.Active&&WindowState!=WindowState.Minimized){
                CaptionLater();handled=true;return Native.DefWindowProc(window,code,new IntPtr(1),l);
            }
            captionOn=w!=IntPtr.Zero;
        }
        // WM_WINDOWPOSCHANGING. Opening or clicking a dialog also lifts its owner,
        // over the docked window, which blinks until it is lifted again.
        if(code==0x46&&dialogNear&&l!=IntPtr.Zero&&layout.Floating.Settled){
            int at=IntPtr.Size*2+16,flags=System.Runtime.InteropServices.Marshal.ReadInt32(l,at);
            if((flags&4)==0)System.Runtime.InteropServices.Marshal.WriteInt32(l,at,flags|4);
        }
        if(code==Native.ShowRequest){Bring();handled=true;return IntPtr.Zero;}
        if(code==Enter){FinishWidth(false);FinishFolderDrag(false);CancelPage();sizeMove=true;}
        if(code==Exit){
            sizeMove=false;
            QueueResize();
        }
        var panel=layout.Floating;
        if(!panel.Active)return IntPtr.Zero;
        if(code==Position&&l!=IntPtr.Zero){
            int flags=System.Runtime.InteropServices.Marshal.ReadInt32(l,IntPtr.Size*2+16);
            if((flags&1)==0)panel.Shield();
            if((flags&2)==0)panel.Follow();
            if((flags&4)==0)panel.Uncover();
        }else if(code==MouseActivate||code==CaptionDown||(code==Activate&&(w.ToInt64()&65535)!=0)){
            // Let Windows finish its activation before handing focus to
            // the guest. Clicking an already active frame may skip Activated.
            QueueResize();
            if(code!=MouseActivate)panel.Uncover();
        }else if(code==Enter){
            panel.Uncover();
        }else if(code==Exit)panel.Follow();
        return IntPtr.Zero;
    }

    int LeftEdge {get{return (int)Math.Round(rail.Width*Native.GetDpiForWindow(hwnd)/96.0);}}
    readonly DispatcherTimer resize=new DispatcherTimer(DispatcherPriority.Render){Interval=TimeSpan.FromMilliseconds(16)};
    void QueueResize(){
        if(!ready||preview||closing||resize.IsEnabled||(currentApp==null&&!edgePending&&!folderPending))return;
        resize.Start();
    }
    void ResizeNow(object sender,EventArgs args){
        resize.Stop();
        if(!ready||closing||WindowState==WindowState.Minimized)return;
        ApplyEdge();ApplyFolderEdge();
        if(currentApp==null)return;
        if(ResumeExternalPage())return;
        CheckCaption();
        try{layout.Resize(hwnd,LeftEdge);if(!sizeMove&&!sizingRail&&!UsingFolders&&pendingPage==null&&held==null){layout.Floating.Raise();layout.CheckEmbedded();}}catch(Exception e){Notice(e.Message);}
    }
    bool ResumeExternalPage(){
        if(closing||preview||sizeMove||held!=null||sizingRail||UsingFolders||pendingPage!=null||
            WindowState==WindowState.Minimized||!Native.LeftButtonUp())return false;
        var target=layout.Reconcile(hwnd);
        if(target==null)return false;
        int id=Array.FindIndex(chosen,t=>t!=null&&t.H==target.H&&t.Pid==target.Pid);
        if(id<0||Native.GetForegroundWindow()!=target.H)return false;
        Switch(id);
        return true;
    }
    // What shows where an added program's own window buttons were cut out.
    readonly string[] headers=new string[names.Length];
    Brush HeaderBrush(int id,Target t){
        if(headers[id]==null&&id>=AppBook.First){int c=Covers.ColorOf(t.App);if(c>=0)headers[id]="#"+c.ToString("X6");}
        return B(headers[id]??(id==2?"#FFFFFF":"#FAFAFA"));
    }
    // The frame and the docked window are one thing to the user. Focus moves
    // between them on every switch, and the title bar must not blink for it.
    bool captionOn;
    void DrawCaption(bool on){captionOn=on;Native.DefWindowProc(hwnd,0x86,new IntPtr(on?1:0),IntPtr.Zero);}
    void CheckCaption(){
        if(closing||preview||hwnd==IntPtr.Zero)return;
        var fg=Native.GetForegroundWindow();if(fg==IntPtr.Zero)return;
        bool on=fg==hwnd||layout.Floating.Active&&layout.Floating.Live&&fg==layout.Current;
        if(on!=captionOn)DrawCaption(on);
    }
    async void CaptionLater(){await Task.Delay(120);if(pendingPage==null)CheckCaption();}
    // The rail answers a click at once, also while the app takes its time.
    int showing=-1;
    void ShowSelection(int id){
        int was=showing>=0?showing:selected;showing=id;int now=showing>=0?showing:selected;
        if(was==now)return;
        if(was>=0)SyncLauncher(was);if(now>=0)SyncLauncher(now);
    }
    void FillHeader(int id,int color){
        string now="#"+color.ToString("X6");if(headers[id]==now)return;
        headers[id]=now;
        if(selected==id)canvas.Background=B(headers[id]);
    }
    void ClearActive(){
        CancelPage();inputPosition.Watch(null);currentApp=null;selected=-1;canvas.Child.Visibility=Visibility.Visible;Title="AI中控台";PaintApps();
    }
    void Notice(string msg,int seconds=5) {
        if(Slim && msg!=""){
            var tip=new ToolTip{Content=msg,PlacementTarget=apps,Placement=System.Windows.Controls.Primitives.PlacementMode.Right,IsOpen=true};
            var hide=new DispatcherTimer{Interval=TimeSpan.FromSeconds(Math.Max(3,seconds/2))};hide.Tick+=delegate{hide.Stop();tip.IsOpen=false;};hide.Start();
        }
        status.Text=msg;clearAt=DateTime.Now.AddSeconds(seconds);
    }
    bool refreshing;
    Target Find(int i){
        if(preview)return null;
        if(chosen[i]!=null&&chosen[i].Alive)return chosen[i];
        chosen[i]=null;
        return Best(available.Where(t=>t.Platform==i&&t.Alive),i);
    }
    string Signature(){
        return string.Join(",",Enumerable.Range(0,names.Length).Select(i=>Find(i)==null?"0":"1"));
    }
    async void RefreshAsync(bool initial){
        if(refreshing||closing)return;
        refreshing=true;
        int request=launchVersion,page=pageVersion;
        try{
            var fresh=await Task.Run(delegate{var open=Native.List(false);Native.Caption.LearnNew(open);return open;});
            if(closing||request!=launchVersion)return;
            available=fresh;
            if(initial&&page==pageVersion&&currentApp==null&&waiting<0){
                int first=order.Where(k=>Find(k)!=null).DefaultIfEmpty(-1).First();
                if(first>=0&&CanSelectAfterWait(Find(first)))Switch(first);
            }
            AfterLaunch();Adopt(fresh,false);
            string sig=Signature();if(sig!=lastSignature){lastSignature=sig;SyncLaunchers();}
        }catch(Exception ex){Notice(ex.Message);}
        finally{
            refreshing=false;
            // Show the guide only once it is known that nothing is open.
            if(initial&&currentApp==null&&!closing)canvas.Child.Visibility=Visibility.Visible;
        }
    }
    void Tick(object sender,EventArgs args){
        if(DateTime.Now>clearAt&&status.Text.Length>0)status.Text="";
        layout.Reap();FollowSurfaced();if(pendingPage==null)CheckCaption();
        if(IsVisible&&WindowState!=WindowState.Minimized)layout.Unstow(hwnd);
        if(layout.Late)QueueResize();
        // Also without a page: an app that left can come back by itself.
        ResumeExternalPage();
        if(!sizingRail&&!sizeMove&&pendingPage==null&&currentApp!=null&&WindowState!=WindowState.Minimized)
            layout.RecoverFocus(hwnd);
        inputPosition.Check();
        if(pendingPage==null&&held==null&&!sizingRail&&!sizeMove&&!UsingFolders&&layout.Floating.Active&&layout.Floating.Live)try{layout.Floating.Tick();}catch(Exception e){Notice(e.Message);}
        if(currentApp!=null&&!currentApp.Alive){int id=selected;ClearActive();if(id>=0)FollowWindow(id,null);}
        if(currentApp!=null&&layout.Floating.Retreated){
            string left=names[selected];int id=selected;var gone=currentApp;
            layout.Floating.Park();ClearActive();
            if(id>=AppBook.First&&JustLaunched(id)){FollowWindow(id,gone);return;}
            Notice(left+" 已收起窗口，点图标可重新打开");
        }
        if(currentApp!=null&&WindowState!=WindowState.Minimized&&Native.GetForegroundWindow()==hwnd)try{layout.Resume(hwnd,LeftEdge);}catch{}
        if(!sizeMove&&!resize.IsEnabled&&WindowState!=WindowState.Minimized&&Native.LeftButtonUp())layout.CheckEmbedded();
        beat++;
        if(Starting||beat%4==0)RefreshAsync(false);
        if(quitLater){ContinueQuit();return;}
        if(beat%4==0)CheckCompletions();
        if(beat%8==0&&feed!=null){RefreshAges();Scan();}
    }

    // A visible native dock also appears in EnumWindows. Keep its live
    // caption and retain other windows from the same process as options.
    internal static Target[] WindowChoices(IEnumerable<Target> managed,IEnumerable<Target> visible){
        return visible.Concat(managed).GroupBy(t=>t.H).Select(g=>g.First()).ToArray();
    }
    void Choose(int i) {
        var list=WindowChoices(layout.Managed,Native.List(true));
        var menu=new ContextMenu{FontFamily=FontFamily,FontSize=13,MaxHeight=Math.Max(300,ActualHeight-60),MaxWidth=430};
        var bound=new MenuItem{Header="退出中控台时一起关闭",IsCheckable=true,IsChecked=!StaysOpen(i),
            ToolTip="取消勾选后，退出中控台时 "+names[i]+" 会继续运行，窗口还给桌面"};
        bound.Click+=delegate{SetStaysOpen(i,!bound.IsChecked);};menu.Items.Add(bound);
        AddEditorChoice(menu,i);
        if(i>=AppBook.First&&Find(i)!=null&&Covers.Open(Find(i).App)){
            string app=Find(i).App;
            var cover=new MenuItem{Header="遮住它自带的窗口按钮",IsCheckable=true,IsChecked=Covers.Of(app)!=null,
                ToolTip="右上角和中控台重复的最小化、最大化、关闭按钮。没有自动遮住时勾选，遮错了就取消"};
            cover.Click+=delegate{Covers.Set(app,cover.IsChecked?Covers.Rule.Always:Covers.Rule.Never);layout.LookAgain(i);};menu.Items.Add(cover);
        }
        menu.Items.Add(new Separator());
        var others=new MenuItem{Header="换绑其他窗口",IsEnabled=list.Any()};menu.Items.Add(others);
        foreach(var t in list.OrderByDescending(t=>t.Platform==i).ThenBy(t=>t.App)){
            var target=t;
            var item=new MenuItem{Header=Text(t.App+"   ·   "+t.Caption,13,Ink),MaxWidth=410,ToolTip=t.Caption};
            item.Click+=delegate{if(chosen[i]!=null&&chosen[i].H!=target.H){if(!layout.ReleaseOne(chosen[i]))return;if(selected==i)ClearActive();}chosen[i]=target;Switch(i);};others.Items.Add(item);
        }
        var reset=new MenuItem{Header="恢复自动识别"};reset.Click+=delegate{if(chosen[i]!=null&&!layout.ReleaseOne(chosen[i]))return;chosen[i]=null;if(i==selected)ClearActive();RefreshAsync(false);PaintApps();};menu.Items.Add(reset);
        menu.Items.Add(new Separator());
        var remove=new MenuItem{Header="从左栏移除 "+names[i]};remove.Click+=delegate{RemoveApp(i);};menu.Items.Add(remove);
        menu.PlacementTarget=apps;menu.Placement=System.Windows.Controls.Primitives.PlacementMode.Right;OpenMenu(menu);
    }
    int waiting=-1;
    // The app that was really started, not just looked for.
    int started=-1;
    bool Starting {get{return waiting>=0&&started==waiting;}}
    DateTime until;
    // The app ID alone cannot distinguish an old A lookup from a new A
    // lookup after the user selects A, B, A in quick succession.
    int launchVersion;
    int BeginLookup(int id){
        waiting=id;started=-1;
        return ++launchVersion;
    }
    bool LookingFor(int id,int request){
        return !closing&&request==launchVersion&&waiting==id&&!Starting;
    }
    // A successful protocol launch needs the same tray/quit handling as
    // a normal start, even if an earlier lookup is still in flight.
    void TrackLaunch(int id){
        launchVersion++;launchedAt[id]=DateTime.UtcNow;
        waiting=started=id;until=DateTime.Now.AddSeconds(25);
        SyncLaunchers();WatchLaunch();
    }
    internal static ProcessStartInfo LaunchInfo(int id){
        if(id>=AppBook.First)return AppBook.Start(AppBook.At(id));
        string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string app=id==0?"OpenAI.Codex_2p2nqsd0c76g0!App":id==2?"Claude_pzs8sxrjxfjjc!Claude":id==3?"Facebook.Muse_8xx8rvfyw5nnt!App":null;
        if(app!=null)return new ProcessStartInfo(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),@"shell:AppsFolder\"+app){UseShellExecute=true};
        string file=ProtocolFile(id==1?"antigravity":id==5?"obsidian":"workbuddy")??(id==1?System.IO.Path.Combine(local,@"Programs\antigravity\Antigravity.exe"):id==5?@"H:\obsidian\Obsidian.exe":@"H:\WorkBuddy\WorkBuddy.exe");
        return new ProcessStartInfo(file){UseShellExecute=true,WorkingDirectory=System.IO.Path.GetDirectoryName(file)};
    }
    void StartApp(int i){
        try{
            var start=LaunchInfo(i);
            if(!System.IO.File.Exists(start.FileName))throw new InvalidOperationException();
            using(var app=Process.Start(start)){}
            TrackLaunch(i);Notice("正在打开 "+names[i]);
        }catch{Notice("启动失败，请右键选择窗口");}
    }
    // A new window should move into place at once, not on the next tick.
    bool watchingLaunch;
    async void WatchLaunch(){
        if(watchingLaunch||preview)return;
        watchingLaunch=true;
        try{while(Starting&&!closing){await Task.Delay(200);if(Starting)RefreshAsync(false);}}
        finally{watchingLaunch=false;}
    }
    void AfterLaunch(){
        if(!Starting)return;
        int id=waiting;
        var t=Find(id);
        if(t!=null&&(!IsVisible||WindowState==WindowState.Minimized)){
            // The frame was closed meanwhile. Keep the new window inside.
            if(!Tuck(id,t)&&DateTime.Now>=until)waiting=-1;
        }else if(t!=null){
            waiting=-1;Notice("");
            if(CanSelectAfterWait(t,true))Switch(id);
            else PaintApps();
        }else if(DateTime.Now>=until){
            waiting=-1;PaintApps();Notice("未找到窗口，右键可手动选择");
        }
    }
    // Begin preparing on press. Physical clicks usually finish preparation
    // before release. A superseded request must never retake the foreground.
    Target pendingPage;
    int pageVersion;
    CancellationTokenSource preparing;
    Task pageReady;
    // Start work on press, independently of when WPF raises Click. A white
    // pixel may be the real theme. Never block a switch on a slow GPU read.
    internal const int PaintLimit=320;
    internal static async Task WaitForPage(int delay,Func<Task<bool>> check,CancellationToken stop){
        try{
            if(check==null){await Task.Delay(delay,stop);return;}
            var deadline=Task.Delay(PaintLimit,stop);
            await Task.Delay(delay,stop);
            while(!stop.IsCancellationRequested&&!deadline.IsCompleted){
                var sample=check();
                if(await Task.WhenAny(sample,deadline)!=sample||stop.IsCancellationRequested||!await sample)return;
                await Task.WhenAny(Task.Delay(10,stop),deadline);
            }
            // It may be empty, or always moving. The user has waited enough.
        }catch(OperationCanceledException){}
    }
    static async Task WhenShown(Task moved,int delay,Func<Task<bool>> check,CancellationToken stop){
        // A program that takes longer is waited for in Switch.
        if(await Task.WhenAny(moved,Task.Delay(400))!=moved||stop.IsCancellationRequested)return;
        await WaitForPage(delay,check,stop);
    }
    async Task<bool> WhenPrepared(Target t){
        int delay=layout.Prime(hwnd,t,LeftEdge);
        if(delay<=0)return false;
        await WhenShown(layout.Moved(t),delay,()=>layout.CheckFirstPaint(t),CancellationToken.None);
        return true;
    }
    void CancelPage(){
        pageVersion++;pendingPage=null;pageReady=null;
        var source=preparing;preparing=null;
        if(source!=null){source.Cancel();source.Dispose();}
        layout.CancelPrime();
    }
    void PreparePage(Target t){
        if(pendingPage!=null&&t!=null&&pendingPage.H==t.H&&pendingPage.Pid==t.Pid)return;
        CancelPage();
        if(t==null||currentApp==null||closing||preview||sizeMove||WindowState==WindowState.Minimized)return;
        try{
            int delay=layout.Prime(hwnd,t,LeftEdge);
            if(delay<=0)return;
            pendingPage=t;
            preparing=new CancellationTokenSource();
            pageReady=WhenShown(layout.Moved(t),delay,()=>layout.CheckFirstPaint(t),preparing.Token);
        }catch{CancelPage();}
    }
    void PrepareOnPress(Button button,int id){
        button.PreviewMouseLeftButtonDown+=delegate{
            if(preview||closing||moving)return;
            PreparePage(Find(id));
        };
        button.AddHandler(Mouse.PreviewMouseMoveEvent,new MouseEventHandler(delegate{
            if((moving||taskMoving)&&pendingPage!=null)CancelPage();
        }),true);
        button.LostMouseCapture+=delegate{
            if(pendingPage==null)return;
            int v=pageVersion;
            // ButtonBase releases capture just before raising Click.
            Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(delegate{
                if(v==pageVersion)CancelPage();
            }));
        };
    }

    internal static bool OwnsFocus(IntPtr fg,IntPtr host,Target current,Target next){
        return fg!=IntPtr.Zero&&(fg==host||(next!=null&&fg==next.H)||(current!=null&&fg==current.H&&current.Alive));
    }
    static bool CanSelectAfterWait(bool visible,WindowState state,IntPtr fg,IntPtr host,Target current,Target next,bool launched=false){
        return visible&&state!=WindowState.Minimized&&
            (OwnsFocus(fg,host,current,next)||(launched&&next!=null&&Native.Same(fg,next.Pid)));
    }
    bool CanSelectAfterWait(Target next,bool launched=false){
        return CanSelectAfterWait(IsVisible,WindowState,Native.GetForegroundWindow(),hwnd,currentApp,next,launched);
    }
    internal static async Task<bool> RetryBusy(Func<bool> ready,Func<bool> stillWanted){
        bool responded=await Task.Run(ready);
        return responded&&stillWanted();
    }
    async void Switch(int i,Action onSelected=null) {
        if(preview||closing||!IsVisible||WindowState==WindowState.Minimized)return;
        var current=Find(i);
        PreparePage(current);int version=++pageVersion;settling=-1;
        if(current==null){
            if(waiting==i)return;
            FindOrStart(i,BeginLookup(i));return;
        }
        int launching=waiting;waiting=-1;
        var backdrop=canvas.Background;
        if(layout.Has(current.H))ShowSelection(i);
        try{
            if(!Native.Supported(current)){
                if(current.Platform==4&&Native.IsIconic(current.H)){
                    using(var instance=Process.Start(LaunchInfo(4))){}
                }else{
                    Native.Standalone(current);
                    if(i>=AppBook.First)Notice(names[i]+" 这个窗口不能嵌入，已单独打开");
                }
                RemindPaste(i);
                if(launching>=0)SyncLauncher(launching);
                return;
            }
            bool newcomer=!layout.Has(current.H);
            Func<bool> stillWanted=delegate{
                return version==pageVersion&&!closing&&current.Alive&&CanSelectAfterWait(current,newcomer);
            };
            if(newcomer){
                settling=i;
                var calm=Task.Run(delegate{Native.Settle(current);Native.Caption.Learn(current);});
                if(await Task.WhenAny(calm,Task.Delay(300))!=calm&&version==pageVersion)Notice(names[i]+" 正在启动，稍等");
                await calm;
                if(settling==i&&version==pageVersion)settling=-1;
                if(!stillWanted())return;
            }
            if(pageReady!=null){
                await pageReady;
                if(!stillWanted())return;
            }
            for(int attempt=0;;attempt++){
                if(layout.Blocked(current)){
                    pendingPage=current;
                    var moved=layout.Moved(current);
                    bool ready=await RetryBusy(()=>moved.Wait(1500)&&current.Alive&&!Native.Stuck(current.H,700),stillWanted);
                    if(!ready){if(stillWanted())Notice("应用暂时忙，请重新选择");return;}
                    // It was too busy to prepare as well. Do that now, or it
                    // would appear before it has painted anything.
                    if(currentApp!=null&&await WhenPrepared(current)&&!stillWanted())return;
                }
                // Paint what shows in the gap of the buttons first. Otherwise
                // the colour of the previous app stays there a moment longer.
                if(selected!=i){
                    var fill=HeaderBrush(i,current);
                    if(fill.ToString()!=canvas.Background.ToString()){
                        canvas.Background=fill;
                        await Dispatcher.InvokeAsync(delegate{},DispatcherPriority.Loaded);
                        if(!stillWanted())return;
                    }
                }
                if(layout.TrySwitch(hwnd,current,LeftEdge,true))break;
                // A new guest can stall after capture but before alignment.
                // Keep it reachable even if a later choice parks its window.
                if(layout.Has(current.H))chosen[i]=current;
                if(attempt==2){Notice("应用暂时忙，请重新选择");return;}
            }
            inputPosition.Watch(current);
            canvas.Background=HeaderBrush(i,current);
            int previous=selected;
            chosen[i]=current;currentApp=current;selected=i;canvas.Child.Visibility=Visibility.Hidden;
            Title=names[i]+"   ·   AI中控台";
            Notice("");
            if(startupGuide!=null){
                apps.Children.Remove(startupGuide);startupGuide=null;
            }
            Viewed(i);
            if(previous>=0&&previous!=i)SyncLauncher(previous);
            if(launching>=0&&launching!=previous&&launching!=i)SyncLauncher(launching);
            SyncLauncher(i);
            if(version==pageVersion){RemindPaste(i);if(onSelected!=null)onSelected();}
        }catch(Exception ex){Notice(ex.Message,12);if(current.Alive&&!layout.Has(current.H)){if(current.Platform==4&&Native.IsIconic(current.H)){try{using(var instance=Process.Start(LaunchInfo(4))){} }catch{}}else Native.Standalone(current);}}
        finally{if(version==pageVersion){settling=-1;ShowSelection(-1);if(selected!=i)canvas.Background=backdrop;CancelPage();}}
    }
    async void FindOrStart(int i,int request){
        try{
            // Starting an app that is still closing would only revive it.
            var limit=DateTime.Now.AddSeconds(12);
            while(LookingFor(i,request)){
                bool leaving=await Task.Run(()=>Native.Guard.AppClosing(i));
                if(!LookingFor(i,request))return;
                if(!leaving)break;
                if(!CanSelectAfterWait(null)){waiting=-1;SyncLaunchers();Notice("");return;}
                if(DateTime.Now>=limit){waiting=-1;PaintApps();Notice(names[i]+" 还没退出完，请稍后再点");return;}
                Notice("正在等 "+names[i]+" 退出");
                await Task.Delay(200);
            }
            if(!LookingFor(i,request))return;
            var fresh=await Task.Run(()=>Native.List(false));
            if(!LookingFor(i,request))return;
            available=fresh;waiting=-1;
            var target=Find(i);
            if(!CanSelectAfterWait(target)){SyncLaunchers();Notice("");return;}
            if(target!=null)Switch(i);else StartApp(i);
        }catch(Exception e){
            if(!LookingFor(i,request))return;
            waiting=-1;SyncLaunchers();Notice(e.Message);
        }
    }
    void Help(){
        MessageBox.Show(this,"点击应用即可接入或切换。按住左侧图标上下拖动可排序，松手后自动保存。拖到侧栏外松手可取消。六个应用都保留自己的窗口，自动贴合内容区。请从最上方标题栏拖动。点“应用”右边的加号可添加电脑上已安装的软件，右键图标可从左栏移除。右键图标可取消“退出中控台时一起关闭”，这样退出中控台后它会继续运行。登录窗口等不能嵌入的窗口会单独打开。Claude 默认使用桌面端。右键平台可换绑窗口，比如运行 Claude Code 的终端。绑定只在本次有效。\n\n拖动侧栏右边缘可调宽窄，双击恢复默认宽度。左上角可收起或展开，保留上次宽度。六个应用已打开的窗口都会自动收进中控台，不用逐个点。最小化或点关闭按钮收到右下角托盘时，它们的所有窗口一起隐藏，点托盘图标可恢复。右键托盘图标选“退出”，会关闭本次接入过、并且勾选了一起关闭的应用，正在运行的任务也会停止。检测到任务还在运行时会先问你，但记录可能延迟，不保证每次都能发现。应用若询问是否保存，会把窗口显示出来等你处理。中控台意外关闭时，后台会自动把窗口还原。\n\n右侧点文件夹名称可直接打开，点箭头逐层展开。按 + 选择常用文件夹，也可以把文件夹或其快捷方式拖到右栏。右键可固定、移除或调整常用顺序。右键本机项目文件夹，选择“在此新建 Codex 聊天”，将用这个文件夹的绝对路径打开新聊天，不会自动发送消息。\n\n蓝点表示收到新回复或本机任务已完成，点击对应应用会清除蓝点。仅检测启动后的本机任务状态。Claude 桌面端不显示蓝点。Obsidian 不读取笔记，也不显示任务提醒。\n\n开启摘要后显示最近 7 天的本机记录，包括 Codex、反重力、WorkBuddy 和 VS Code 里的 Claude Code。每个应用默认显示最近一个对话，点“近期任务”旁边的“数量”，或右键某一条，可改成 1 到 5 个。进行中的都会显示，并排在最上面。上下拖动某一条可以固定它的位置，“数量”菜单里可恢复按时间排序。Muse 显示派发到这台电脑的任务，若没有，则只提示会话是否更新。点击 Codex 和 WorkBuddy 的条目会直接打开那个对话。反重力和 Muse 只能切回应用。右键对话可查看、复制、导出或交给其他 AI。交接时检查预览，复制并切换后自行粘贴和发送。\n\n有活动表示最近有新步骤，已回复表示出现了答复，两者都不能证明任务成功。记录可能延迟或不全。摘要可能包含私人信息，录屏前可关闭。隐藏后停止生成摘要，蓝点仍在本机检查新任务状态，仅在你选择导出时保存对话文件，不自动发送。","使用说明",MessageBoxButton.OK,MessageBoxImage.Information);
    }
    readonly Dictionary<TextBlock,Activity> ageLabels=new Dictionary<TextBlock,Activity>();
    void RefreshAges(){
        foreach(var item in ageLabels){
            string now=item.Value.Age;
            if(item.Key.Text!=now)item.Key.Text=now;
        }
    }
    bool scanFailed;
    void ToggleFeed(){
        feed=feed==null?new Feed{Rows=taskRows}:null;
        scanFailed=false;records=new Activity[0];PaintApps();
        if(feed==null||busy)PaintTasks();
        if(feed!=null)Scan();
    }
    static bool SameRecords(Activity[] prior,Activity[] next){
        if(prior.Length!=next.Length)return false;
        for(int i=0;i<prior.Length;i++){
            var a=prior[i];var b=next[i];
            if(a.App!=b.App||a.State!=b.State||a.Time!=b.Time||a.Title!=b.Title||a.Text!=b.Text||a.Id!=b.Id||a.LogPath!=b.LogPath)return false;
        }
        return true;
    }
    // Only the active feed can update the panel. A newly opened feed
    // must get its first scan even when the previous scan was in flight.
    bool FinishScan(Feed source){
        busy=false;
        if(closing||feed==null)return false;
        if(source!=feed)return true;
        if(records.Length==0)PaintTasks();
        return false;
    }
    async void Scan(){
        if(busy||feed==null||closing)return;
        var src=feed;busy=true;if(records.Length==0)PaintTasks();
        try{
            // Claude Code runs in VS Code, so its tasks come with that page.
            bool editor=EditorTasks;
            var found=await Task.Run(()=>src.Scan(includeClaude:editor));
            var newItems=Arrange(Listed(found),taskPlaces);
            if(closing||src!=feed)return;
            scanFailed=false;
            var prior=records;
            if(SameRecords(prior,newItems))return;
            records=newItems;
            if(!prior.Select(a=>a.App+a.State).SequenceEqual(records.Select(a=>a.App+a.State)))SyncLaunchers();
            if(!Slim&&prior.Length>0&&(taskHeld!=null||(tasks.IsMouseOver||MenuOpen)&&!paintNow)){taskRefreshDeferred=true;return;}
            paintNow=false;
            if(records.Length>0)PaintTasks();
        }catch{
            if(!closing&&src==feed){scanFailed=true;Notice("记录暂时不可用");}
        }finally{if(FinishScan(src))Scan();}
    }
    bool paintedSlim;
    void Paint(){
        paintedSlim=Slim;
        header.Children.Clear();footer.Children.Clear();
        var bar=new DockPanel{Margin=new Thickness(0,1,0,8)};
        var panelIcon=new Canvas{Width=18,Height=16,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        panelIcon.Children.Add(new Rectangle{Width=18,Height=16,RadiusX=3,RadiusY=3,Stroke=B(Gray),StrokeThickness=1.35});
        panelIcon.Children.Add(new Line{X1=6,X2=6,Y1=1,Y2=15,Stroke=B(Gray),StrokeThickness=1.35});
        var toggle=Clicker(panelIcon,Slim?"展开侧栏":"收窄侧栏",ToggleWidth,new Thickness(6));
        toggle.Height=34;toggle.Width=36;
        if(!Slim){
            Docked(bar,toggle,Dock.Left);
            orderHint=Text("拖动排序",11.5,Gray);
            orderHint.Margin=new Thickness(0,0,9,0);
            if(rail.Width<183)orderHint.Visibility=Visibility.Collapsed;
            Docked(bar,PlusButton(),Dock.Right);Docked(bar,orderHint,Dock.Right);
            var title=Text("应用",14,Ink,true);title.Margin=new Thickness(5,0,0,0);

            bar.Children.Add(title);
        }else bar.Children.Add(toggle);
        header.Children.Add(bar);
        if(!Slim){
            footer.Children.Add(status);
            var help=Tiny("\uE897","使用说明",Help);
            help.HorizontalAlignment=HorizontalAlignment.Right;
            footer.Children.Add(help);
        }
        PaintApps();PaintTasks();
    }
#if TEST
    internal static bool CheckLaunchTracking(){
        var w=new Rail(true);
        try{
            int first=w.BeginLookup(0),other=w.BeginLookup(4),last=w.BeginLookup(0);
            if(w.LookingFor(0,first)||w.LookingFor(4,other)||!w.LookingFor(0,last)||w.Starting)return false;
            // A list refresh during a lookup must not complete a launch.
            w.AfterLaunch();
            if(!w.LookingFor(0,last))return false;
            var now=DateTime.Now;
            w.TrackLaunch(0);
            if(w.LookingFor(0,last)||!w.Starting||w.waiting!=0||w.until<=now)return false;
            w.waiting=-1;
            if(w.Starting)return false;
            w.TrackLaunch(4);
            w.TrackLaunch(0);
            if(!w.Starting||w.waiting!=0||w.started!=0)return false;
            var host=new IntPtr(11);var next=new Target{H=new IntPtr(12)};
            return CanSelectAfterWait(true,WindowState.Normal,host,host,null,null)&&
                CanSelectAfterWait(true,WindowState.Maximized,next.H,host,null,next)&&
                !CanSelectAfterWait(true,WindowState.Normal,new IntPtr(13),host,null,next)&&
                !CanSelectAfterWait(true,WindowState.Minimized,next.H,host,null,next)&&
                !CanSelectAfterWait(false,WindowState.Normal,host,host,null,null);
        }finally{w.Close();}
    }
    internal static bool CheckFeedRefresh(){
        var w=new Rail(true);
        try {
            w.Example(false,true);
            var entry=w.ageLabels.First();var row=w.tasks.Children[0];
            entry.Value.Time=DateTime.Now.AddMinutes(-8.2);
            w.RefreshAges();
            if(entry.Key.Text!="8 分钟前"||row!=w.tasks.Children[0])return false;
            var copy=entry.Value.Copy();copy.Time=copy.Time.AddSeconds(1);
            if(SameRecords(new[]{entry.Value},new[]{copy}))return false;
            var previous=w.feed;
            w.records=new Activity[0];w.busy=true;
            w.ToggleFeed();w.ToggleFeed();
            if(w.feed==null||w.ageLabels.Count!=0||!w.FinishScan(previous))return false;
            w.busy=true;w.scanFailed=true;
            if(w.FinishScan(w.feed)||!((TextBlock)w.tasks.Children[0]).Text.Contains("暂时不可用"))return false;
            w.busy=true;w.scanFailed=false;
            if(w.FinishScan(w.feed)||!((TextBlock)w.tasks.Children[0]).Text.Contains("没有可显示"))return false;
            w.ToggleFeed();
            return w.feed==null&&!w.FinishScan(previous);
        }finally{w.Close();}
    }
    internal static bool CheckUnread(){
        var w=new Rail(true);
        try {
            var panel=w.Example(false,true);
            panel.Measure(new Size(256,800));panel.Arrange(new Rect(0,0,256,800));panel.UpdateLayout();
            Array.Clear(w.unread,0,w.unread.Length);
            w.records=new Activity[0];w.feed=null;
            w.SyncLaunchers();
            var original=w.launchers.Take(6).Select(v=>v.Button).ToArray();
            if(original.Any(b=>b.ToolTip!=null||ToolTipService.GetIsEnabled(b)))return false;
            var changes=new DateTime[5];changes[4]=DateTime.UtcNow;
            w.ApplyCompletions(changes);w.SyncLaunchers();
            if(!w.unread[4]||!original.SequenceEqual(w.launchers.Take(6).Select(v=>v.Button)))return false;
            w.compact=true;w.Paint();
            if(w.launchers[4].Dot.Visibility!=Visibility.Visible||w.launchers[4].Dot.Fill.ToString()!=B("#1478F6").ToString())return false;
            if(w.launchers[5].Dot.Visibility!=Visibility.Hidden)return false;
            w.Viewed(3);w.SyncLaunchers();
            if(!w.unread[4])return false;
            w.Viewed(4);w.SyncLaunchers();w.ApplyCompletions(changes);
            if(w.unread[4]||w.launchers[4].Dot.Visibility!=Visibility.Hidden)return false;
            changes[4]=w.readAt[4].AddSeconds(1);changes[0]=DateTime.UtcNow;
            w.ApplyCompletions(changes);
            return w.unread[4]&&w.unread[0]&&!w.unread[1];
        }finally{w.Close();}
    }
#endif

    sealed class Launcher {
        internal Button Button;
        internal Ellipse Dot;
        internal TextBlock Label;
    }
    readonly Launcher[] launchers=new Launcher[names.Length];
    readonly DateTime[] readAt=new DateTime[names.Length];
    readonly bool[] unread=new bool[names.Length];
    readonly Feed notifications=new Feed();
    bool polling,taskRefreshDeferred;

    async void CheckCompletions(){
        if(polling||preview||closing)return;
        polling=true;
        try {
            bool editor=order.Contains(EditorId());
            var changes=await Task.Run(()=>notifications.Poll(editor));
            if(!closing)ApplyCompletions(changes);
        }catch(Exception){ /* An optional reminder must never close the host. */ }
        finally{polling=false;}
    }
    void ApplyCompletions(DateTime[] changes){
        for(int from=0;from<changes.Length;from++){
            int id=Host(from);
            if(id<0||changes[from]<=readAt[id]||unread[id])continue;
            // The user is talking to it right there.
            if(from==Claude&&!preview&&id==selected&&layout.Current!=IntPtr.Zero&&Native.GetForegroundWindow()==layout.Current){Viewed(id);continue;}
            unread[id]=true;
            SyncLauncher(id);
        }
    }
    void Viewed(int id){
        readAt[id]=DateTime.UtcNow;unread[id]=false;
    }
    void SyncLaunchers(){
        for(int id=0;id<launchers.Length;id++)SyncLauncher(id);
    }
    void SyncLauncher(int id){
        var ui=launchers[id];if(ui==null)return;
        var b=ui.Button;var dot=ui.Dot;
        bool opened=preview?id!=2:Find(id)!=null;
        var a=records.Where(item=>Host(item.App)==id).OrderByDescending(item=>item.Running).FirstOrDefault();
        bool running=a!=null&&a.Running;
        string message=id==3?"任务已完成":"有新回复";
        string hint=names[id]+"  ·  "+(opened?"切换窗口":"点击打开")+"\n拖动排序，右键有更多设置";
        if(unread[id])hint+="\n"+message;
        else if(a!=null)hint+="\n"+a.State;
        if(System.Windows.Automation.AutomationProperties.GetName(b)!=hint){
            System.Windows.Automation.AutomationProperties.SetName(b,hint);
            if(Slim)b.ToolTip=hint;
        }
        b.Background=id==(showing>=0?showing:selected)?B("#E4EDFA"):Brushes.Transparent;
        if(Slim){
            dot.Visibility=unread[id]||running?Visibility.Visible:Visibility.Hidden;
            dot.Width=dot.Height=unread[id]?11.5:8;
            dot.Fill=unread[id]?B("#1478F6"):B(Bg);
            dot.Stroke=unread[id]?Brushes.White:B("#6D8AAA");
            dot.StrokeThickness=1.5;
            Canvas.SetLeft(dot,unread[id]?17:18);
            Canvas.SetTop(dot,unread[id]?-1:18);
        }else{
            ui.Label.Text=names[id]+(waiting==id?" …":"");
            ui.Label.Foreground=B(opened?Ink:Gray);
            dot.Fill=B(unread[id]?"#1478F6":running?"#8097B0":a!=null&&a.Time!=DateTime.MinValue?a.Tone:opened?"#AAB3C0":"#FFFFFF");
            dot.Stroke=B(!unread[id]&&!opened&&(a==null||a.Time==DateTime.MinValue)?"#B1B8C2":"Transparent");
        }
    }
    TextBlock startupGuide;
    void PaintApps(){
        if(held!=null&&held.IsMouseCaptured){refreshAfterDrop=true;return;}
        apps.Children.Clear();startupGuide=null;
        foreach(int i in order){
            int id=i;
            var line=new DockPanel{LastChildFill=true};
            var icon=Mark(id);
            var dot=new Ellipse{Width=8,Height=8,VerticalAlignment=VerticalAlignment.Center,IsHitTestVisible=false};
            var ui=new Launcher{Dot=dot};
            launchers[id]=ui;
            if(!Slim){
                Docked(line,icon,Dock.Left);
                dot.Margin=new Thickness(3,0,1,0);
                Docked(line,dot,Dock.Right);
                ui.Label=Text(names[id],14,Ink,true);
                ui.Label.Margin=new Thickness(12,0,0,0);
                line.Children.Add(ui.Label);
            }else{
                icon.Children.Add(dot);
                line.Children.Add(icon);
            }
            var b=Clicker(line,"",delegate{Switch(id);},new Thickness(Slim?0:10,Slim?7:3,Slim?0:12,Slim?7:3));
            ui.Button=b;
            b.ToolTip=null;
            ToolTipService.SetIsEnabled(b,Slim);
            EnableReorder(b);PrepareOnPress(b,id);b.Margin=new Thickness(0,Slim?2:1,0,Slim?2:1);
            b.PreviewMouseRightButtonUp+=delegate(object sender,MouseButtonEventArgs e){e.Handled=true;Choose(id);};
            apps.Children.Add(b);
            SyncLauncher(id);
        }

        FitLauncherLabels();
        if(!Slim && !preview && !layout.Managed.Any()){
            var guide=startupGuide=Text("点击打开或切换，右键选窗口",12,Gray);
            guide.TextWrapping=TextWrapping.Wrap;guide.TextTrimming=TextTrimming.None;
            guide.Margin=new Thickness(10,9,0,3);apps.Children.Add(guide);
        }
        apps.Children.Add(Rule());
        if(!Slim){
            var section=new DockPanel{Margin=new Thickness(10,0,1,4)};
            if(feed!=null){
                var hide=Clicker(Text("隐藏",12,Gray),"隐藏任务摘要，保留完成提醒",ToggleFeed,new Thickness(8,5,8,5));
                Docked(section,hide,Dock.Right);
                Button count=null;
                count=Clicker(Text("数量",12,Gray),"设置每个应用显示几个最近对话",delegate{ShowRowMenu(count,-1);},new Thickness(8,5,8,5));
                Docked(section,count,Dock.Right);
            }
            section.Children.Add(Text("近期任务",13,Ink,true));apps.Children.Add(section);
        }else{
            apps.Children.Add(PlusButton());
            apps.Children.Add(Tiny("\uE9D9",feed==null?"展开并显示本机任务":"查看近期任务",
                delegate{ToggleWidth();if(feed==null)ToggleFeed();}));
        }
    }
    Activity[] painted=new Activity[0];
    void PaintTasks(){
        taskHeld=null;taskMoving=false;painted=records;
        taskRefreshDeferred=false;ageLabels.Clear();tasks.Children.Clear();if(Slim)return;
        if(feed==null){
            var row=Row();row.Children.Add(Glyph("\uE9D9",Blue,15));var title=Text("显示本机任务",13,Blue,true);title.Margin=new Thickness(8,0,0,0);row.Children.Add(title);
            var open=Clicker(row,"仅在本机读取四个平台的可用记录。Muse 只显示派发到本机的任务和更新提示。",ToggleFeed,new Thickness(10,10,0,10));
            open.Background=B("#EAF2FC");open.Margin=new Thickness(2,9,2,0);tasks.Children.Add(open);
            var caption=Text("蓝点表示有新回复或任务完成，点击对应应用即可清除。显示任务后可查看近 7 天的摘要。",12,Gray);
            caption.TextWrapping=TextWrapping.Wrap;caption.LineHeight=19;caption.Margin=new Thickness(10,9,10,0);tasks.Children.Add(caption);
            return;
        }
        if(records.Length==0){
            var tip=Text(busy?"正在读取…":scanFailed?"记录暂时不可用，稍后重试":"近 7 天没有可显示的任务",12,Gray);
            tip.Margin=new Thickness(10,10,0,0);tasks.Children.Add(tip);return;
        }
        foreach(var item in records){
            var a=item;
            var body=new StackPanel();var cap=new DockPanel();
            var age=Text(a.Age,10.5,Gray);ageLabels.Add(age,a);
            Docked(cap,age,Dock.Right);
            var pair=Row();
            var logo=new Image{Source=pictures[a.App],Width=15,Height=15,Margin=new Thickness(0,0,6,0),VerticalAlignment=VerticalAlignment.Center};
            RenderOptions.SetBitmapScalingMode(logo,BitmapScalingMode.HighQuality);
            pair.Children.Add(logo);pair.Children.Add(Text(feeds[a.App],12,Ink,true));
            var state=Text(a.State,11,a.Tone,true);state.Margin=new Thickness(5,0,0,0);pair.Children.Add(state);cap.Children.Add(pair);body.Children.Add(cap);
            var t=Text(a.Title,13,a.Time==DateTime.MinValue?Gray:Ink,false);t.Margin=new Thickness(0,3,0,0);t.TextWrapping=TextWrapping.NoWrap;t.LineHeight=19;t.MaxHeight=19;body.Children.Add(t);
            if(!string.IsNullOrWhiteSpace(a.Text)){
                var text=Text(a.Text,12.5,Gray);text.TextWrapping=TextWrapping.NoWrap;text.MaxHeight=19;text.LineHeight=19;text.Margin=new Thickness(0,2,0,0);body.Children.Add(text);
            }
            Button btn=null;
            btn=Clicker(body,(a.Link==null?"切换到 ":"打开这个对话：")+names[Math.Max(0,Host(a.App))],delegate{OpenTask(a);},new Thickness(9,4,9,4));
            PrepareOnPress(btn,Math.Max(0,Host(a.App)));
            if(CanCount(a.App))btn.PreviewMouseRightButtonUp+=delegate(object sender,MouseButtonEventArgs e){e.Handled=true;ShowRowMenu(btn,a.App,a);};
            btn.ToolTip=new TextBlock{Text=a.Title+(a.Text==""?"":"\n\n"+a.Text)+(a.Link==null?"\n\n点击切回应用窗口":"\n\n点击打开这个对话")+(a.LogPath==null?"":"，右键查看或交接"),TextWrapping=TextWrapping.Wrap,MaxWidth=330,FontSize=13};
            // One element per task, so that a row moves with its line.
            var row=new StackPanel{Background=Brushes.Transparent};row.Children.Add(btn);
            var edge=Rule();edge.Margin=new Thickness(10,1,10,1);row.Children.Add(edge);
            EnableTaskDrag(btn,row);tasks.Children.Add(row);
        }
    }
#if TEST
    internal UIElement Example(bool narrow,bool activity){
        compact=narrow;selected=0;
        if(activity){unread[4]=true;
            feed=new Feed();records=new[]{
                new Activity(0,DateTime.Now){Title="整理展厅方案的修改意见",State="进行中",Text="正在核对入口和灯光的改动。"},
                new Activity(0,DateTime.Now.AddMinutes(-3)){Title="核对灯具清单",State="已回复",Text="清单已补齐，共 36 项。"},
                new Activity(1,DateTime.Now.AddMinutes(-8)){Title="检查导出的宣传片",State="已回复",Text="片尾有两秒黑屏，需要重导。"},
                new Activity(4,DateTime.Now.AddMinutes(-12)){Title="检查项目交付清单",State="已回复",Text="还有两份附件需要补齐。"},
                new Activity(3,DateTime.Now.AddMinutes(-16)){Title="iPad 操作",State="已完成",Text="Muse · 本机设备任务"}
            };
        }
        Paint();return (UIElement)Content;
        }
#endif
        internal void RestoreForExit() {
            inputPosition.Watch(null);if(!closing)layout.Restore();
    }
}
}
