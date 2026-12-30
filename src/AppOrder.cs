using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AIRail {
internal sealed partial class Rail {
    // Stable app IDs continue to identify processes, icons and activities.
    // Only this list controls the order of the launchers.
    static readonly int[] initialOrder={0,1,2,4,3,5};
    readonly StackPanel marks=Row();
    int[] order;
    static string OrderFile {
        get {
#if TEST
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"sort-test.txt");
#else
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"app-order.txt");
#endif
        }
    }
    internal static int[] DecodeOrder(string[] entries) {
        // A leading dash marks a built-in app that the user removed.
        var gone=initialOrder.Where(i=>entries.Any(name=>string.Equals("-"+names[i],name.Trim(),StringComparison.OrdinalIgnoreCase))).ToArray();
        return entries.Where(name=>name.Trim()!="").Select(name=>Array.FindIndex(names,n=>string.Equals(n,name.Trim(),StringComparison.OrdinalIgnoreCase)))
                       .Where(i=>i>=0).Concat(initialOrder).Concat(AppBook.Ids()).Distinct().Except(gone).ToArray();
    }
    static int[] LoadOrder(bool testing) {
        try{
            if(!testing&&File.Exists(OrderFile)&&new FileInfo(OrderFile).Length<=4096)
                return DecodeOrder(File.ReadAllLines(OrderFile,Encoding.UTF8));
        }catch(IOException){}catch(UnauthorizedAccessException){}
        // A new user starts with the apps that are really there.
        return testing?(int[])initialOrder.Clone():initialOrder.Where(InstalledApp).Concat(AppBook.Ids()).ToArray();
    }
    internal static void WriteOrder(string path,int[] ids){
        string tmp=path+".tmp";
        File.WriteAllLines(tmp,ids.Select(id=>names[id]).Concat(initialOrder.Except(ids).Select(id=>"-"+names[id])),new UTF8Encoding(false));
        Disk.Swap(tmp,path);
    }
    internal static void MoveApp(int[] ids,int from,int to){
        int app=ids[from];
        if(from<to)Array.Copy(ids,from+1,ids,from,to-from);
        if(from>to)Array.Copy(ids,to,ids,to+1,from-to);
        ids[to]=app;
    }
    void PaintMarks(){
        marks.Children.Clear();
        foreach(int app in order){
            int id=app;
            marks.Children.Add(Clicker(Mark(id),names[id],delegate{Switch(id);},new Thickness(12)));
        }
    }

    Button held;
    Point down;
    int sourceIndex,overIndex;
    double pitch;
    bool moving,refreshAfterDrop;
    void BeginReorder(Button b,Point p){
        int index=apps.Children.IndexOf(b);
        if(index<0||index>=order.Length)return;
        sourceIndex=overIndex=index;
        down=p;
        pitch=b.ActualHeight+b.Margin.Top+b.Margin.Bottom;
        held=b;moving=false;
    }
    void EnableReorder(Button b){
        b.PreviewMouseLeftButtonDown+=delegate(object sender,MouseButtonEventArgs e){
            if(preview||closing)return;
            if(held!=null)FinishDrag(false);
            BeginReorder(b,e.GetPosition(apps));
            // The button itself captures the mouse. A normal click stays a Button click.
        };
        b.PreviewMouseMove+=delegate(object sender,MouseEventArgs e){
            if(held!=b||!b.IsMouseCaptured||e.LeftButton!=MouseButtonState.Pressed)return;
            Track(e.GetPosition(apps));
            if(moving)e.Handled=true;
        };
        b.PreviewMouseLeftButtonUp+=delegate(object sender,MouseButtonEventArgs e){
            if(held!=b)return;
            Point p=e.GetPosition(apps);
            Track(p);
            if(!moving){held=null;FlushRefresh();return;}
            e.Handled=true;
            FinishDrag(InList(p));
        };
        b.LostMouseCapture+=delegate{if(held==b)FinishDrag(false);};
    }
    bool InList(Point p){
        return p.X>=-10&&p.X<=apps.ActualWidth+10&&p.Y>=-10&&p.Y<=pitch*order.Length+10;
    }
    void Track(Point p){
        double delta=p.Y-down.Y;
        if(!moving){
            if(Math.Abs(delta)<Math.Max(5,SystemParameters.MinimumVerticalDragDistance))return;
            moving=true;
            Panel.SetZIndex(held,10);
            ToolTipService.SetIsEnabled(held,false);
            held.Opacity=0.92;
            held.RenderTransform=new TranslateTransform();
        }
        bool inside=InList(p);
        held.Cursor=inside?Cursors.SizeNS:Cursors.No;
        ((TranslateTransform)held.RenderTransform).Y=Math.Max(-pitch*sourceIndex,Math.Min(delta,pitch*(order.Length-1-sourceIndex)));
        int next=inside?Math.Max(0,Math.Min(order.Length-1,sourceIndex+(int)Math.Round(delta/pitch,MidpointRounding.AwayFromZero))):sourceIndex;
        if(overIndex==next)return;
        overIndex=next;
        for(int k=0;k<order.Length;k++){
            if(k==sourceIndex)continue;
            var row=(Button)apps.Children[k];
            double offset=k>=next&&k<sourceIndex?pitch:k<=next&&k>sourceIndex?-pitch:0;
            var tf=row.RenderTransform as TranslateTransform;
            if(tf==null||tf.IsFrozen){tf=new TranslateTransform();row.RenderTransform=tf;}
            tf.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(tf.Y,offset,TimeSpan.FromMilliseconds(95)){EasingFunction=new QuadraticEase{EasingMode=EasingMode.EaseOut}});
        }
    }
    void FlushRefresh(){
        if(!refreshAfterDrop)return;
        refreshAfterDrop=false;
        Dispatcher.BeginInvoke(new Action(PaintApps));
    }
    void FinishDrag(bool commit){
        var b=held;
        if(b==null)return;
        held=null;
        bool changed=commit&&moving&&sourceIndex!=overIndex;
        if(moving){
            for(int k=0;k<order.Length;k++)apps.Children[k].RenderTransform=Transform.Identity;
            Panel.SetZIndex(b,0);b.Opacity=1;b.Cursor=Cursors.Hand;ToolTipService.SetIsEnabled(b,Slim);
        }
        moving=false;
        if(b.IsMouseCaptured)b.ReleaseMouseCapture();
        if(!changed){FlushRefresh();return;}
        MoveApp(order,sourceIndex,overIndex);
        refreshAfterDrop=false;PaintApps();PaintMarks();
        try{WriteOrder(OrderFile,order);}
        catch(IOException){Notice("顺序已调整，暂时无法保存");}
        catch(UnauthorizedAccessException){Notice("顺序已调整，项目目录不可写");}
    }
#if TEST
    // Exercise the actual rendered list, including the translated buttons,
    // without taking the mouse from the foreground application.
    internal static bool CheckReorder(bool narrow){
        var window=new Rail(true);
        try {
            var panel=window.Example(narrow,true);
            Action relayout=delegate{
                Size size=new Size(narrow?56:256,805);
                panel.Measure(size);panel.Arrange(new Rect(size));panel.UpdateLayout();
            };
            relayout();
            Func<int,Point> center=i=>{
                var slot=(Button)window.apps.Children[i];
                return slot.TranslatePoint(new Point(slot.ActualWidth/2,slot.ActualHeight/2),window.apps);
            };
            Action<int,int,bool> move=(from,to,cancel)=>{
                var row=(Button)window.apps.Children[from];
                Point start=center(from),end=center(to);
                window.BeginReorder(row,start);
                window.Track(new Point(start.X,start.Y+2));
                if(window.moving)throw new InvalidOperationException("click treated as drag");
                for(int step=1;step<=8;step++)window.Track(new Point(start.X,start.Y+(end.Y-start.Y)*step/8));
                if(window.overIndex!=to||!window.moving||!(row.RenderTransform is TranslateTransform))
                    throw new InvalidOperationException("drop target mismatch");
                if(cancel){end.X=-90;window.Track(end);}
                window.FinishDrag(window.InList(end));
                relayout();
            };
            move(5,1,true);
            if(!window.order.SequenceEqual(initialOrder))return false;
            move(5,1,false);
            if(!window.order.SequenceEqual(new[]{0,5,1,2,4,3}))return false;
            if(!System.Windows.Automation.AutomationProperties.GetName(window.apps.Children[1]).StartsWith("Obsidian  "))return false;
            if(!LoadOrder(false).SequenceEqual(window.order))return false;
            move(0,4,false);
            if(window.selected!=0||!window.order.SequenceEqual(new[]{5,1,2,4,0,3}))return false;
            if(((Button)window.apps.Children[4]).Background.ToString()!=B("#E4EDFA").ToString())return false;
            move(4,0,false);
            move(1,5,false);
            return window.order.SequenceEqual(initialOrder)&&LoadOrder(false).SequenceEqual(initialOrder);
        } finally {window.Close();}
    }
#endif
}
}
