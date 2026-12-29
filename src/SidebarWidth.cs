using System;
using System.IO;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AIRail {
internal sealed partial class Rail {
    const int NarrowWidth=56,DefaultWidth=256,MinExpanded=160,MaxExpanded=520;
    const int MinWorkspace=540;
    // Every app gets the same rails, so switching never moves the frame.
    // Codex needs the most room and sets the size for all of them.
    // At the user's 125% scaling the Codex project list takes 240 DIPs.
    // Its composer strip drops the project text at 475 CSS px. Reserve
    // room for that list, the strip, its two margins and rounding.
    const int AppWorkspace=848;
    bool autoNarrow,autoFoldFolders;
    bool Slim { get {return compact||autoNarrow;} }
    bool FoldersSmall { get {return folderFolded||autoFoldFolders;} }
    enum OpenPane { None, Apps, Folders }
    struct PaneRequest {
        internal OpenPane Pane;
        internal bool WasFolded;
    }
    PaneRequest manualPane,dragStartPane;
    void RequestPane(OpenPane pane){
        if(manualPane.Pane==pane)return;
        manualPane=new PaneRequest{Pane=pane,WasFolded=pane==OpenPane.Apps?compact:folderFolded};
    }
    bool TogglePane(OpenPane pane,bool close){
        // A narrow window can hide a pane even when its saved mode is wide.
        // Closing it again must restore whichever mode the user actually had.
        bool temporary=plannedLeft>0&&manualPane.Pane==pane&&!manualPane.WasFolded;
        RequestPane(close?OpenPane.None:pane);
        return close&&!temporary;
    }
    int plannedLeft;
    // A compact layout is temporary. Keep both saved preferences independent
    // of what is currently visible, including during an app switch.
    void FitRails(double room){
        int budget=(int)Math.Floor(room)-AppWorkspace;
        int leftMin=compact?NarrowWidth:MinExpanded,rightMin=folderFolded?FoldedFolders:MinFolders;
        if(budget>=leftMin+rightMin||(manualPane.Pane==OpenPane.Apps&&budget>=leftMin+FoldedFolders))
            RequestPane(OpenPane.None);
        bool appsOpen=manualPane.Pane==OpenPane.Apps&&!compact;
        bool foldersOpen=manualPane.Pane==OpenPane.Folders&&!folderFolded;
        autoFoldFolders=!folderFolded&&!foldersOpen&&budget<leftMin+rightMin;
        rightMin=FoldersSmall?FoldedFolders:MinFolders;
        autoNarrow=!compact&&!appsOpen&&budget<leftMin+rightMin;
        leftMin=Slim?NarrowWidth:MinExpanded;
        budget=Math.Max(leftMin+rightMin,budget);
        // Respect an explicit temporary opening. Toggling the pane closed
        // returns to the project-friendly layout, not a new saved preference.
        if(appsOpen||foldersOpen)budget=Math.Max(budget,(int)room-MinWorkspace);
        plannedLeft=Slim?NarrowWidth:Math.Min(preferredWidth,budget-rightMin);
        folderRail.Width=FoldersSmall?FoldedFolders:Math.Min(folderPreferred,budget-plannedLeft);
    }
    int preferredWidth=DefaultWidth;
    bool sizingRail,wasNarrow,edgeMoved;
    int previousWidth;
    double edgeStart,widthAtPress,requestedEdge;
    bool edgePending;
    TextBlock orderHint;
    readonly Grid divider=new Grid {
        Width=7,HorizontalAlignment=HorizontalAlignment.Right,
        Background=Brushes.Transparent,Cursor=Cursors.SizeWE,ForceCursor=true
    };
    readonly Border guideLine=new Border {Width=2,HorizontalAlignment=HorizontalAlignment.Right};
    readonly Border handleMark=new Border {
        Width=3, Height=30,CornerRadius=new CornerRadius(1.5),
        HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Center,
        Margin=new Thickness(0,0,1,0)
    };

    static string WidthPath {
        get {
#if TEST
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"width-test.txt");
#else
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"sidebar-width.txt");
#endif
        }
    }
    static int ExpandedLimit(double room){
        if(room<=0||double.IsNaN(room))return MaxExpanded;
        return (int)Math.Max(MinExpanded,Math.Floor(Math.Min(MaxExpanded,Math.Min(room/2,room-MinWorkspace))));
    }
    int RoomLimit {
        get {
            var host=Content as FrameworkElement;
            return ExpandedLimit(host==null?0:host.ActualWidth-FolderWidth);
        }
    }
    static bool ParseWidth(string text,out int width,out bool narrow){
        width=DefaultWidth;narrow=true;
        string[] parts=text.Trim().Split(' ');
        int n;
        if(parts.Length!=2||!int.TryParse(parts[0],NumberStyles.None,CultureInfo.InvariantCulture,out n)||
           n<MinExpanded||n>MaxExpanded||(parts[1]!="wide"&&parts[1]!="compact"))return false;
        width=n;narrow=parts[1]=="compact";return true;
    }
    void ReadWidth(){
        compact=true;preferredWidth=DefaultWidth;
        try{
            if(File.Exists(WidthPath)&&new FileInfo(WidthPath).Length<80)
                ParseWidth(File.ReadAllText(WidthPath),out preferredWidth,out compact);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    void SaveWidth(){
        if(preview)return;
        try{
            string path=WidthPath,tmp=path+".tmp";
            File.WriteAllText(tmp,preferredWidth.ToString(CultureInfo.InvariantCulture)+(compact?" compact":" wide"));
            if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
        }catch(IOException){Notice("宽度已调整，暂时无法保存");}
         catch(UnauthorizedAccessException){Notice("宽度已调整，项目目录不可写");}
    }
    void ApplyWidth(){
        rail.Width=plannedLeft>0?plannedLeft:compact?NarrowWidth:Math.Min(preferredWidth,RoomLimit);
        FitLauncherLabels();
    }
    void FitLauncherLabels(){
        if(Slim)return;
        bool tight=rail.Width<183;
        if(orderHint!=null)orderHint.Visibility=tight?Visibility.Collapsed:Visibility.Visible;
        int gap=tight?6:12;
        foreach(var item in launchers){
            if(item==null||item.Label==null||item.Label.Margin.Left==gap)continue;
            item.Label.Margin=new Thickness(gap,0,0,0);
            item.Button.Padding=tight?new Thickness(4,3,5,3):new Thickness(10,3,12,3);
        }
    }
    void ShowWidth(int width,bool narrow){
        compact=narrow;preferredWidth=width;
        if(folderRail.Parent!=null)FitFolders();
        ApplyWidth();
        if(ready&&paintedSlim!=Slim)Paint();
    }
    void ColorDivider(){
        bool hot=sizingRail||divider.IsMouseOver;
        guideLine.Background=hot?B(sizingRail?"#2674CE":"#6C9EE0"):Brushes.Transparent;
        handleMark.Background=B(hot?"#2674CE":"#C5CBD3");
    }
    void InstallDivider(Border sidebar){
        ReadWidth();
        var layer=new Grid{ClipToBounds=true};
        layer.Children.Add(sidebar);
        divider.Children.Add(guideLine);divider.Children.Add(handleMark);
        layer.Children.Add(divider);
        rail.Child=layer;
        ApplyWidth();ColorDivider();
        System.Windows.Automation.AutomationProperties.SetName(divider,"调整侧栏宽度");
        divider.ToolTip="左右拖动调整侧栏宽度，双击恢复默认宽度";
        ToolTipService.SetInitialShowDelay(divider,850);
        divider.MouseEnter+=delegate{ColorDivider();};
        divider.MouseLeave+=delegate{ColorDivider();};
        divider.MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e){
            if(closing||preview||sizeMove||held!=null||sizingRail||folderSizing)return;
            e.Handled=true;CancelPage();
            if(e.ClickCount==2){
                RequestPane(OpenPane.Apps);
                ShowWidth(DefaultWidth,false);QueueResize();SaveWidth();return;
            }
            edgeStart=e.GetPosition(rail).X;
            widthAtPress=rail.Width;
            previousWidth=preferredWidth;wasNarrow=compact;dragStartPane=manualPane;
            edgeMoved=edgePending=false;
            if(!divider.CaptureMouse())return;
            sizingRail=true;ToolTipService.SetIsEnabled(divider,false);ColorDivider();
        };
        divider.MouseMove+=delegate(object sender,MouseEventArgs e){
            if(!sizingRail)return;
            if(e.LeftButton!=MouseButtonState.Pressed){FinishWidth(false);return;}
            RequestEdge(e.GetPosition(rail).X);e.Handled=true;
        };
        divider.MouseLeftButtonUp+=delegate(object sender,MouseButtonEventArgs e){
            if(!sizingRail)return;
            RequestEdge(e.GetPosition(rail).X);FinishWidth(true);e.Handled=true;
        };
        divider.LostMouseCapture+=delegate{if(sizingRail)FinishWidth(false);};
    }
    void RequestEdge(double x){
        double delta=x-edgeStart;
        if(!edgeMoved&&Math.Abs(delta)<2)return;
        edgeMoved=true;edgePending=true;
        requestedEdge=widthAtPress+delta;
        QueueResize();
    }
    void ApplyEdge(){
        if(!sizingRail||!edgePending)return;
        edgePending=false;
        if(Math.Abs(requestedEdge-widthAtPress)<2){manualPane=dragStartPane;ShowWidth(previousWidth,wasNarrow);return;}
        // Hysteresis avoids rebuilding both rail modes on tiny mouse movements.
        bool narrow=requestedEdge<(Slim?108:96);
        RequestPane(narrow?OpenPane.None:OpenPane.Apps);
        int width=narrow?previousWidth:(int)Math.Round(Math.Max(MinExpanded,Math.Min(RoomLimit,requestedEdge)));
        ShowWidth(width,narrow);
    }
    void FinishWidth(bool commit){
        if(!sizingRail)return;
        if(commit)ApplyEdge();
        else{manualPane=dragStartPane;ShowWidth(previousWidth,wasNarrow);}
        sizingRail=edgePending=false;
        if(divider.IsMouseCaptured)divider.ReleaseMouseCapture();
        ToolTipService.SetIsEnabled(divider,true);ColorDivider();
        if(commit&&edgeMoved&&(preferredWidth!=previousWidth||compact!=wasNarrow))SaveWidth();
        QueueResize();
    }
    void ToggleWidth(){
        FinishWidth(false);CancelPage();
        ShowWidth(preferredWidth,TogglePane(OpenPane.Apps,!Slim));SaveWidth();QueueResize();
    }
#if TEST
    internal static bool CheckWidth(){
        int n;bool small;
        if(!ParseWidth("297 wide",out n,out small)||small||n!=297)return false;
        if(!ParseWidth("171 compact",out n,out small)||!small||n!=171)return false;
        foreach(string bad in new[]{"","0 wide","999 wide","256 unknown","oops","-100 compact"})
            if(ParseWidth(bad,out n,out small)||n!=DefaultWidth||!small)return false;
        if(ExpandedLimit(840)>300||ExpandedLimit(1480)!=MaxExpanded)return false;
        var w=new Rail(true);
        try {
            w.Example(false,true);w.ready=true;
            var buttons=w.launchers[0].Button;
            w.rail.Width=DefaultWidth;
            w.previousWidth=w.preferredWidth;w.widthAtPress=DefaultWidth;
            w.edgeStart=253;w.sizingRail=true;
            w.RequestEdge(215);w.ApplyEdge();
            if(w.rail.Width!=218||w.launchers[0].Button!=buttons)return false;
            w.RequestEdge(154);w.ApplyEdge();
            if(w.rail.Width!=MinExpanded||w.launchers[4].Label.Margin.Left>6)return false;
            w.RequestEdge(-20);w.ApplyEdge();
            if(!w.compact||w.rail.Width!=NarrowWidth||!w.unread[4])return false;
            w.FinishWidth(false);
            if(w.compact||w.rail.Width!=DefaultWidth)return false;
            w.sizingRail=true;w.RequestEdge(332);w.FinishWidth(true);
            if(w.rail.Width!=335)return false;
            w.ToggleWidth();w.ToggleWidth();
            if(w.compact||w.rail.Width!=335||!w.unread[4])return false;
            // Use the isolated test path, never the user's layout file.
            w.preview=false;w.SaveWidth();
            w.preferredWidth=DefaultWidth;w.compact=true;w.ReadWidth();
            bool persisted=w.preferredWidth==335&&!w.compact;
            w.preferredWidth=DefaultWidth;w.compact=true;w.SaveWidth();
            return persisted;
        }finally{w.Close();}
    }
#endif
}
}
