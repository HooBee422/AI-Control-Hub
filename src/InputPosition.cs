using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;

namespace AIRail {
internal static partial class Native {
    // Legacy Microsoft Pinyin can create its composition frame at screen (0,0)
    // even though UI Automation has a valid caret. Moving that frame makes the
    // IME place its own candidate pane. Never simulate keys or access edit text.
    internal sealed class InputPosition {
        const string Composition="CiceroUIWndFrame";
        const string Candidate="Microsoft.IME.UIManager.CandidateWindow.Host";
        static readonly string[] frames={Composition,Candidate};
        internal static bool IsInputFrame(string name){return name==Composition||name==Candidate;}
        static string FrameClass(IntPtr h){
            var name=new StringBuilder(80);
            GetClassName(h,name,name.Capacity);
            return name.ToString();
        }
        const uint Show=0x8002, Move=0x800B;
        delegate void Notify(IntPtr hook,uint code,IntPtr window,int obj,int part,uint thread,uint time);
        [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint first,uint last,IntPtr dll,Notify callback,uint pid,uint thread,uint flags);
        [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr handle);
        readonly Notify notify;
        Target target;
        IntPtr shown,moved;
        bool busy;

        internal InputPosition(){notify=OnEvent;}
        internal void Watch(Target t){
            if(target==t)return;
            if(shown!=IntPtr.Zero)UnhookWinEvent(shown);
            if(moved!=IntPtr.Zero)UnhookWinEvent(moved);
            shown=moved=IntPtr.Zero;target=null;
            if(t==null||!t.Alive||t.Pid==0||!t.NativeEditor)return;
            target=t;
            // Out-of-process events restricted to the current native editor process.
            shown=SetWinEventHook(Show,Show,IntPtr.Zero,notify,t.Pid,0,0);
            moved=SetWinEventHook(Move,Move,IntPtr.Zero,notify,t.Pid,0,0);
        }
        static bool Active(Target t){
            return t!=null&&GetForegroundWindow()==t.H&&t.Alive&&IsWindowVisible(t.H)&&!IsIconic(t.H);
        }
        static bool AtOrigin(Target t,IntPtr h){
            if(h==IntPtr.Zero||!IsWindowVisible(h)||!Same(h,t.Pid))return false;
            Box r;
            if(!GetWindowRect(h,out r)||r.L!=0||r.T!=0||r.H<=0||r.W<=0)return false;
            return IsInputFrame(FrameClass(h));
        }
        void OnEvent(IntPtr hook,uint code,IntPtr h,int obj,int part,uint thread,uint time){
            if(obj!=0||part!=0||busy||h==IntPtr.Zero||!Active(target))return;
            if(AtOrigin(target,h))Correct(target,h);
        }
        internal void Check(){
            if(busy||!Active(target))return;
            foreach(var cls in frames){
                IntPtr h=IntPtr.Zero;
                while((h=FindWindowEx(IntPtr.Zero,h,cls,null))!=IntPtr.Zero)
                    if(AtOrigin(target,h)){Correct(target,h);return;}
            }
        }
        static Rect Caret(Target t){
            if(!Active(t))return Rect.Empty;
            var e=AutomationElement.FocusedElement;
            if(e==null||e.Current.ProcessId!=t.Pid||e.Current.IsPassword||e.Current.IsOffscreen)return Rect.Empty;
            object pattern;
            if(!e.TryGetCurrentPattern(TextPattern.Pattern,out pattern))return Rect.Empty;
            var ranges=((TextPattern)pattern).GetSelection();
            if(ranges.Length==0)return Rect.Empty;
            var range=ranges[0];
            range.MoveEndpointByRange(System.Windows.Automation.Text.TextPatternRangeEndpoint.End,range,System.Windows.Automation.Text.TextPatternRangeEndpoint.Start);
            var boxes=range.GetBoundingRectangles();
            if(boxes.Length==0){
                range.ExpandToEnclosingUnit(System.Windows.Automation.Text.TextUnit.Character);
                boxes=range.GetBoundingRectangles();
            }
            if(boxes.Length==0)return Rect.Empty;
            Rect b=boxes[0],edit=e.Current.BoundingRectangle;
            return !b.IsEmpty&&b.Height>0&&edit.IntersectsWith(b)?b:Rect.Empty;
        }
        internal static Box Anchor(Box work,Box caret,int width,int height){
            int x=Math.Max(work.L+4,Math.Min(caret.L,work.R-width-4));
            int y=caret.B+4;
            if(y+height>work.B-4)y=caret.T-height-4;
            y=Math.Max(work.T+4,Math.Min(y,work.B-height-4));
            return new Box(x,y,x+width,y+height);
        }
        async void Correct(Target t,IntPtr h){
            busy=true;
            try{
                var b=await Task.Run(()=>Caret(t));
                if(target!=t||b.IsEmpty||!Active(t)||!AtOrigin(t,h))return;
                var c=Client(t.H);
                if(b.Left<c.L||b.Left>=c.R||b.Top<c.T||b.Bottom>c.B)return;
                Box frame;if(!GetWindowRect(h,out frame))return;
                int height=frame.H+(FrameClass(h)==Composition?(int)Math.Ceiling(GetDpiForWindow(h)*48/96.0):0);
                var point=Anchor(Work(t.H),new Box((int)b.Left,(int)b.Top,(int)b.Right,(int)b.Bottom),frame.W,height);
                SetWindowPos(h,IntPtr.Zero,point.L,point.T,0,0,0x4215);
            }catch(Exception){ /* Element closed or focus moved. Retry only if still misplaced. */ }
            finally{busy=false;}
        }
    }
}
}
