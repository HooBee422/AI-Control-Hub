using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AIRail {
// Recent tasks can be dragged into an order of the user's own. A place
// belongs to a conversation, and once that is no longer listed, to the next
// one of the same app. Without a saved order the newest stays on top.
internal sealed partial class Rail {
    static string TaskOrderFile {
        get {
#if TEST
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"task-order-test.txt");
#else
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"task-order.txt");
#endif
        }
    }
    string[] taskPlaces=LoadPlaces();
    static string PlaceOf(Activity a){return a.App+" "+a.Id;}
    static string[] LoadPlaces(){
        try{
            if(File.Exists(TaskOrderFile)&&new FileInfo(TaskOrderFile).Length<=16384)
                return File.ReadAllLines(TaskOrderFile,Encoding.UTF8).Where(s=>s.Contains(" ")).Take(100).ToArray();
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return new string[0];
    }
    internal static Activity[] Arrange(IEnumerable<Activity> newest,string[] places){
        var left=newest.ToList();
        var slots=new Activity[places.Length];
        for(int i=0;i<places.Length;i++){
            slots[i]=left.FirstOrDefault(a=>PlaceOf(a)==places[i]);
            if(slots[i]!=null)left.Remove(slots[i]);
        }
        for(int i=0;i<places.Length;i++){
            if(slots[i]!=null)continue;
            string app=places[i].Split(' ')[0];
            slots[i]=left.FirstOrDefault(a=>a.App.ToString()==app);
            if(slots[i]!=null)left.Remove(slots[i]);
        }
        var result=slots.Where(a=>a!=null).ToList();
        // Additional conversations join the others of their app.
        foreach(var a in left){
            int at=result.FindLastIndex(b=>b.App==a.App);
            result.Insert(at<0?result.Count:at+1,a);
        }
        return result.ToArray();
    }
    void SavePlaces(string[] places){
        taskPlaces=places;
        try{
            if(places.Length==0){File.Delete(TaskOrderFile);return;}
            string tmp=TaskOrderFile+".tmp";
            File.WriteAllLines(tmp,places,new UTF8Encoding(false));
            Disk.Swap(tmp,TaskOrderFile);
        }catch(IOException){Notice("位置已调整，暂时无法保存");}
         catch(UnauthorizedAccessException){Notice("位置已调整，程序目录不可写");}
    }
    void ResetPlaces(){SavePlaces(new string[0]);paintNow=true;Scan();}

    Button taskHeld;
    FrameworkElement taskRow;
    Point taskDown;
    int taskFrom,taskTo;
    bool taskMoving;
    void EnableTaskDrag(Button b,FrameworkElement row){
        b.PreviewMouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e){
            if(preview||closing)return;
            FinishTaskDrag(false);BeginTaskDrag(b,row,e.GetPosition(tasks));
        };
        b.PreviewMouseMove+=delegate(object sender,MouseEventArgs e){
            if(taskHeld!=b||!b.IsMouseCaptured||e.LeftButton!=MouseButtonState.Pressed)return;
            TrackTask(e.GetPosition(tasks));
            if(taskMoving)e.Handled=true;
        };
        b.PreviewMouseLeftButtonUp+=delegate(object sender,MouseButtonEventArgs e){
            if(taskHeld!=b)return;
            var p=e.GetPosition(tasks);TrackTask(p);
            if(!taskMoving){taskHeld=null;return;}
            e.Handled=true;FinishTaskDrag(InTasks(p));
        };
        b.LostMouseCapture+=delegate{if(taskHeld==b)FinishTaskDrag(false);};
    }
    bool InTasks(Point p){return p.X>=-10&&p.X<=tasks.ActualWidth+10&&p.Y>=-20&&p.Y<=tasks.ActualHeight+20;}
    void BeginTaskDrag(Button b,FrameworkElement row,Point p){
        taskFrom=taskTo=tasks.Children.IndexOf(row);
        if(taskFrom<0||tasks.Children.Count!=painted.Length)return;
        taskHeld=b;taskRow=row;taskDown=p;taskMoving=false;
    }
    double RowTop(int i){return tasks.Children.OfType<FrameworkElement>().Take(i).Sum(r=>r.ActualHeight);}
    void TrackTask(Point p){
        if(taskHeld==null)return;
        double delta=p.Y-taskDown.Y;
        if(!taskMoving){
            if(Math.Abs(delta)<Math.Max(5,SystemParameters.MinimumVerticalDragDistance))return;
            taskMoving=true;Panel.SetZIndex(taskRow,10);taskRow.Opacity=0.88;
            ToolTipService.SetIsEnabled(taskHeld,false);
            taskRow.RenderTransform=new TranslateTransform();
        }
        double top=RowTop(taskFrom),height=taskRow.ActualHeight;
        delta=Math.Max(-top,Math.Min(delta,tasks.ActualHeight-top-height));
        ((TranslateTransform)taskRow.RenderTransform).Y=delta;
        taskHeld.Cursor=InTasks(p)?Cursors.SizeNS:Cursors.No;
        // Rows differ in height. Pass a row once its middle is crossed.
        int next=taskFrom;
        if(InTasks(p))for(int i=0;i<tasks.Children.Count;i++){
            double middle=RowTop(i)+((FrameworkElement)tasks.Children[i]).ActualHeight/2;
            if(i<taskFrom&&top+delta<middle)next=Math.Min(next,i);
            if(i>taskFrom&&top+delta+height>middle)next=i;
        }
        if(next==taskTo)return;
        taskTo=next;
        for(int i=0;i<tasks.Children.Count;i++){
            if(i==taskFrom)continue;
            var row=(FrameworkElement)tasks.Children[i];
            double offset=i>=next&&i<taskFrom?height:i<=next&&i>taskFrom?-height:0;
            var tf=row.RenderTransform as TranslateTransform;
            if(tf==null||tf.IsFrozen){tf=new TranslateTransform();row.RenderTransform=tf;}
            tf.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(tf.Y,offset,TimeSpan.FromMilliseconds(95)));
        }
    }
    void FinishTaskDrag(bool commit){
        var b=taskHeld;if(b==null)return;
        taskHeld=null;
        bool moved=taskMoving,changed=commit&&moved&&taskFrom!=taskTo;
        taskMoving=false;
        if(b.IsMouseCaptured)b.ReleaseMouseCapture();
        if(!moved)return;
        // A newer list may be waiting. Only the rows on screen were arranged.
        if(changed){
            var rows=painted.ToList();var item=rows[taskFrom];
            rows.RemoveAt(taskFrom);rows.Insert(taskTo,item);
            SavePlaces(rows.Select(PlaceOf).ToArray());
            records=Arrange(records,taskPlaces);
        }
        PaintTasks();
    }
#if TEST
    internal static bool CheckTaskOrder(){
        Func<int,string,Activity> row=(app,id)=>new Activity(app,DateTime.Now){Id=id,Title=id,State="已回复"};
        Func<string[],string,string> show=(places,list)=>string.Join(",",Arrange(list.Split(',').Select(s=>row(s[0]-'0',s.Substring(1))),places).Select(a=>a.App+a.Id));
        if(show(new string[0],"0a,4b,3")!="0a,4b,3")return false;
        var own=new[]{"4 b","0 a","3 ","0 c"};
        if(show(own,"0a,0c,3,4b")!="4b,0a,3,0c")return false;
        // A new conversation takes the place of the one that left.
        if(show(own,"0n,0a,3,4x")!="4x,0a,3,0n"||show(own,"0a,4b")!="4b,0a"||show(own,"0a,0c,0m,1z,3,4b")!="4b,0a,3,0c,0m,1z")return false;
        var w=new Rail(true);
        try{
            var panel=w.Example(false,true);
            Action arrange=delegate{panel.Measure(new Size(256,805));panel.Arrange(new Rect(0,0,256,805));panel.UpdateLayout();};
            arrange();
            Action<int,int,bool> drag=(from,to,cancel)=>{
                var line=(StackPanel)w.tasks.Children[from];var start=new Point(60,w.RowTop(from)+20);
                double end=w.RowTop(to)+(to>from?((FrameworkElement)w.tasks.Children[to]).ActualHeight:0)-(to>from?line.ActualHeight:0);
                w.BeginTaskDrag((Button)line.Children[0],line,start);
                w.TrackTask(new Point(60,start.Y+2));
                if(w.taskMoving)throw new InvalidOperationException("task click treated as drag");
                w.TrackTask(new Point(60,start.Y+end-w.RowTop(from)));
                w.FinishTaskDrag(!cancel);arrange();
            };
            var first=w.records.ToArray();
            drag(4,0,true);if(!w.records.SequenceEqual(first))return false;
            drag(4,0,false);
            if(w.records[0]!=first[4]||w.records[1]!=first[0]||!LoadPlaces().SequenceEqual(w.records.Select(PlaceOf)))return false;
            drag(0,2,false);
            if(w.records[2]!=first[4]||w.records[0]!=first[0])return false;
            w.SavePlaces(new string[0]);
            return !File.Exists(TaskOrderFile);
        }finally{w.Close();File.Delete(TaskOrderFile);}
    }
#endif
}
}
