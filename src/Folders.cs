using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Interop;
using IOPath=System.IO.Path;
using Forms=System.Windows.Forms;

namespace AIRail {
internal sealed partial class Rail : Window {
    // The right pane owns only references to directories. Never run a link,
    // change its target, or move a folder that has been dropped here.
    sealed class Place {
        internal readonly string Name,Dir;
        internal readonly bool Drive;
        internal Place(string name,string dir,bool drive=false){Name=name;Dir=dir;Drive=drive;}
    }
    const int StandardFolders=216,MinFolders=172,MaxFolders=420,FoldedFolders=44;
    readonly Border folderRail=new Border{Background=B(Bg),BorderBrush=B("#E3E6EA"),BorderThickness=new Thickness(1,0,0,0)};
    readonly StackPanel pins=new StackPanel(),volumes=new StackPanel();
    readonly List<Place> favorites=new List<Place>();
    readonly Grid foldersFull=new Grid();
    readonly StackPanel foldersSmall=new StackPanel();
    readonly ScrollViewer directoryScroll=new ScrollViewer{HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    int folderPreferred=StandardFolders;
    bool folderFolded,folderSizing,folderDialog,folderMenu,folderReady,folderReadBlocked;
    bool UsingFolders {get{return folderSizing||folderDialog||folderMenu||MenuOpen;}}
    // A menu closes as soon as another window gets the focus, so the docked
    // one has to wait until every menu of the frame is closed.
    static bool MenuOpen {get{return InputManager.Current.IsInMenuMode;}}
    // The docked window lies above the frame, and so above the dialogs of the
    // frame too once it is clicked. They would seem to have vanished, while
    // the frame does not respond. Any other program may still cover them.
    bool dialogNear;
    int dialogs;
    void ShowAbove(Window dialog){
        dialog.Topmost=true;dialogs++;dialogNear=true;
        var watch=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(120)};
        Action look=delegate{
            var fg=Native.GetForegroundWindow();if(fg==IntPtr.Zero)return;
            bool near=Native.Ours(fg)||layout.Floating.Active&&fg==layout.Current;
            // Coming back from another program the frame has to come along.
            if(near)layout.Floating.OverFrame();
            dialogNear=near;
            if(near==dialog.Topmost)return;
            dialog.Topmost=near;
            if(!near)Native.PutBelow(new System.Windows.Interop.WindowInteropHelper(dialog).Handle,fg);
        };
        watch.Tick+=delegate{look();};
        dialog.ContentRendered+=delegate{dialog.Activate();layout.Floating.OverFrame();watch.Start();};
        dialog.Activated+=delegate{if(watch.IsEnabled)look();};
        dialog.Closed+=async delegate{
            watch.Stop();
            // The frame is activated once more after this.
            await Task.Delay(300);
            if(--dialogs==0)dialogNear=false;
        };
    }
    void OpenMenu(ContextMenu menu){
        menu.Closed+=delegate{
            QueueResize();
            if(taskRefreshDeferred&&!tasks.IsMouseOver&&!closing){taskRefreshDeferred=false;PaintTasks();}
        };
        menu.IsOpen=true;
    }
    double FolderWidth {get{return double.IsNaN(folderRail.Width)?0:folderRail.Width;}}
    int FolderPixels(){return hwnd==IntPtr.Zero?0:(int)Math.Round(FolderWidth*Native.GetDpiForWindow(hwnd)/96.0);}
    static string PinFile {
        get {
#if TEST
            return IOPath.Combine(AppDomain.CurrentDomain.BaseDirectory,"folder-test.txt");
#else
            return IOPath.Combine(AppDomain.CurrentDomain.BaseDirectory,"folder-favorites.txt");
#endif
        }
    }
    static string CleanPath(string value){
        if(string.IsNullOrWhiteSpace(value)||value.IndexOfAny(new[]{'\t','\n','\r','"'})>=0)return null;
        if(!((value.Length>=3&&char.IsLetter(value[0])&&value[1]==':'&&value[2]=='\\')||
             (value.StartsWith(@"\\")&&!value.StartsWith(@"\\.\")&&!value.StartsWith(@"\\?\"))))return null;
        try{
            string path=IOPath.GetFullPath(value);
            return path.Length>IOPath.GetPathRoot(path).Length?path.TrimEnd('\\'):path;
        }catch(Exception){return null;}
    }
    static bool HasPlace(List<Place> list,string path){return list.Any(p=>string.Equals(p.Dir,path,StringComparison.OrdinalIgnoreCase));}
    static void AddPlace(List<Place> list,string name,string dir){
        dir=CleanPath(dir);
        if(dir==null||HasPlace(list,dir))return;
        if(string.IsNullOrWhiteSpace(name))name=IOPath.GetFileName(dir);
        if(string.IsNullOrWhiteSpace(name))name=dir;
        list.Add(new Place(name.Replace('\t',' ').Replace('\n',' ').Replace('\r',' '),dir));
    }
    static string LinkDirectory(string file){
        object shell=null,link=null;
        try{
            if(!File.Exists(file))return null;
            var type=Type.GetTypeFromProgID("WScript.Shell");
            if(type==null)return null;
            shell=Activator.CreateInstance(type);
            link=type.InvokeMember("CreateShortcut",BindingFlags.InvokeMethod,null,shell,new object[]{file});
            return CleanPath(link.GetType().InvokeMember("TargetPath",BindingFlags.GetProperty,null,link,null) as string);
        }catch(Exception){return null;}
        finally{
            if(link!=null&&Marshal.IsComObject(link))Marshal.ReleaseComObject(link);
            if(shell!=null&&Marshal.IsComObject(shell))Marshal.ReleaseComObject(shell);
        }
    }
    static List<Place> ResolvePlaces(IEnumerable<string> items,bool desktop){
        var list=new List<Place>();
        foreach(string path in items){
            try{
                bool shortcut=string.Equals(IOPath.GetExtension(path),".lnk",StringComparison.OrdinalIgnoreCase)&&!Directory.Exists(path);
                string target=shortcut?LinkDirectory(path):CleanPath(path);
                if(target==null||(desktop&&target.StartsWith(@"\\"))||!Directory.Exists(target))continue;
                AddPlace(list,shortcut?IOPath.GetFileNameWithoutExtension(path):IOPath.GetFileName(path),target);
            }catch(Exception){ }
        }
        return list;
    }
    static List<Place> DesktopPlaces(){
        var links=new List<string>();var dirs=new List<string>();
        foreach(var spec in new[]{Environment.SpecialFolder.DesktopDirectory,Environment.SpecialFolder.CommonDesktopDirectory}){
            string root=Environment.GetFolderPath(spec);
            if(string.IsNullOrEmpty(root))continue;
            try{
                foreach(var item in new DirectoryInfo(root).EnumerateFileSystemInfos()){
                    if((item.Attributes&(FileAttributes.Hidden|FileAttributes.System))!=0)continue;
                    if((item.Attributes&FileAttributes.Directory)!=0)dirs.Add(item.FullName);
                    else if(item.Extension.Equals(".lnk",StringComparison.OrdinalIgnoreCase))links.Add(item.FullName);
                }
            }catch(Exception){}
        }
        return ResolvePlaces(links.OrderBy(p=>IOPath.GetFileName(p),StringComparer.CurrentCultureIgnoreCase).Concat(dirs),true);
    }
    static List<Place> Drives(){
        var result=new List<Place>();
        foreach(var drive in DriveInfo.GetDrives()){
            string name="本地磁盘";
            try{
                if(drive.DriveType==DriveType.CDRom)name="光驱";
                else if(drive.DriveType==DriveType.Network)name="网络驱动器";
                else if(drive.DriveType==DriveType.Removable)name="移动设备";
                else if(drive.IsReady&&!string.IsNullOrWhiteSpace(drive.VolumeLabel))name=drive.VolumeLabel.Trim();
            }catch(Exception){}
            result.Add(new Place(name+" ("+drive.Name.Substring(0,2)+")",drive.Name,true));
        }
        return result;
    }
    static List<Place> ChildrenOf(string path,CancellationToken token){
        token.ThrowIfCancellationRequested();
        var list=new List<Place>();
        foreach(var item in new DirectoryInfo(path).EnumerateDirectories()){
            token.ThrowIfCancellationRequested();
            if((item.Attributes&(FileAttributes.Hidden|FileAttributes.System))==0)
                list.Add(new Place(item.Name,item.FullName));
        }
        token.ThrowIfCancellationRequested();
        list.Sort((a,b)=>StringComparer.CurrentCultureIgnoreCase.Compare(a.Name,b.Name));
        return list;
    }
    // Only a genuinely missing file should trigger first-run import.
    // Read the rows independently of the width so one bad setting cannot
    // replace an entire list of custom directories with desktop defaults.
    bool ReadFolders(){
        folderReadBlocked=false;
        try{
            var recovered=new List<Place>();
            int width=StandardFolders;bool fold=false,valid=false;
            using(var file=new FileStream(PinFile,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete))
            using(var reader=new StreamReader(file,new UTF8Encoding(false,true),true)){
                if(file.Length>1024*1024)throw new InvalidDataException();
                string line=reader.ReadLine();
                if(line!=null&&line.IndexOf('\t')<0){
                    string[] options=line.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
                    int n=0;
                    valid=options.Length==2&&int.TryParse(options[0],out n)&&n>=MinFolders&&n<=MaxFolders&&
                          (options[1]=="wide"||options[1]=="compact");
                    if(valid){width=n;fold=options[1]=="compact";}
                    line=reader.ReadLine();
                }
                bool hasRows=false;
                for(;line!=null;line=reader.ReadLine()){
                    if(string.IsNullOrWhiteSpace(line))continue;
                    hasRows=true;
                    int tab=line.IndexOf('\t');
                    if(tab>=0)AddPlace(recovered,line.Substring(0,tab),line.Substring(tab+1));
                }
                if((!valid||hasRows)&&recovered.Count==0)throw new InvalidDataException();
            }
            folderPreferred=width;folderFolded=fold;
            favorites.Clear();favorites.AddRange(recovered);
            return true;
        }catch(FileNotFoundException){return false;}
        catch(Exception ex){
            if(!(ex is IOException||ex is UnauthorizedAccessException||ex is InvalidDataException||ex is DecoderFallbackException))throw;
            folderReadBlocked=true;
            return true;
        }
    }
    void SaveFolders(){
        if(preview||!folderReady||folderReadBlocked)return;
        try{
            var rows=new List<string>{folderPreferred+(folderFolded?" compact":" wide")};
            rows.AddRange(favorites.Select(p=>p.Name+"\t"+p.Dir));
            string tmp=PinFile+".tmp";
            File.WriteAllLines(tmp,rows,new UTF8Encoding(false));
            Disk.Swap(tmp,PinFile);
        }catch(Exception){Notice("文件夹栏设置未能保存");}
    }
    static int FolderLimit(double room,double left){
        if(room<=0||double.IsNaN(room))return MaxFolders;
        return (int)Math.Max(MinFolders,Math.Min(MaxFolders,Math.Floor(room-left-MinWorkspace)));
    }
    void FitFolders(){
        double room=Content is FrameworkElement?((FrameworkElement)Content).ActualWidth:0;
        autoNarrow=autoFoldFolders=false;plannedLeft=0;
        if(room>0)FitRails(room);
        else{
            var l=compact?NarrowWidth:Math.Min(preferredWidth,Math.Max(MinExpanded,room-MinFolders-MinWorkspace));
            folderRail.Width=folderFolded?FoldedFolders:Math.Min(folderPreferred,FolderLimit(room,l));
        }
        foldersFull.Visibility=FoldersSmall?Visibility.Collapsed:Visibility.Visible;
        foldersSmall.Visibility=FoldersSmall?Visibility.Visible:Visibility.Collapsed;
        if(ready&&paintedSlim!=Slim){ApplyWidth();Paint();}
    }
    void ResizeFolders(){
        FitFolders();ApplyWidth();QueueResize();
    }
    void ToggleFolders(){
        folderFolded=TogglePane(OpenPane.Folders,!FoldersSmall);
        ResizeFolders();SaveFolders();
    }
    static UIElement FolderMark(bool drive){
        var group=new DrawingGroup();
        using(var gc=group.Open()){
            if(!drive){
                gc.DrawGeometry(B("#D79523"),null,Geometry.Parse("M1,5 Q1,3 3,3 H8 L10.5,5 H17 Q19,5 19,7 V15 Q19,17 17,17 H3 Q1,17 1,15 Z"));
                gc.DrawRoundedRectangle(B("#FFF1C3"),null,new Rect(2,6,16,8),1,1);
                gc.DrawGeometry(B("#F5B63F"),null,Geometry.Parse("M1,8 Q1,7 2,7 H18 Q19,7 19,8 V15 Q19,17 17,17 H3 Q1,17 1,15 Z"));
                gc.DrawRoundedRectangle(B("#FFD36A"),null,new Rect(1,7,18,1.5),0.65,0.65);
            }else{
                gc.DrawGeometry(B("#94A6B7"),null,Geometry.Parse("M1,11 L3,5 Q3.4,4 5,4 H15 Q16.6,4 17,5 L19,11 V14 H1 Z"));
                gc.DrawRoundedRectangle(B("#657A8F"),null,new Rect(1,10,18,6),1.6,1.6);
                gc.DrawRoundedRectangle(B("#E9F0F6"),null,new Rect(3,12.6,7,1.1),0.4,0.4);
                gc.DrawEllipse(B("#9AF0CD"),null,new Point(16,13),1.05,1.05);
            }
        }
        group.Freeze();
        var pic=new Image{Source=new DrawingImage(group),Width=18,Height=drive?12:14,VerticalAlignment=VerticalAlignment.Center};
        return pic;
    }
    static void HintDelay(Button b){
        ToolTipService.SetInitialShowDelay(b,730);
        ToolTipService.SetBetweenShowDelay(b,0);
    }
    static TextBlock FolderLabel(string text){
        var t=Text(text,13,Ink,false);t.Margin=new Thickness(8,0,0,0);return t;
    }
    static void AddMenu(ContextMenu menu,string caption,Action action,bool enabled=true){
        var m=new MenuItem{Header=caption,IsEnabled=enabled};
        m.Click+=delegate{action();};menu.Items.Add(m);
    }
    ContextMenu FolderMenu(){
        var menu=new ContextMenu{FontSize=13,FontFamily=FontFamily};
        menu.Opened+=delegate{folderMenu=true;};menu.Closed+=delegate{folderMenu=false;};
        return menu;
    }
    static string FolderError(Exception ex){
        return ex is UnauthorizedAccessException?"没有访问权限":ex is DirectoryNotFoundException?"文件夹不存在":"位置暂不可用";
    }
    // Without the trailing separator the shell also tries dir+".exe", ".cmd"
    // and so on, and runs a sibling file instead of opening the folder.
    internal static ProcessStartInfo FolderStart(string dir){
        return new ProcessStartInfo(dir.TrimEnd('\\')+"\\"){Verb="open",UseShellExecute=true};
    }
    async void OpenPlace(Place place){
        try{
            if(place==null){
                using(var proc=Process.Start(new ProcessStartInfo(IOPath.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"shell:MyComputerFolder"){UseShellExecute=true})){}
                return;
            }
            string dir=CleanPath(place.Dir);
            if(dir==null||!await Task.Run(()=>Directory.Exists(dir))){Notice("文件夹不存在或暂时无法访问");return;}
            if(closing)return;
            using(var proc=Process.Start(FolderStart(dir))){}
        }catch(Exception){Notice("未能打开文件夹，请检查路径");}
    }
    // Route through the installed Codex handler. Passing only the local path
    // opens a draft; this never creates a prompt or writes Codex's settings.
    internal static string ProjectLink(string directory){
        var path=CleanPath(directory);
        if(path==null||path.StartsWith(@"\\")||path.Length<=3||path.Length>32766)return null;
        try{return "codex://new?path="+Uri.EscapeDataString(path);}
        catch(UriFormatException){return null;}
    }
    async void ProjectChat(Place place){
        var link=ProjectLink(place.Dir);
        if(link==null)return;
        CancelPage();
        int ticket=pageVersion;
        bool present=await Task.Run(()=>Directory.Exists(place.Dir));
        if(closing||ticket!=pageVersion||WindowState==WindowState.Minimized)return;
        if(!present){Notice("文件夹不存在或暂时无法访问");return;}
        OpenLink(0,link,"已请求在 "+place.Name+" 新建 Codex 聊天","未能打开 Codex 项目，请检查本机 Codex 是否可用");
    }
    // Show the app first, then let it go to the page that the link names.
    void OpenLink(int app,string link,string done,string failed){
        Func<bool> open=delegate{
            try{
                using(var request=Process.Start(new ProcessStartInfo(link){UseShellExecute=true})){ }
                Notice(done);
                return true;
            }catch(Exception){Notice(failed);return false;}
        };
        var target=Find(app);
        if(!CanSelectAfterWait(target))return;
        if(target!=null&&target.Platform==app&&Native.Supported(target)){
            Switch(app,()=>open());
        }else{
            // A protocol launch can also start the app. Do not issue a second
            // generic launch, which could replace the page asked for.
            if(open()&&target==null)TrackLaunch(app);
        }
    }
    async void OpenTask(Activity task){
        if(task.App==Claude){OpenEditorTask(task);return;}
        string link=task.Link;
        if(link==null){Switch(task.App);return;}
        if(Find(task.App)==null){
            // An app that is still closing must not be revived by its link.
            int ticket=pageVersion;
            bool leaving=await Task.Run(()=>Native.Guard.AppClosing(task.App));
            if(closing||ticket!=pageVersion)return;
            if(leaving){Switch(task.App);return;}
        }
        OpenLink(task.App,link,"","未能打开这个对话，请在 "+names[task.App]+" 里查找");
    }
    void UpdateFavorites(){
        RenderPins();SaveFolders();
    }
    readonly Border pinLine=new Border{Height=2,VerticalAlignment=VerticalAlignment.Top,
        Background=B("#2674CE"),Visibility=Visibility.Hidden,IsHitTestVisible=false};
    Place draggedPin;
    Button pinButton;
    static int PinOffset(int from,int slot){
        return slot<0||from<0?0:slot-from-(slot>from?1:0);
    }
    int ShowPinSlot(Point pt){
        pinLine.Visibility=Visibility.Hidden;
        if(pt.X<0||pt.X>pins.ActualWidth||pt.Y< -8||pt.Y>pins.ActualHeight+8||
            !new Rect(directoryScroll.RenderSize).Contains(pins.TranslatePoint(pt,directoryScroll)))return -1;
        int slot=0;
        double edge=0;
        foreach(FrameworkElement branch in pins.Children){
            double top=branch.TranslatePoint(new Point(),pins).Y;
            if(pt.Y<top+Math.Min(33,branch.ActualHeight)/2){edge=top;break;}
            edge=top+branch.ActualHeight;slot++;
        }
        pinLine.RenderTransform=new TranslateTransform(0,Math.Max(0,edge-1));
        pinLine.Visibility=Visibility.Visible;
        return slot;
    }
    void EndPinDrag(int slot){
        if(draggedPin==null)return;
        var item=draggedPin;draggedPin=null;
        pinButton.Opacity=1;pinButton=null;
        pinLine.Visibility=Visibility.Hidden;pins.Cursor=null;
        if(pins.IsMouseCaptured)pins.ReleaseMouseCapture();
        int offset=PinOffset(favorites.IndexOf(item),slot);
        // ChangeFavorite uses zero for removal.
        if(offset!=0&&!closing)ChangeFavorite(item,offset);
    }
    void EnablePinDrag(Button button,Place item){
        Point start=new Point();
        button.PreviewMouseLeftButtonDown+=(s,e)=>{start=e.GetPosition(pins);};
        button.PreviewMouseMove+=(s,e)=>{
            if(!button.IsMouseCaptured||e.LeftButton!=MouseButtonState.Pressed||favorites.Count<2||preview)return;
            Point pt=e.GetPosition(pins);
            if(Math.Abs(pt.Y-start.Y)<SystemParameters.MinimumVerticalDragDistance)return;
            // Transfer capture so the button cannot fire Click on release.
            if(!pins.CaptureMouse())return;
            draggedPin=item;pinButton=button;button.Opacity=.45;
            pins.Cursor=Cursors.SizeNS;ShowPinSlot(pt);e.Handled=true;
        };
    }
    void ChangeFavorite(Place place,int offset){
        if(!CanEditPins())return;
        int index=favorites.IndexOf(place);
        if(index<0)return;
        if(offset==0)favorites.RemoveAt(index);
        else if(index+offset>=0&&index+offset<favorites.Count){
            favorites.RemoveAt(index);favorites.Insert(index+offset,place);
        }
        UpdateFavorites();
    }
    void PinItems(IEnumerable<Place> paths){
        if(!CanEditPins())return;
        int before=favorites.Count;
        foreach(var p in paths)AddPlace(favorites,p.Name,p.Dir);
        if(before==favorites.Count){Notice("请选取尚未添加的文件夹");return;}
        if(FoldersSmall){RequestPane(OpenPane.Folders);folderFolded=false;ResizeFolders();}
        UpdateFavorites();directoryScroll.ScrollToTop();
    }
    sealed class PickerOwner:Forms.IWin32Window {
        public IntPtr Handle{get;private set;}
        internal PickerOwner(IntPtr h){Handle=h;}
    }
    void ChooseFolder(){
        if(folderDialog||!CanEditPins())return;
        folderDialog=true;
        try{
            using(var d=new Forms.FolderBrowserDialog{Description="选择要放到常用区的文件夹",ShowNewFolderButton=false}){
                if(d.ShowDialog(new PickerOwner(hwnd))==Forms.DialogResult.OK)
                    PinItems(new[]{new Place("",d.SelectedPath)});
            }
        }catch(Exception){Notice("可将文件夹直接拖入右栏");}
        finally{folderDialog=false;}
    }
    bool CanEditPins(){
        if(folderReady&&!folderReadBlocked)return true;
        Notice(folderReadBlocked?"常用目录暂时无法读取，请点右栏刷新":"正在读取常用目录");
        return false;
    }
    static DragDropEffects FolderDropEffect(DragDropEffects allowed){
        return (allowed&DragDropEffects.Link)!=0?DragDropEffects.Link:allowed&DragDropEffects.Copy;
    }
    async void DropFolders(object sender,DragEventArgs e){
        e.Handled=true;e.Effects=DragDropEffects.None;
        if(!CanEditPins())return;
        try{
            var items=e.Data.GetData(DataFormats.FileDrop) as string[];
            if(items==null||items.Length==0)return;
            // The source must never interpret a pin as a file move.
            e.Effects=FolderDropEffect(e.AllowedEffects);
            if(e.Effects==DragDropEffects.None)return;
            var list=await Task.Run(()=>ResolvePlaces(items,false));
            if(closing)return;
            if(list.Count==0)Notice("请拖入文件夹或指向文件夹的快捷方式");
            else PinItems(list);
        }catch(Exception){if(!closing)Notice("未能读取拖入的文件夹");}
    }
    sealed class FolderBranch:StackPanel {
        internal Action Refresh,Cancel;
        internal readonly StackPanel Nested=new StackPanel{Visibility=Visibility.Collapsed};
    }
    static void ClearBranches(StackPanel area){
        foreach(var node in area.Children.OfType<FolderBranch>())node.Cancel();
        area.Children.Clear();
    }
    void RenderChildren(StackPanel area,List<Place> items,int level,int start,bool drives=false){
        // Refresh only the branches the user has already expanded. Keep the
        // previous page visible until its replacement is ready.
        int end=start;
        if(start==0){
            var reuse=new Dictionary<string,FolderBranch>(StringComparer.OrdinalIgnoreCase);
            foreach(var node in area.Children.OfType<FolderBranch>())reuse[((Place)node.Tag).Dir]=node;
            var previous=area.Children.OfType<Button>().FirstOrDefault();
            int loaded=previous==null?Math.Max(1,(reuse.Count+39)/40)*40:(int)previous.Tag;
            end=drives?items.Count:Math.Min(items.Count,loaded);
            area.Children.Clear();
            // Insertions can push expanded folders past the page boundary.
            // Keep just those branches, without creating all intervening rows.
            int expanded=0;
            for(int i=0;i<items.Count;i++){
                if(i==end)expanded=reuse.Values.Count(n=>n.Nested.Visibility==Visibility.Visible);
                if(i>=end&&expanded==0)break;
                var item=items[i];
                FolderBranch node;
                bool same=reuse.TryGetValue(item.Dir,out node)&&((Place)node.Tag).Name==item.Name;
                if(i>=end){
                    if(!same||node.Nested.Visibility!=Visibility.Visible)continue;
                    expanded--;
                }
                if(same){
                    reuse.Remove(item.Dir);area.Children.Add(node);node.Refresh();
                }else area.Children.Add(FolderNode(item,level,false));
            }
            foreach(var removed in reuse.Values)removed.Cancel();
        }else{
            // Fill the gaps in sort order. An expanded branch kept above
            // is already rendered and does not consume another page slot.
            for(int added=0;end<items.Count&&added<40;end++){
                if(end<area.Children.Count&&string.Equals(((Place)((FolderBranch)area.Children[end]).Tag).Dir,
                    items[end].Dir,StringComparison.OrdinalIgnoreCase))continue;
                area.Children.Insert(end,FolderNode(items[end],level,false));added++;
            }
        }
        if(area.Children.Count<items.Count){
            Button more=null;
            more=Clicker(Text("显示更多  ·  还有 "+(items.Count-area.Children.Count)+" 项",12,Blue,false),"继续显示文件夹",delegate{
                if(!area.Children.Contains(more))return;
                area.Children.Remove(more);RenderChildren(area,items,level,end);
            },new Thickness(24,7,4,7));
            more.Tag=end;
            area.Children.Add(more);
        }
    }
    static TextBlock FolderNote(string label,int level){
        var t=Text(label,12,Gray);t.Margin=new Thickness(28+Math.Min(level,3)*10,4,4,6);return t;
    }
    FolderBranch FolderNode(Place place,int level,bool pinned){
        var group=new FolderBranch{Tag=place};
        var row=new DockPanel{Height=33,Margin=new Thickness(Math.Min(4,level)*11,0,0,0)};
        var nested=group.Nested;
        var arrow=Glyph("\uE76C","#7A8695",10);
        arrow.HorizontalAlignment=HorizontalAlignment.Center;
        CancellationTokenSource pending=null;
        group.Cancel=delegate{
            if(pending!=null){pending.Cancel();pending=null;}
            ClearBranches(nested);
        };
        Button expand=null;
        group.Refresh=async delegate{
            if(nested.Visibility!=Visibility.Visible||closing)return;
            if(pending!=null)pending.Cancel();
            var request=pending=new CancellationTokenSource();
            var token=request.Token;
            try{
                var scan=Task.Run(()=>ChildrenOf(place.Dir,token),token);
                if(nested.Children.Count==0&&await Task.WhenAny(scan,Task.Delay(150,token))!=scan&&!token.IsCancellationRequested&&!closing)
                    nested.Children.Add(FolderNote("正在读取…",level));
                var result=await scan;
                if(token.IsCancellationRequested||closing)return;
                RenderChildren(nested,result,level+1,0);
                if(result.Count==0)nested.Children.Add(FolderNote("没有子文件夹",level));
            }catch(Exception ex){
                if(!token.IsCancellationRequested&&!closing){
                    ClearBranches(nested);nested.Children.Add(FolderNote(FolderError(ex),level));
                }
            }finally{
                if(pending==request)pending=null;
                request.Dispose();
            }
        };
        Action toggle=delegate{
            bool open=nested.Visibility!=Visibility.Visible;
            nested.Visibility=open?Visibility.Visible:Visibility.Collapsed;
            arrow.Text=open?"\uE70D":"\uE76C";
            string action=(open?"收起 ":"展开 ")+place.Name;
            System.Windows.Automation.AutomationProperties.SetName(expand,action);
            expand.ToolTip=action;
            if(open)group.Refresh();else group.Cancel();
        };
        expand=Clicker(arrow,"展开 "+place.Name,toggle,new Thickness(0));
        HintDelay(expand);expand.Width=22;Docked(row,expand,Dock.Left);
        var content=new DockPanel();
        Docked(content,FolderMark(place.Drive),Dock.Left);content.Children.Add(FolderLabel(place.Name));
        var openFolder=Clicker(content,"打开 "+place.Name,()=>OpenPlace(place),new Thickness(4,0,5,0));
        openFolder.ToolTip=place.Dir;HintDelay(openFolder);
        row.Children.Add(openFolder);
        var menu=FolderMenu();
        AddMenu(menu,"打开文件夹",()=>OpenPlace(place));
        if(!place.Drive&&!place.Dir.StartsWith(@"\\")&&place.Dir.Length>3){
            var chat=new MenuItem{Header="在此新建 Codex 聊天",ToolTip=place.Dir};
            chat.Click+=delegate{ProjectChat(place);};
            menu.Items.Add(chat);
        }
        AddMenu(menu,"展开 / 收起",toggle);
        menu.Items.Add(new Separator());
        if(pinned){
            EnablePinDrag(openFolder,place);
            var up=new MenuItem{Header="上移"};var down=new MenuItem{Header="下移"};
            up.Click+=delegate{ChangeFavorite(place,-1);};
            down.Click+=delegate{ChangeFavorite(place,1);};
            menu.Opened+=delegate{
                int pos=favorites.IndexOf(place);
                up.IsEnabled=pos>0;down.IsEnabled=pos>=0&&pos+1<favorites.Count;
            };
            menu.Items.Add(up);menu.Items.Add(down);
            AddMenu(menu,"从常用中移除",()=>ChangeFavorite(place,0));
        }else{
            var pin=new MenuItem{Header="添加到常用"};
            pin.Click+=delegate{PinItems(new[]{place});};
            menu.Opened+=delegate{pin.IsEnabled=!HasPlace(favorites,place.Dir);};
            menu.Items.Add(pin);
        }
        row.ContextMenu=menu;
        group.Children.Add(row);group.Children.Add(nested);return group;
    }
    void RenderPins(){
        // Reuse unchanged branches, including their expansion state,
        // already loaded children and the current "show more" page.
        for(int i=pins.Children.Count-1;i>=0;i--){
            var item=((FrameworkElement)pins.Children[i]).Tag as Place;
            if(item==null||!favorites.Contains(item)){
                var branch=pins.Children[i] as FolderBranch;
                if(branch!=null)branch.Cancel();
                pins.Children.RemoveAt(i);
            }
        }
        for(int i=0;i<favorites.Count;i++){
            var item=favorites[i];
            int j=i;
            while(j<pins.Children.Count&&((FrameworkElement)pins.Children[j]).Tag!=item)j++;
            if(j==i&&j<pins.Children.Count)continue;
            if(j==pins.Children.Count)pins.Children.Insert(i,FolderNode(item,0,true));
            else{
                var node=pins.Children[j];pins.Children.RemoveAt(j);pins.Children.Insert(i,node);
            }
        }
        if(favorites.Count==0){
            var note=Text(folderReadBlocked?"常用目录暂不可读，请点上方刷新":folderReady?"拖入文件夹或快捷方式":"正在读取常用目录…",12,Gray);
            note.TextWrapping=TextWrapping.Wrap;note.Margin=new Thickness(12,7,9,9);
            pins.Children.Add(note);
        }
    }
    void RenderVolumes(IEnumerable<Place> all){
        RenderChildren(volumes,all.ToList(),0,0,true);
        if(volumes.Children.Count==0)volumes.Children.Add(FolderNote("暂无可用磁盘",0));
    }
    bool loadingVolumes;
    async void RefreshFolders(){
        if(loadingVolumes||closing)return;
        loadingVolumes=true;
        try{
            if(folderReadBlocked){
                folderReady=ReadFolders();
                ResizeFolders();RenderPins();
            }
            if(!folderReady){
                var items=await Task.Run(()=>DesktopPlaces());
                if(closing)return;
                foreach(var p in items)AddPlace(favorites,p.Name,p.Dir);
                folderReady=true;UpdateFavorites();
            }
            foreach(var pin in pins.Children.OfType<FolderBranch>())pin.Refresh();
            var list=await Task.Run(()=>Drives());
            if(!closing)RenderVolumes(list);
        }catch(Exception){if(!closing)Notice("未能刷新文件夹，请稍后重试");}
        finally{loadingVolumes=false;}
    }
    static Canvas FolderPanelIcon(){
        var side=new Canvas{Width=18,Height=16,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        side.Children.Add(new System.Windows.Shapes.Rectangle{Width=18,Height=16,RadiusX=3,RadiusY=3,Stroke=B(Gray),StrokeThickness=1.35});
        side.Children.Add(new System.Windows.Shapes.Line{X1=12,Y1=1,X2=12,Y2=15,Stroke=B(Gray),StrokeThickness=1.35});
        return side;
    }
    void InstallFolders(DockPanel outer){
        folderReady=ReadFolders();
        var root=new Grid();
        folderRail.Child=root;root.Children.Add(foldersFull);root.Children.Add(foldersSmall);
        Docked(outer,folderRail,Dock.Right);
        var main=new DockPanel{Margin=new Thickness(7,8,6,8)};
        foldersFull.Children.Add(main);
        var bar=new DockPanel{Height=34,Margin=new Thickness(5,1,2,8)};
        Docked(main,bar,Dock.Top);
        var fold=Clicker(FolderPanelIcon(),"收起文件夹栏",ToggleFolders,new Thickness(5));fold.Width=30;
        Docked(bar,fold,Dock.Right);
        Docked(bar,Tiny("\uE72C","刷新文件夹",RefreshFolders),Dock.Right);
        var title=Text("文件夹",14,Ink,true);title.Margin=new Thickness(5,0,0,0);
        bar.Children.Add(title);
        var content=new StackPanel();
        directoryScroll.Content=content;main.Children.Add(directoryScroll);
        var section=new DockPanel{Height=30,Margin=new Thickness(10,0,2,3)};
        var add=Tiny("\uE710","添加常用文件夹",ChooseFolder);
        var menu=FolderMenu();
        AddMenu(menu,"添加文件夹…",ChooseFolder);
        AddMenu(menu,"从桌面补充文件夹",async delegate{
            if(!CanEditPins())return;
            try{
                var list=await Task.Run(()=>DesktopPlaces());if(!closing)PinItems(list);
            }catch(Exception){if(!closing)Notice("未能读取桌面文件夹");}
        });
        add.ContextMenu=menu;
        Docked(section,add,Dock.Right);
        section.Children.Add(Text("常用",12,Gray,true));
        var pinArea=new Grid();
        pinArea.Children.Add(pins);pinArea.Children.Add(pinLine);
        content.Children.Add(section);content.Children.Add(pinArea);
        pins.MouseMove+=(s,e)=>{
            if(draggedPin==null)return;
            if(e.LeftButton!=MouseButtonState.Pressed){EndPinDrag(-1);return;}
            ShowPinSlot(e.GetPosition(pins));
            double y=e.GetPosition(directoryScroll).Y;
            if(y<16)directoryScroll.LineUp();
            else if(y>directoryScroll.ActualHeight-16)directoryScroll.LineDown();
        };
        pins.MouseLeftButtonUp+=(s,e)=>{
            if(draggedPin==null)return;
            EndPinDrag(ShowPinSlot(e.GetPosition(pins)));e.Handled=true;
        };
        pins.LostMouseCapture+=(s,e)=>{if(e.OriginalSource==pins)EndPinDrag(-1);};
        content.Children.Add(Rule());
        var computer=new DockPanel{Height=34,Margin=new Thickness(0,0,2,2)};
        Docked(computer,Tiny("\uE8A7","打开此电脑",()=>OpenPlace(null)),Dock.Right);
        var pcBody=Row();
        var pcArrow=Glyph("\uE70D",Gray,10);
        pcArrow.Width=22;pcArrow.TextAlignment=TextAlignment.Center;
        pcBody.Children.Add(pcArrow);
        var pc=Glyph("\uE7F4","#4C769B",17);pc.Margin=new Thickness(4,0,9,0);pcBody.Children.Add(pc);
        pcBody.Children.Add(Text("此电脑",13,Ink,true));
        var toggle=Clicker(pcBody,"此电脑",delegate{
            bool show=volumes.Visibility!=Visibility.Visible;
            volumes.Visibility=show?Visibility.Visible:Visibility.Collapsed;
            pcArrow.Text=show?"\uE70D":"\uE76C";
        },new Thickness(0));
        toggle.ToolTip=null;computer.Children.Add(toggle);
        content.Children.Add(computer);content.Children.Add(volumes);
        foldersSmall.Margin=new Thickness(0,9,0,0);
        var showPane=Clicker(FolderPanelIcon(),"展开文件夹栏",ToggleFolders,new Thickness(5));showPane.Width=30;
        showPane.Height=34;foldersSmall.Children.Add(showPane);
        var openPc=Tiny("\uE7F4","打开此电脑",()=>OpenPlace(null));openPc.Margin=new Thickness(0,5,0,0);
        foldersSmall.Children.Add(openPc);
        InstallFolderDivider(root);
        folderRail.AllowDrop=true;
        DragEventHandler accept=delegate(object sender,DragEventArgs e){
            e.Effects=DragDropEffects.None;
            try{
                if(folderReady&&!folderReadBlocked&&e.Data.GetDataPresent(DataFormats.FileDrop))e.Effects=FolderDropEffect(e.AllowedEffects);
            }catch(COMException){}
            e.Handled=true;
        };
        folderRail.PreviewDragEnter+=accept;folderRail.PreviewDragOver+=accept;
        folderRail.PreviewDrop+=DropFolders;
        FitFolders();RenderPins();
    }
    Border folderGrip;
    int folderBefore;
    double folderOrigin,folderStartWidth,folderRequested;
    bool folderWasFolded,folderMoved,folderPending;
    void StartFolderDrag(double start){
        folderBefore=folderPreferred;folderWasFolded=folderFolded;dragStartPane=manualPane;
        folderStartWidth=FolderWidth;folderOrigin=start;
        folderMoved=folderPending=false;folderSizing=true;
    }
    void RequestFolderWidth(double x){
        if(!folderSizing)return;
        double delta=folderOrigin-x;
        if(!folderMoved&&Math.Abs(delta)<2)return;
        folderMoved=folderPending=true;folderRequested=folderStartWidth+delta;
        QueueResize();
    }
    void ApplyFolderEdge(){
        if(!folderSizing||!folderPending)return;
        folderPending=false;
        if(Math.Abs(folderRequested-folderStartWidth)<2){
            folderPreferred=folderBefore;folderFolded=folderWasFolded;manualPane=dragStartPane;
        }else{
            bool fold=folderRequested<(FoldersSmall?112:94);
            RequestPane(fold?OpenPane.None:OpenPane.Folders);
            folderFolded=fold;
            int limit=FolderLimit(((FrameworkElement)Content).ActualWidth,rail.Width);
            folderPreferred=folderFolded?folderBefore:(int)Math.Round(Math.Max(MinFolders,Math.Min(limit,folderRequested)));
        }
        FitFolders();ApplyWidth();
    }
    void FinishFolderDrag(bool commit){
        if(!folderSizing)return;
        if(commit)ApplyFolderEdge();
        else{
            folderPreferred=folderBefore;folderFolded=folderWasFolded;manualPane=dragStartPane;
            FitFolders();ApplyWidth();
        }
        folderSizing=folderPending=false;
        if(folderGrip!=null){
            if(folderGrip.IsMouseCaptured)folderGrip.ReleaseMouseCapture();
            ToolTipService.SetIsEnabled(folderGrip,true);
            ((Border)folderGrip.Child).Background=B(folderGrip.IsMouseOver?"#6C9EE0":"#C5CBD3");
        }
        if(commit&&folderMoved&&(folderBefore!=folderPreferred||folderWasFolded!=folderFolded))SaveFolders();
        QueueResize();
    }
    void InstallFolderDivider(Grid root){
        var grip=folderGrip=new Border{Width=7,HorizontalAlignment=HorizontalAlignment.Left,Background=Brushes.Transparent,Cursor=Cursors.SizeWE,ToolTip="拖动调整文件夹栏宽度，双击恢复默认宽度"};
        var line=new Border{Width=3,Height=30,Background=B("#C5CBD3"),CornerRadius=new CornerRadius(1.5),HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(1,0,0,0)};
        System.Windows.Automation.AutomationProperties.SetName(grip,"调整文件夹栏宽度");
        ToolTipService.SetInitialShowDelay(grip,800);
        grip.Child=line;root.Children.Add(grip);
        grip.MouseEnter+=delegate{if(!folderSizing)line.Background=B("#6C9EE0");};
        grip.MouseLeave+=delegate{if(!folderSizing)line.Background=B("#C5CBD3");};
        grip.MouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e){
            if(preview||closing||sizeMove||sizingRail||folderSizing||held!=null)return;
            CancelPage();e.Handled=true;
            if(e.ClickCount==2){RequestPane(OpenPane.Folders);folderPreferred=StandardFolders;folderFolded=false;ResizeFolders();SaveFolders();return;}
            double start=e.GetPosition(this).X;
            if(!grip.CaptureMouse())return;
            StartFolderDrag(start);line.Background=B("#2674CE");ToolTipService.SetIsEnabled(grip,false);
        };
        grip.MouseMove+=delegate(object sender,MouseEventArgs e){
            if(!folderSizing)return;
            if(e.LeftButton!=MouseButtonState.Pressed){FinishFolderDrag(false);return;}
            RequestFolderWidth(e.GetPosition(this).X);e.Handled=true;
        };
        grip.MouseLeftButtonUp+=delegate(object sender,MouseButtonEventArgs e){
            if(!folderSizing)return;
            RequestFolderWidth(e.GetPosition(this).X);FinishFolderDrag(true);e.Handled=true;
        };
        grip.LostMouseCapture+=delegate{FinishFolderDrag(false);};
    }
#if TEST
    internal static void CheckFolderRegressions(Action<bool,string> check){
        var w=new Rail(true);
        bool existed=File.Exists(PinFile);
        var previous=existed?File.ReadAllBytes(PinFile):null;
        try{
            // An invalid size must not reset the user's folder list.
            File.WriteAllLines(PinFile,new[]{"999 wide","Custom\tG:\\work","Broken\t..\\test","Custom2\tG:\\work\\assets"});
            bool loaded=w.ReadFolders();
            check(loaded&&w.favorites.Count==2&&w.favorites[0].Name=="Custom"&&w.folderPreferred==StandardFolders,"recover valid pins after a bad width");
            w.favorites.Clear();
            File.WriteAllText(PinFile,"252 wide\r\n");
            check(w.ReadFolders()&&w.favorites.Count==0,"empty favorites stay empty");
            using(var heldFile=File.Open(PinFile,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
                check(w.ReadFolders()&&w.folderReadBlocked,"unreadable preferences are not a new profile");
            }
            var preserved=File.ReadAllText(PinFile);
            w.preview=false;w.folderReady=true;w.folderPreferred=400;w.SaveFolders();w.preview=true;
            check(File.ReadAllText(PinFile)==preserved&&w.ReadFolders()&&!w.folderReadBlocked&&w.folderPreferred==252,
                "blocked profile is untouched and can be reloaded");
            w.folderReady=true;
            w.favorites.Clear();AddPlace(w.favorites,"A",@"G:\one");AddPlace(w.favorites,"B",@"G:\two");
            w.RenderPins();
            var keep=w.pins.Children[0];
            check(PinOffset(0,3)==2&&PinOffset(2,0)==-2&&PinOffset(1,1)==0&&
                PinOffset(1,2)==0&&PinOffset(1,-1)==0,"pin drag insertion slots and cancellation");
            w.draggedPin=w.favorites[1];w.pinButton=new Button();w.EndPinDrag(0);
            check(w.pins.Children[1]==keep,"moving another pin preserves expanded branches");
            w.ChangeFavorite(w.favorites[0],0);
            check(w.pins.Children[0]==keep,"removing another pin preserves expanded branches");
            var drive=new Place("Test (G:)",@"G:\",true);
            w.RenderVolumes(new[]{drive});
            var volume=(FolderBranch)w.volumes.Children[0];
            string root=Directory.GetParent(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\')).FullName;
            var project=new Place(IOPath.GetFileName(root),root);
            var parent=w.FolderNode(new Place("projects",IOPath.GetDirectoryName(root)),0,true);
            var children=(StackPanel)parent.Children[1];
            w.RenderChildren(children,new List<Place>{project},1,0);
            Func<FolderBranch,MenuItem> projectMenu=branch=>((DockPanel)branch.Children[0]).ContextMenu.Items.OfType<MenuItem>()
                .SingleOrDefault(x=>(string)x.Header=="在此新建 Codex 聊天");
            var child=projectMenu((FolderBranch)children.Children[0]);
            check(child!=null&&(string)child.ToolTip==root&&(string)projectMenu(parent).ToolTip==IOPath.GetDirectoryName(root),
                "project and parent context menus use distinct local directories");
            check(projectMenu(volume)==null&&projectMenu(w.FolderNode(new Place("share",@"\\example\share"),0,true))==null,
                "drive roots and network shares do not expose project chat");
            int reloads=0,stops=0;
            volume.Refresh=delegate{reloads++;};
            volume.Cancel=delegate{stops++;};
            w.RenderVolumes(new[]{new Place(drive.Name,drive.Dir,true)});
            check(w.volumes.Children[0]==volume&&reloads==1&&stops==0,"reloading disks keeps and refreshes the existing branch");
            w.RenderVolumes(new Place[0]);
            check(stops==1&&w.volumes.Children[0] is TextBlock,"removing a drive stops its pending scans");
            var level=new StackPanel();
            var rows=Enumerable.Range(0,42).Select(i=>new Place("Item "+i,@"G:\item"+i)).ToList();
            w.RenderChildren(level,rows,1,0);
            check(level.Children.Count==41&&level.Children[40] is Button,"large directories render one page at a time");
            ((Button)level.Children[40]).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            var last=level.Children[41];
            rows.RemoveAt(0);rows.Add(new Place("New",@"G:\new"));
            w.RenderChildren(level,rows,1,0);
            check(level.Children.Count==42&&level.Children[40]==last&&((FrameworkElement)level.Children[41]).Tag==rows[41],
                "manual refresh preserves loaded pages and reflects changed children");
            var boundary=new StackPanel();
            w.RenderChildren(boundary,rows,1,0);
            var expanded=(FolderBranch)boundary.Children[39];
            int refreshed=0,cancelled=0;
            expanded.Nested.Visibility=Visibility.Visible;
            expanded.Refresh=delegate{refreshed++;};
            expanded.Cancel=delegate{cancelled++;};
            rows.Insert(0,new Place("First",@"G:\first"));
            w.RenderChildren(boundary,rows,1,0);
            check(boundary.Children.Count==42&&boundary.Children[40]==expanded&&refreshed==1&&cancelled==0,
                "an expanded last row survives insertion across the page boundary");
            rows.InsertRange(0,Enumerable.Range(0,200).Select(i=>new Place("Added "+i,@"G:\added"+i)));
            w.RenderChildren(boundary,rows,1,0);w.RenderChildren(boundary,rows,1,0);
            check(boundary.Children.Count==42&&boundary.Children[40]==expanded&&refreshed==3&&cancelled==0,
                "refresh keeps distant expanded folders without rendering intervening pages");
            rows.RemoveRange(0,200);
            w.RenderChildren(boundary,rows,1,0);
            ((Button)boundary.Children[41]).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            check(boundary.Children.Count==43&&boundary.Children[40]==expanded&&cancelled==0&&
                boundary.Children.OfType<FolderBranch>().Select(n=>((Place)n.Tag).Dir).SequenceEqual(rows.Select(p=>p.Dir)),
                "show more merges retained folders in order without duplicates");
            bool stopped=false;
            try{ChildrenOf("invalid",new CancellationToken(true));}catch(OperationCanceledException){stopped=true;}
            check(stopped,"a cancelled scan does not touch the directory");
            var host=new Grid();w.Content=host;host.Children.Add(w.folderRail);
            host.Measure(new Size(1480,680));host.Arrange(new Rect(0,0,1480,680));
            w.folderPreferred=350;w.folderFolded=false;w.compact=true;w.preferredWidth=260;
            w.FitFolders();w.ApplyWidth();w.ShowWidth(260,false);
            check(host.ActualWidth-w.rail.Width-w.FolderWidth>=AppWorkspace,"reopening apps leaves room for the native client");
            w.FitFolders();w.ApplyWidth();w.ShowWidth(260,true);
            check(w.FolderWidth==350,"folding apps restores preferred folder width");
            w.ShowWidth(260,false);w.ToggleFolders();
            check(w.rail.Width==260,"folding folders releases the left width limit");
            w.ToggleFolders();
            check(w.folderPreferred==350&&w.preferredWidth==260,"automatic limits never overwrite preferred widths");
            bool roomOK=true;
            foreach(int room in new[]{872,873,896,960,1095,1280,1600}){
                host.Measure(new Size(room,680));host.Arrange(new Rect(0,0,room,680));
                foreach(bool rightClosed in new[]{true,false})foreach(bool leftClosed in new[]{true,false}){
                    w.folderFolded=rightClosed;w.ShowWidth(MaxExpanded,leftClosed);
                    roomOK&=room-w.FolderWidth-w.rail.Width>=MinWorkspace&&w.folderPreferred==350&&w.preferredWidth==MaxExpanded;
                }
            }
            check(roomOK,"both rails fit across 28 narrow, wide and folded layouts");
            Action<int> arrange=delegate(int room){
                host.Measure(new Size(room,680));host.Arrange(new Rect(0,0,room,680));
                w.FitFolders();w.ApplyWidth();
            };
            w.folderPreferred=226;w.folderFolded=false;w.ShowWidth(206,false);
            arrange(1025);
            int newClient=1281-(int)Math.Round(w.rail.Width*1.25)-(int)Math.Round(w.FolderWidth*1.25);
            check(newClient/1.25-240-96>475&&w.Slim&&w.FoldersSmall,"Codex project label clears its desktop breakpoint at 125 percent");
            check(!w.compact&&!w.folderFolded&&w.folderPreferred==226&&w.preferredWidth==206,
                "temporary compact mode does not modify saved settings");
            w.ToggleFolders();check(!w.FoldersSmall,"temporarily folded folders can still open");
            w.ToggleWidth();check(!w.Slim&&w.FoldersSmall,"temporarily folded apps can still open");
            w.ToggleWidth();
            check(w.Slim&&w.FoldersSmall&&!w.compact&&!w.folderFolded,"closing a temporary panel does not change saved fold preferences");
            w.StartFolderDrag(900);w.RequestFolderWidth(711);w.ApplyFolderEdge();
            check(!w.FoldersSmall&&w.FolderWidth==233,"manual drag can expand an automatically compacted folder bar");
            w.FinishFolderDrag(false);
            check(w.Slim&&w.FoldersSmall&&w.folderPreferred==226,"cancel restores compact Codex layout and original widths");
            w.ToggleFolders();w.ToggleFolders();
            check(w.FoldersSmall&&!w.folderFolded&&w.Slim&&!w.compact,"temporary folder toggle preserves both preferences");
            arrange(1280);
            check(w.FolderWidth==226&&w.rail.Width==206&&!w.Slim&&!w.FoldersSmall,"wide Codex restores preferred sidebar sizes");
            w.folderFolded=true;w.ShowWidth(206,true);
            arrange(1025);
            w.ToggleFolders();w.ToggleFolders();
            check(w.folderFolded&&w.compact,"narrow folder toggle preserves an explicit compact preference");
            w.ToggleWidth();w.ToggleWidth();
            arrange(1280);
            check(w.folderFolded&&w.compact&&w.FoldersSmall&&w.Slim,
                "both explicitly folded rails stay folded after reopening and widening");
            w.folderFolded=false;w.ShowWidth(206,false);
            // The reported window: 1505 px at 125 percent, left rail dragged to 301.
            w.preferredWidth=301;
            bool uniform=true;
            foreach(int room in new[]{1025,1204,1480}){
                double left=-1,right=-1;
                for(int app=0;app<builtIn.Length;app++){
                    w.selected=app;w.currentApp=new Target{App=new[]{"Codex","Antigravity","Claude","Muse","WorkBuddy","Obsidian"}[app]};
                    arrange(room);
                    if(app==0){left=w.rail.Width;right=w.FolderWidth;}
                    uniform&=w.rail.Width==left&&w.FolderWidth==right;
                }
            }
            w.currentApp=null;w.selected=-1;w.preferredWidth=206;
            check(uniform,"all six apps share identical rail widths");
            bool fit=true;
            foreach(int room in new[]{884,948,1025,1051,1052,1076,1179,1180,1280,1480}){
                arrange(room);
                fit&=room-w.rail.Width-w.FolderWidth>=Math.Min(room-NarrowWidth-FoldedFolders,AppWorkspace);
            }
            check(fit,"Codex workspace fits across ten sidebar transition widths");
            w.ShowWidth(260,false);
            host.Measure(new Size(1480,680));host.Arrange(new Rect(0,0,1480,680));
            w.folderPreferred=252;w.FitFolders();w.ApplyWidth();
            w.StartFolderDrag(700);w.RequestFolderWidth(640);w.ApplyFolderEdge();
            check(w.FolderWidth==312,"right divider tracks leftward motion");
            w.RequestFolderWidth(700);w.FinishFolderDrag(true);
            check(w.FolderWidth==252&&w.folderPreferred==252,"right divider can return to its starting point");
            w.StartFolderDrag(700);w.RequestFolderWidth(900);w.ApplyFolderEdge();
            check(w.folderFolded&&w.folderPreferred==252,"auto-fold keeps original folder width");
            w.FinishFolderDrag(false);
            check(!w.folderFolded&&w.FolderWidth==252&&!w.folderPending&&!w.folderSizing,"cancel resets the whole right drag");
            w.StartFolderDrag(700);w.RequestFolderWidth(650);w.RequestFolderWidth(600);w.FinishFolderDrag(true);
            check(w.FolderWidth==352,"fast mouse release commits the last position");
            check(FolderDropEffect(DragDropEffects.Move)==DragDropEffects.None&&
                FolderDropEffect(DragDropEffects.Move|DragDropEffects.Copy)==DragDropEffects.Copy&&
                FolderDropEffect(DragDropEffects.Link|DragDropEffects.Move)==DragDropEffects.Link,"folder drops never request a move");
        }finally{
            if(existed)File.WriteAllBytes(PinFile,previous);
            else File.WriteAllText(PinFile,"216 wide");
            w.Close();
        }
    }
    internal static bool CheckFolders(){
        var w=new Rail(true);
        try{
            var outer=new DockPanel();w.InstallFolders(outer);
            w.favorites.Clear();AddPlace(w.favorites,"示例",@"G:\work");AddPlace(w.favorites,"重复",@"g:\WORK\");
            if(w.favorites.Count!=1||CleanPath(@"..\bad")!=null||CleanPath("http://example.com")!=null)return false;
            w.RenderPins();w.RenderVolumes(new[]{new Place("存储 (G:)",@"G:\",true)});
            outer.Measure(new Size(216,650));outer.Arrange(new Rect(0,0,216,650));outer.UpdateLayout();
            if(w.pins.Children.Count!=1||w.volumes.Children.Count!=1||w.FolderWidth!=216)return false;
            w.folderReady=true;w.folderPreferred=228;w.folderFolded=true;w.preview=false;w.SaveFolders();
            w.favorites.Clear();w.folderPreferred=216;w.folderFolded=false;
            if(!w.ReadFolders()||w.folderPreferred!=228||!w.folderFolded||w.favorites.Count!=1)return false;
            AddPlace(w.favorites,"第二项",@"G:\data");
            w.ChangeFavorite(w.favorites[1],-1);
            if(w.favorites[0].Name!="第二项")return false;
            w.ChangeFavorite(w.favorites[0],0);
            if(w.favorites.Count!=1||w.favorites[0].Name!="示例")return false;
            w.FitFolders();if(w.FolderWidth!=FoldedFolders)return false;
            w.folderFolded=false;w.folderPreferred=StandardFolders;w.favorites.Clear();w.SaveFolders();
            return true;
        }finally{w.Close();}
    }
    internal UIElement FolderExample(){
        var outer=new DockPanel();InstallFolders(outer);
        favorites.Clear();folderFolded=false;folderPreferred=StandardFolders;
        foreach(string name in new[]{"设计项目","视频录制素材","作图","项目资料","参考图"})AddPlace(favorites,name,@"G:\"+name);
        RenderPins();RenderVolumes(new[]{new Place("本地磁盘 (C:)",@"C:\",true),new Place("备份 (D:)",@"D:\",true),new Place("素材 (E:)",@"E:\",true),new Place("存储 (G:)",@"G:\",true)});
        FitFolders();return outer;
    }
#endif
}
}
