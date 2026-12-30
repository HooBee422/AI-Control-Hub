using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace AIRail {
internal static partial class Native {
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h,IntPtr dc,uint flags);
    // Programs added by the user draw their own minimize, maximize and close
    // buttons somewhere in the top right corner. Find them by their shape: a
    // short line, a hollow square and a cross at equal distances.
    internal static class Caption {
        internal sealed class Found {
            internal double Width,Height;
            internal bool Near(Found f){return f!=null&&Math.Abs(Width-f.Width)<2&&Math.Abs(Height-f.Height)<3;}
        }
        sealed class Mark {
            internal int L=int.MaxValue,T=int.MaxValue,R=-1,B=-1,Count;
            internal double X {get{return (L+R+1)/2.0;}} internal double Y {get{return (T+B+1)/2.0;}}
            internal int W {get{return R-L+1;}} internal int H {get{return B-T+1;}}
        }
        static int Gray(int c){return (((c>>16)&255)*3+((c>>8)&255)*6+(c&255))/10;}
        // The most common value, in steps of 8, so that a gradient is one colour.
        static int Common(IEnumerable<int> colors){
            var g=colors.GroupBy(c=>((c>>3)&0x1F1F1F)).OrderByDescending(v=>v.Count()).FirstOrDefault();
            return g==null?-1:g.GroupBy(c=>c&0xFFFFFF).OrderByDescending(v=>v.Count()).First().Key;
        }
        // Pixels are 0xRRGGBB. The strip ends at the right edge of the client
        // area and starts at its top. The result is in unscaled units.
        internal static Found Detect(int[] px,int w,int h,double scale){
            if(w<=0||h<=0||px.Length<w*h)return null;
            var ink=new bool[w*h];int near=Math.Min(w,(int)(160*scale));
            for(int y=0;y<h;y++){
                // Each row has its own background: header above, page below.
                int back=Gray(Common(Enumerable.Range(y*w+w-near,near).Select(i=>px[i])));
                for(int x=0;x<w;x++)ink[y*w+x]=Math.Abs(Gray(px[y*w+x])-back)>36;
            }
            var marks=new List<Mark>();var seen=new bool[w*h];var todo=new Stack<int>();
            for(int i=0;i<ink.Length;i++){
                if(!ink[i]||seen[i])continue;
                var m=new Mark();seen[i]=true;todo.Push(i);
                while(todo.Count>0){
                    int at=todo.Pop(),x=at%w,y=at/w;
                    m.L=Math.Min(m.L,x);m.R=Math.Max(m.R,x);m.T=Math.Min(m.T,y);m.B=Math.Max(m.B,y);m.Count++;
                    for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++){
                        int nx=x+dx,ny=y+dy,n=ny*w+nx;
                        if(nx<0||ny<0||nx>=w||ny>=h||seen[n]||!ink[n])continue;
                        seen[n]=true;todo.Push(n);
                    }
                }
                if(m.Count>=4)marks.Add(m);
            }
            Func<Mark,bool> square=m=>m.W>=6*scale&&m.W<=19*scale&&m.H>=6*scale&&m.H<=19*scale&&Math.Abs(m.W-m.H)<=3*scale;
            Func<Mark,int,int,bool> dark=(m,x,y)=>{
                for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++){
                    int nx=x+dx,ny=y+dy;if(nx>=0&&ny>=0&&nx<w&&ny<h&&ink[ny*w+nx])return true;
                }
                return false;
            };
            foreach(var close in marks.Where(square).OrderByDescending(m=>m.X)){
                if(w-close.X>40*scale)break;
                int cx=(int)close.X,cy=(int)close.Y;
                // A cross: ink in the middle, none half way to the sides.
                if(!dark(close,cx,cy)||ink[cy*w+close.L]||ink[cy*w+close.R]||ink[close.T*w+cx]||ink[close.B*w+cx])continue;
                foreach(var max in marks.Where(m=>square(m)&&m.X<close.X&&Math.Abs(m.Y-close.Y)<=3*scale)){
                    double step=close.X-max.X;
                    if(step<20*scale||step>62*scale||dark(max,(int)max.X,(int)max.Y)&&max.Count>max.W*max.H*0.6)continue;
                    foreach(var min in marks.Where(m=>m.H<=3.2*scale&&m.W>=6*scale&&m.W<=19*scale&&Math.Abs(m.Y-close.Y)<=8*scale)){
                        if(Math.Abs(max.X-min.X-step)>3*scale)continue;
                        if(marks.Any(m=>m!=min&&m!=max&&m!=close&&m.X>min.L&&m.X<close.R&&m.Y>close.T-2*scale&&m.Y<close.B+2*scale))continue;
                        return new Found{Width=(w-(min.X-step/2))/scale,Height=Math.Min(48,2*close.Y/scale)};
                    }
                }
            }
            return null;
        }
        // Windows asks a program which of its buttons is at a point, to offer
        // snapping and to handle clicks. Most answer for buttons that they
        // draw themselves as well, whatever they look like. In unscaled units.
        internal static Found Ask(IntPtr h,double scale){
            var c=Client(h);if(c.W<300*scale||c.H<100*scale)return null;
            bool silent=false;
            Func<double,double,int> at=(x,y)=>{
                IntPtr code;int sx=c.R-(int)(x*scale)-1,sy=c.T+(int)(y*scale);
                if(silent||SendMessageTimeout(h,0x84,IntPtr.Zero,new IntPtr((sy<<16)|(sx&0xFFFF)),2,40,out code)==IntPtr.Zero){silent=true;return -1;}
                return (int)code.ToInt64();
            };
            return Ask(at,()=>silent);
        }
        internal static Found Ask(Func<double,double,int> at,Func<bool> silent){
            const int Min=8,Max=9,Close=20;
            foreach(int y in new[]{16,10,24}){
                double first=-1,last=-1;bool other=false;
                for(double x=0;x<230&&!silent();x+=2){
                    int code=at(x,y);
                    if(code==Close&&first<0)first=x;
                    if(code!=Close&&code!=Min&&code!=Max){if(x-Math.Max(0,last)>40)break;continue;}
                    other|=code!=Close;last=x;
                }
                if(silent())return null;
                if(first<0||!other||last>200)continue;
                double low=y;while(low<48&&at(first+6,low+1)==Close)low++;
                return new Found{Width=last+2,Height=Math.Min(48,low+1)};
            }
            return null;
        }
        // Everything that can be known before the window is docked. Not on the
        // interface thread.
        internal static void Learn(Target t){
            if(t.Platform<AppBook.First||!t.Alive||IsIconic(t.H)||Stuck(t.H))return;
            double scale=GetDpiForWindow(t.H)/96.0;var f=Ask(t.H,scale);
            Box r;if(!GetWindowRect(t.H,out r))return;
            var c=Client(t.H);int right=r.R-c.R,top=c.T-r.T,w=(int)(230*scale),rows=(int)(56*scale);
            // A normal title bar is cut off as a whole.
            if(right<0||right>64||top<0||top>64)return;
            var px=Read(t.H,right,top,w,rows);
            if(px!=null&&f==null)f=Detect(px,w,rows,scale);
            if(f!=null)Covers.Learn(t.App,f,px==null?-1:Beside(px,w,scale,f));
        }
        // Windows that open before their page is first shown. A program that is
        // still starting has nothing to find yet, so look a few times.
        static readonly Dictionary<IntPtr,int> looked=new Dictionary<IntPtr,int>();
        internal static void LearnNew(IEnumerable<Target> open){
            foreach(var t in open.Where(t=>t.Platform>=AppBook.First&&!Covers.Known(t.App))){
                int n;looked.TryGetValue(t.H,out n);if(n>=5)continue;
                looked[t.H]=n+1;Learn(t);
            }
        }
        // The window's own picture, also when something else is in front.
        internal static int[] Read(IntPtr h,int right,int top,int w,int rows){
            Box r;
            if(!GetWindowRect(h,out r)||r.W<w+right||r.H<rows+top||r.W>8000||r.H>8000)return null;
            IntPtr screen=Dock.GetDC(IntPtr.Zero),dc=IntPtr.Zero,map=IntPtr.Zero,prev=IntPtr.Zero,bits;
            if(screen==IntPtr.Zero)return null;
            try{
                dc=Dock.CreateCompatibleDC(screen);
                var info=new Dock.BitmapInfo{size=Marshal.SizeOf(typeof(Dock.BitmapInfo)),width=r.W,height=-r.H,planes=1,bits=32};
                map=Dock.CreateDIBSection(screen,ref info,0,out bits,IntPtr.Zero,0);
                if(dc==IntPtr.Zero||map==IntPtr.Zero)return null;
                prev=Dock.SelectObject(dc,map);
                // First what the compositor has, as Chromium needs it. Plain
                // windows can be blank there and are asked to draw themselves.
                foreach(uint how in new[]{2u,0u}){
                    if(!PrintWindow(h,dc,how))continue;
                    Dock.GdiFlush();
                    var px=new int[w*rows];
                    for(int y=0;y<rows;y++)Marshal.Copy(bits+((top+y)*r.W+r.W-right-w)*4,px,y*w,w);
                    for(int i=0;i<px.Length;i++)px[i]&=0xFFFFFF;
                    if(px.Any(c=>c!=px[0]))return px;
                }
                return null;
            }finally{
                if(prev!=IntPtr.Zero)Dock.SelectObject(dc,prev);
                if(map!=IntPtr.Zero)DeleteObject(map);
                if(dc!=IntPtr.Zero)Dock.DeleteDC(dc);
                Dock.ReleaseDC(IntPtr.Zero,screen);
            }
        }
        // One colour for a few pixels, unless they have none in common.
        internal static int Single(int[] px){
            int c=Common(px.Select(p=>p&0xFFFFFF));
            return px.Count(p=>((p>>3)&0x1F1F1F)==((c>>3)&0x1F1F1F))*2>=px.Length?c:-1;
        }
        // The header right beside the buttons, to fill the place they leave.
        internal static int Beside(int[] px,int w,double scale,Found f){
            int right=w-(int)Math.Ceiling(f.Width*scale)-1,left=Math.Max(0,right-(int)(14*scale)),rows=Math.Min(px.Length/w,(int)(f.Height*scale));
            return right<=left?-1:Common(Enumerable.Range(0,rows).SelectMany(y=>Enumerable.Range(y*w+left,right-left)).Select(i=>px[i]));
        }
#if TEST
        // Draws a header like the ones of real programs, at any scale.
        internal static int[] Sample(int w,int h,double s,int step,int edge,int back,int ink,bool line=true){
            var px=Enumerable.Repeat(back,w*h).ToArray();
            Action<double,double> dot=(x,y)=>{for(int b=0;b<Math.Max(1,(int)s);b++)for(int a=0;a<Math.Max(1,(int)s);a++){int nx=(int)x+a,ny=(int)y+b;if(nx>=0&&ny>=0&&nx<w&&ny<h)px[ny*w+nx]=ink;}};
            double cy=16*s,close=w-edge*s,max=close-step*s,min=max-step*s,pin=min-step*s*1.35;
            for(double d=-5*s;d<=5*s;d+=0.5){
                dot(close+d,cy+d);dot(close+d,cy-d);
                dot(max+d,cy-5*s);dot(max+d,cy+5*s);dot(max-5*s,cy+d);dot(max+5*s,cy+d);
                if(line)dot(min+d,cy);
                dot(pin+d,cy-5*s);dot(pin,cy+d);
            }
            for(int y=(int)(36*s);y<h;y++)for(int x=0;x<w-6*s;x++)px[y*w+x]=0xFFFFFF;
            return px;
        }
        internal static bool Check(){
            foreach(double s in new[]{1,1.25,1.5,2})foreach(int step in new[]{28,34,46})foreach(int ink in new[]{0x303030,0xE8E8E8}){
                int w=(int)(230*s),h=(int)(56*s),back=ink==0x303030?0xE6EBFB:0x202124;
                var px=Sample(w,h,s,step,18,back,ink);var f=Detect(px,w,h,s);
                if(f==null||Math.Abs(f.Width-(18+step*2.5))>2||Math.Abs(f.Height-32)>3||Beside(px,w,s,f)!=back)return false;
                // Without all three signs nothing may be cut.
                if(Detect(Sample(w,h,s,step,18,back,ink,false),w,h,s)!=null||Detect(Sample(w,h,s,step,70,back,ink),w,h,s)!=null)return false;
            }
            Func<double,double,int> edge=(x,y)=>x<1?2:x<33?20:x<69?9:x<105?8:2;
            Func<double,double,int> gaps=(x,y)=>y>30?1:x<8?2:x<32?20:x<44?2:x<74?9:x<80?2:x<110?8:2;
            var a=Ask(edge,()=>false);var b=Ask(gaps,()=>false);
            if(a==null||Math.Abs(a.Width-105)>2||b==null||Math.Abs(b.Width-110)>2||Math.Abs(b.Height-31)>1)return false;
            // Only a close button, no answer, or an ordinary title bar.
            if(Ask((x,y)=>x<40?20:1,()=>false)!=null||Ask((x,y)=>-1,()=>true)!=null||Ask((x,y)=>1,()=>false)!=null)return false;
            // A button beside the gap does not count, a picture has no colour.
            var strip=Enumerable.Repeat(0xFAFAFD,100).ToArray();for(int i=0;i<30;i++)strip[i*3]=0x303030;
            if(Single(strip)!=0xFAFAFD||Single(Enumerable.Range(0,100).Select(i=>i*0x050709).ToArray())!=-1)return false;
            return Detect(new int[200*50],200,50,1)==null;
        }
#endif
    }
}
}
