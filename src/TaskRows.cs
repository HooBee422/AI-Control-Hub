using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace AIRail {
// The user decides how many recent conversations each app may list.
internal sealed partial class Rail {
    const int MaxTaskRows=5;
    static string RowsFile {
        get {
#if TEST
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"rows-test.txt");
#else
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"task-rows.txt");
#endif
        }
    }
    readonly int[] taskRows=LoadRows();
    bool paintNow;
    // Muse lists device jobs. Claude Code, in VS Code, can be left out with 0.
    static bool CanCount(int app){return app==0||app==1||app==2||app==4;}
    static int[] LoadRows(){
        var rows=Enumerable.Repeat(1,names.Length).ToArray();
        try{
            if(File.Exists(RowsFile)&&new FileInfo(RowsFile).Length<=4096)
                foreach(string line in File.ReadAllLines(RowsFile,Encoding.UTF8)){
                    var part=line.Split('=');int n;
                    int app=Array.FindIndex(names,x=>string.Equals(x,part[0].Trim(),StringComparison.OrdinalIgnoreCase));
                    if(part.Length==2&&app>=0&&CanCount(app)&&int.TryParse(part[1],out n)&&n>=(app==Claude?0:1)&&n<=MaxTaskRows)rows[app]=n;
                }
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return rows;
    }
    void SetRows(int app,int count){
        taskRows[app]=count;
        try{
            string tmp=RowsFile+".tmp";
            File.WriteAllLines(tmp,Enumerable.Range(0,names.Length).Where(CanCount).Select(id=>names[id]+"="+taskRows[id]),new UTF8Encoding(false));
            Disk.Swap(tmp,RowsFile);
        }catch(IOException){Notice("数量已生效，但没能保存");}
         catch(UnauthorizedAccessException){Notice("数量已生效，但没能保存");}
        // Show the result at once, although the pointer is over the list.
        paintNow=true;Scan();
    }
    void AddCounts(ItemsControl menu,int app){
        for(int i=1;i<=MaxTaskRows;i++){
            int count=i;
            var item=new MenuItem{Header="显示 "+count+" 个",IsChecked=taskRows[app]==count};
            item.Click+=delegate{SetRows(app,count);};
            menu.Items.Add(item);
        }
    }
    ContextMenu RowMenu(int app){
        var menu=new ContextMenu{FontFamily=FontFamily,FontSize=13};
        menu.Items.Add(new MenuItem{Header=app<0?"显示几个最近对话":feeds[app]+" 显示几个最近对话",IsEnabled=false});
        if(app>=0)AddCounts(menu,app);
        else foreach(int id in order.Select(k=>k==EditorId()?Claude:k==Claude?-1:k).Where(k=>CanCount(k)&&(k!=Claude||EditorTasks))){
            var item=new MenuItem{Header=feeds[id]+"   ·   "+taskRows[id]+" 个"};
            AddCounts(item,id);menu.Items.Add(item);
        }
        if(app<0&&taskPlaces.Length>0){
            var reset=new MenuItem{Header="恢复按时间排序"};reset.Click+=delegate{ResetPlaces();};
            menu.Items.Add(new Separator());menu.Items.Add(reset);
        }
        return menu;
    }
    void ShowRowMenu(UIElement owner,int app,Activity row=null){
        var menu=row!=null&&row.LogPath!=null?ChatMenu(row):RowMenu(app);
        menu.PlacementTarget=owner;menu.Placement=row==null?System.Windows.Controls.Primitives.PlacementMode.Bottom:System.Windows.Controls.Primitives.PlacementMode.MousePoint;OpenMenu(menu);
    }
#if TEST
    internal static bool CheckRows(){
        try{
            File.WriteAllLines(RowsFile,new[]{"Codex=2","WorkBuddy=99","Antigravity=x","Muse=4","junk"});
            if(!LoadRows().SequenceEqual(Enumerable.Repeat(1,names.Length).Select((n,i)=>i==0?2:n)))return false;
            var w=new Rail(true);
            try{
                w.SetRows(4,3);
                if(LoadRows()[4]!=3||LoadRows()[0]!=2)return false;
                var one=w.RowMenu(4);var all=w.RowMenu(-1);
                return one.Items.Count==1+MaxTaskRows&&((MenuItem)one.Items[3]).IsChecked&&!((MenuItem)one.Items[1]).IsChecked&&
                    all.Items.Count==4&&((MenuItem)all.Items[1]).Items.Count==MaxTaskRows;
            }finally{w.Close();}
        }finally{File.Delete(RowsFile);}
    }
#endif
}
}
