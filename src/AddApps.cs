using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace AIRail {
// The user chooses which programs stand in the left rail.
internal sealed partial class Rail {
    static void SyncNames(){for(int id=AppBook.First;id<names.Length;id++){var e=AppBook.At(id);names[id]=e==null?"":e.Name;}}
    // Programs register the link type that starts them, wherever they are.
    static string ProtocolFile(string scheme){
        try{
            using(var key=Registry.ClassesRoot.OpenSubKey(scheme+@"\shell\open\command")){
                var line=key==null?null:key.GetValue(null) as string;
                if(string.IsNullOrEmpty(line))return null;
                string file=line[0]=='"'?line.Substring(1).Split('"')[0]:line.Split(' ')[0];
                return File.Exists(file)?file:null;
            }
        }catch(Exception){return null;}
    }
    static bool InstalledApp(int id){
        string package=id==0?"OpenAI.Codex_":id==2?"Claude_":id==3?"Facebook.Muse_":null;
        try{
            if(package==null)return File.Exists(LaunchInfo(id).FileName);
            using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages"))
                return key!=null&&key.GetSubKeyNames().Any(n=>n.StartsWith(package,StringComparison.OrdinalIgnoreCase));
        }catch(Exception){return true;}
    }
    void SaveOrder(){
        try{WriteOrder(OrderFile,order);}
        catch(IOException){Notice("已调整，暂时无法保存");}
        catch(UnauthorizedAccessException){Notice("已调整，程序目录不可写");}
    }
    // Also puts back a built-in app that was removed before.
    bool AddApp(Extra e){
        int id=EntryId(e);
        if(id<0){
            try{id=AppBook.Add(e,names.Where(n=>n!=""));}
            catch(IOException){Notice("没能保存，请检查程序目录是否可写");return false;}
            catch(UnauthorizedAccessException){Notice("没能保存，请检查程序目录是否可写");return false;}
            if(id<0){Notice("最多添加 "+AppBook.Room+" 个软件，请先移除不用的");return false;}
            SyncNames();
        }
        if(order.Contains(id))return true;
        headers[id]=null;pictures[id]=null;chosen[id]=null;unread[id]=false;readAt[id]=DateTime.UtcNow;
        order=order.Concat(new[]{id}).ToArray();
        AppsChanged();return true;
    }
    void RemoveApp(int id){
        // Give the window back first. The program itself keeps running.
        if(chosen[id]!=null&&chosen[id].Alive&&!layout.ReleaseOne(chosen[id])){Notice(names[id]+" 正忙，请稍后再移除");return;}
        if(id==selected)ClearActive();
        if(waiting==id){launchVersion++;waiting=-1;}
        if(tucked==id)tucked=-1;
        if(id>=AppBook.First){
            try{AppBook.Remove(id);}
            catch(IOException){Notice("没能保存，请检查程序目录是否可写");return;}
            catch(UnauthorizedAccessException){Notice("没能保存，请检查程序目录是否可写");return;}
        }
        SetStaysOpen(id,false);
        chosen[id]=null;launchers[id]=null;unread[id]=false;pictures[id]=null;
        order=order.Where(k=>k!=id).ToArray();
        available=available.Where(t=>t.Platform>=0).ToList();
        SyncNames();AppsChanged();
    }
    void AppsChanged(){
        SaveOrder();PaintApps();PaintMarks();
        records=Listed(records);PaintTasks();
        if(!preview){RefreshAsync(false);paintNow=true;Scan();}
    }
    Activity[] Listed(IEnumerable<Activity> items){return items.Where(a=>order.Contains(Host(a.App))).ToArray();}
    // The app that stands for this entry already, or -1.
    static int EntryId(Extra e){
        int id=AppBook.BuiltIn(e);if(id>=0)return id;
        foreach(int k in AppBook.Ids()){
            var a=AppBook.At(k);
            if(a.Launch==e.Launch||e.Exe!=""&&string.Equals(a.Exe,e.Exe,StringComparison.OrdinalIgnoreCase))return k;
        }
        return -1;
    }
    bool HasEntry(Extra e){return order.Contains(EntryId(e));}
    Button PlusButton(){
        return Tiny("\uE710","添加软件",ShowAddApps);
    }
    void ShowAddApps(){
        if(preview||closing)return;
        var dialog=new AddDialog(this){Owner=this};
        ShowAbove(dialog);dialog.ShowDialog();
    }
    sealed class AddDialog:Window {
        readonly Rail rail;
        readonly StackPanel list=new StackPanel();
        readonly TextBox search=new TextBox{FontSize=14,Padding=new Thickness(8,6,8,6),BorderBrush=B("#CDD3DA")};
        readonly TextBlock note=Text("正在读取已安装的软件…",13,Gray);
        readonly Dictionary<Extra,Image> icons=new Dictionary<Extra,Image>();
        List<Extra> all=new List<Extra>();
        bool closed;
        internal AddDialog(Rail owner){
            rail=owner;
            Title="添加软件";Width=460;Height=620;MinWidth=360;MinHeight=360;ShowInTaskbar=false;
            WindowStartupLocation=WindowStartupLocation.CenterOwner;Background=B(Bg);FontFamily=owner.FontFamily;
            UseLayoutRounding=true;TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
            var root=new DockPanel{Margin=new Thickness(16)};Content=root;
            AutomationProperties.SetName(search,"搜索软件");
            var hint=Text("输入名称搜索，点“添加”放到左栏",12.5,Gray);hint.Margin=new Thickness(2,0,0,8);
            Docked(root,hint,Dock.Top);Docked(root,search,Dock.Top);
            var browse=Clicker(Text("列表里没有？选择程序文件…",13,Blue),"选择 exe 或快捷方式",Browse,new Thickness(8,9,8,9));
            browse.HorizontalAlignment=HorizontalAlignment.Left;
            Docked(root,browse,Dock.Bottom);
            note.Margin=new Thickness(4,14,4,8);note.TextWrapping=TextWrapping.Wrap;list.Children.Add(note);
            root.Children.Add(new ScrollViewer{Content=list,Margin=new Thickness(0,8,0,0),VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
            search.TextChanged+=delegate{Fill();};
            KeyDown+=delegate(object s,KeyEventArgs e){if(e.Key==Key.Escape)Close();};
            Closed+=delegate{closed=true;};
            Loaded+=delegate{search.Focus();Read();};
        }
        async void Read(){
            all=await Task.Run(()=>AppBook.Installed());
            if(closed)return;
            Fill();
            // Icons can take a while. The names are usable meanwhile.
            var wanted=all.ToArray();
            var worker=new Thread(delegate(){
                foreach(var e in wanted){
                    if(closed)return;
                    var entry=e;var icon=AppBook.Icon(entry);
                    if(icon!=null)Dispatcher.BeginInvoke(new Action(delegate{Picture(entry).Source=icon;}));
                }
            });
            worker.SetApartmentState(ApartmentState.STA);worker.IsBackground=true;worker.Start();
        }
        Image Picture(Extra e){
            Image image;
            if(!icons.TryGetValue(e,out image)){
                image=icons[e]=new Image{Width=26,Height=26,VerticalAlignment=VerticalAlignment.Center};
                RenderOptions.SetBitmapScalingMode(image,BitmapScalingMode.HighQuality);
            }
            return image;
        }
        internal void Fill(List<Extra> given=null){
            if(given!=null)all=given;
            string word=search.Text.Trim();
            list.Children.Clear();
            foreach(var entry in all.Where(a=>a.Name.IndexOf(word,StringComparison.CurrentCultureIgnoreCase)>=0||a.Exe.IndexOf(word,StringComparison.OrdinalIgnoreCase)>=0)){
                var e=entry;
                var line=new DockPanel{Height=42,Margin=new Thickness(4,0,6,0)};
                var image=new Grid{Width=26};var picture=Picture(e);
                // The same picture moves to the new row when the list is filled again.
                var old=picture.Parent as Panel;if(old!=null)old.Children.Remove(picture);
                image.Children.Add(picture);
                Docked(line,image,Dock.Left);
                Button add=null;
                if(rail.HasEntry(e)){
                    var there=Text("已添加",12.5,Gray);there.Margin=new Thickness(8,0,10,0);Docked(line,there,Dock.Right);
                }else{
                    add=Clicker(Text("添加",13,Blue,true),"添加 "+e.Name,delegate{Add(e);},new Thickness(11,5,11,5));
                    add.Background=B("#EAF2FC");add.Margin=new Thickness(0,4,0,4);Docked(line,add,Dock.Right);
                }
                var title=Text(e.Name,13.5,Ink);title.Margin=new Thickness(12,0,8,0);line.Children.Add(title);
                list.Children.Add(line);
            }
            if(list.Children.Count==0){
                note.Text=all.Count==0?"没有读到软件列表，请用下面的按钮选择程序文件":"没有找到“"+word+"”，可以用下面的按钮选择程序文件";
                list.Children.Add(note);
            }
        }
#if TEST
        internal bool PicturesShown(int count){
            Fill();foreach(var e in all)Picture(e).Source=pictures[0];
            return list.Children.OfType<DockPanel>().Count(l=>l.Children.OfType<Grid>().Any(g=>g.Children.OfType<Image>().Any(i=>i.Source==pictures[0])))==count;
        }
#endif
        void Add(Extra e){
            // The rail's own notice is behind this window.
            if(!rail.AddApp(e)){MessageBox.Show(this,rail.status.Text,"添加软件",MessageBoxButton.OK,MessageBoxImage.Information);return;}
            Fill();
        }
        void Browse(){
            var pick=new OpenFileDialog{Title="选择程序",Filter="程序和快捷方式|*.exe;*.lnk",DereferenceLinks=false};
            if(pick.ShowDialog(this)!=true)return;
            var e=AppBook.FromFile(pick.FileName);
            if(e==null){MessageBox.Show(this,"这个文件不能添加，请选择软件本身的 exe 或它的快捷方式。","添加软件",MessageBoxButton.OK,MessageBoxImage.Information);return;}
            if(!all.Any(a=>a.Launch==e.Launch))all.Insert(0,e);
            Add(e);
        }
    }
#if TEST
    internal static bool CheckAddApps(){
        string before=File.Exists(OrderFile)?File.ReadAllText(OrderFile):null;
        var w=new Rail(true);
        try{
            w.Example(false,true);
            var chat=new Extra{Name="测试聊天",Exe="ChatTest",Launch=@"C:\Windows\notepad.exe"};
            if(w.HasEntry(chat)||!w.AddApp(chat)||!w.HasEntry(chat)||!w.AddApp(chat))return false;
            int id=w.order.Last();
            if(id!=AppBook.First||w.order.Length!=7||names[id]!="测试聊天"||w.launchers[id]==null||w.apps.Children.OfType<Button>().Count()!=7)return false;
            var dialog=new AddDialog(w);
            dialog.Fill(new List<Extra>{chat,new Extra{Name="另一个",Exe="Another",Launch="x"}});
            // Late icons must reach the row that is on screen.
            if(!dialog.PicturesShown(2))return false;
            dialog.Close();
            // Removing a built-in app also removes its tasks, and is remembered.
            w.selected=-1;w.RemoveApp(0);
            if(w.order.Contains(0)||w.records.Any(a=>a.App==0)||!w.records.Any(a=>a.App==4))return false;
            AppBook.Load();SyncNames();
            if(!LoadOrder(false).SequenceEqual(w.order))return false;
            if(!w.AddApp(new Extra{Name="Codex",Aumid="OpenAI.Codex_x!App",Launch="x"})||w.order.Last()!=0||names[0]!="Codex")return false;
            w.SetStaysOpen(id,true);w.RemoveApp(id);
            if(w.staying.Count!=0)return false;
            return !w.order.Contains(id)&&names[id]==""&&w.launchers[id]==null&&AppBook.Ids().Length==0&&LoadOrder(false).SequenceEqual(w.order);
        }finally{
            w.Close();File.Delete(AppBook.FilePath);AppBook.Load();SyncNames();
            if(before==null)File.Delete(OrderFile);else File.WriteAllText(OrderFile,before);
        }
    }
#endif
}
}
