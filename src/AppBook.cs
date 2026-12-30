using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Media.Imaging;

namespace AIRail {
// A program that the user added. Exe is the process name, Folder also covers
// launchers that start a differently named program next to them, and Aumid
// identifies packaged apps, whose program files are not readable.
internal sealed class Extra {
    internal string Name="",Exe="",Folder="",Aumid="",Launch="";
    internal string Line(){return string.Join("\t",new[]{Name,Exe,Folder,Aumid,Launch}.Select(s=>s.Replace('\t',' ').Replace('\r',' ').Replace('\n',' ')));}
    internal static Extra Parse(string line){
        var v=line.Split('\t');
        if(v.Length!=5||v[0].Trim()==""||v[4]==""||v[1]==""&&v[3]=="")return null;
        return new Extra{Name=v[0].Trim(),Exe=v[1],Folder=v[2],Aumid=v[3],Launch=v[4]};
    }
}
// Platforms 0 to 5 are built in. The slots after them belong to the user.
internal static class AppBook {
    internal const int First=6,Room=14,All=First+Room;
    const string Apps=@"shell:AppsFolder\";
    // Read from the scanning thread too, so replace it, never change it.
    static volatile Extra[] slots=new Extra[Room];
    internal static string FilePath {
        get {
#if TEST
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"custom-test.txt");
#else
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"custom-apps.txt");
#endif
        }
    }
    internal static Extra At(int id){return id<First||id>=All?null:slots[id-First];}
    internal static int IndexOf(Extra e){int i=e==null?-1:Array.IndexOf(slots,e);return i<0?-1:i+First;}
    internal static int[] Ids(){var now=slots;return Enumerable.Range(0,Room).Where(i=>now[i]!=null).Select(i=>i+First).ToArray();}
    internal static bool Load(){
        var next=new Extra[Room];bool ok=true;
        try{
            if(File.Exists(FilePath)&&new FileInfo(FilePath).Length<=65536){
                int n=0;
                foreach(string line in File.ReadAllLines(FilePath,Encoding.UTF8)){
                    var e=Extra.Parse(line);
                    if(e!=null&&n<Room&&!Banned(e.Exe))next[n++]=e;
                }
            }
        }catch(IOException){ok=false;}catch(UnauthorizedAccessException){ok=false;}
        if(ok)slots=next;
        return ok;
    }
    static void Save(Extra[] list){
        string tmp=FilePath+".tmp";
        File.WriteAllLines(tmp,list.Where(e=>e!=null).Select(e=>e.Line()),new UTF8Encoding(false));
        Disk.Swap(tmp,FilePath);
    }
    // The desktop itself runs in explorer.exe. Never dock, hide or close it.
    internal static bool Banned(string exe){
        return new[]{"explorer","ApplicationFrameHost","dwm","csrss","winlogon","窗口管理器","AI中控台"}.Contains(exe,StringComparer.OrdinalIgnoreCase);
    }
    // Returns the slot, or -1 if all are taken. Saves before it takes effect.
    internal static int Add(Extra e,IEnumerable<string> taken){
        var next=(Extra[])slots.Clone();
        int i=Array.IndexOf(next,null);if(i<0)return -1;
        string name=e.Name.Trim().TrimStart('-').Trim();if(name=="")name=e.Exe;
        if(name.Length>40)name=name.Substring(0,40);
        e.Name=name;
        for(int n=2;taken.Contains(e.Name,StringComparer.OrdinalIgnoreCase);n++)e.Name=name+" "+n;
        next[i]=e;Save(next);slots=next;return i+First;
    }
    internal static void Remove(int id){
        var next=(Extra[])slots.Clone();next[id-First]=null;Save(next);slots=next;
    }
    internal static int ByName(string exe){
        var now=slots;
        for(int i=0;i<Room;i++)if(now[i]!=null&&now[i].Exe!=""&&string.Equals(now[i].Exe,exe,StringComparison.OrdinalIgnoreCase))return i+First;
        return -1;
    }
    internal static bool Any {get{return slots.Any(e=>e!=null);}}
    [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr OpenProcess(uint access,bool inherit,uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h,int flags,StringBuilder path,ref int size);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern int GetApplicationUserModelId(IntPtr h,ref int size,StringBuilder id);
    // Asking about one process is much cheaper than listing all of them.
    internal static string ProcessName(uint pid){
        IntPtr p=OpenProcess(0x1000,false,pid);
        if(p!=IntPtr.Zero)try{
            var text=new StringBuilder(1024);int n=text.Capacity;
            if(QueryFullProcessImageName(p,0,text,ref n))return Path.GetFileNameWithoutExtension(text.ToString());
        }finally{CloseHandle(p);}
        try{using(var other=Process.GetProcessById((int)pid))return other.ProcessName;}
        catch(ArgumentException){return null;}catch(InvalidOperationException){return null;}catch(System.ComponentModel.Win32Exception){return null;}
    }
    // Which added program does this process belong to?
    internal static Extra Owner(string exe,uint pid){
        int byName=ByName(exe);if(byName>=0)return At(byName);
        var now=slots;
        if(Banned(exe)||!now.Any(e=>e!=null&&(e.Folder!=""||e.Aumid!="")))return null;
        IntPtr p=OpenProcess(0x1000,false,pid);if(p==IntPtr.Zero)return null;
        try{
            var text=new StringBuilder(1024);int n=text.Capacity;
            string path=QueryFullProcessImageName(p,0,text,ref n)?text.ToString():"";
            text=new StringBuilder(512);n=text.Capacity;
            string id=GetApplicationUserModelId(p,ref n,text)==0?text.ToString():"";
            return Match(now,path,id);
        }finally{CloseHandle(p);}
    }
    static Extra Match(Extra[] list,string path,string aumid){
        return list.FirstOrDefault(e=>e!=null&&(
            e.Aumid!=""&&string.Equals(e.Aumid,aumid,StringComparison.OrdinalIgnoreCase)||
            e.Folder!=""&&path.StartsWith(e.Folder+"\\",StringComparison.OrdinalIgnoreCase)));
    }
    // Only a folder of its own says something about a program.
    internal static string OwnFolder(string file){
        string dir=Path.GetDirectoryName(file);
        if(string.IsNullOrEmpty(dir)||dir.TrimEnd('\\').Length<=3)return "";
        dir=dir.TrimEnd('\\');
        string win=Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if((dir+"\\").StartsWith(win+"\\",StringComparison.OrdinalIgnoreCase))return "";
        var shared=new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolder.ApplicationData,Environment.SpecialFolder.UserProfile,Environment.SpecialFolder.DesktopDirectory,Environment.SpecialFolder.MyDocuments}
            .Select(f=>Environment.GetFolderPath(f)).ToList();
        shared.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs"));
        shared.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads"));
        return shared.Contains(dir,StringComparer.OrdinalIgnoreCase)?"":dir;
    }
    internal static ProcessStartInfo Start(Extra e){
        if(e.Launch.StartsWith(Apps,StringComparison.OrdinalIgnoreCase))
            return new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe"),"\""+e.Launch.Replace("\"","")+"\""){UseShellExecute=true};
        return new ProcessStartInfo(e.Launch){UseShellExecute=true,WorkingDirectory=Path.GetDirectoryName(e.Launch)};
    }
    static object Get(object o,string name,params object[] args){
        return o==null?null:o.GetType().InvokeMember(name,BindingFlags.GetProperty|BindingFlags.InvokeMethod,null,o,args);
    }
    static object Shell(){return Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));}
    internal static Extra FromEntry(string name,string id,string target,string args){
        name=(name??"").Trim();id=id??"";target=target??"";args=args??"";
        if(name==""||id==""||System.Text.RegularExpressions.Regex.IsMatch(name,@"(?i)卸载|解除安装|\buninstall"))return null;
        if(target==""&&id.Contains("!"))return new Extra{Name=name,Aumid=id,Launch=Apps+id};
        if(!target.EndsWith(".exe",StringComparison.OrdinalIgnoreCase))return null;
        string exe=Path.GetFileNameWithoutExtension(target);
        // Squirrel installs start the program through Update.exe.
        var m=System.Text.RegularExpressions.Regex.Match(args,@"--processStart[ =]""?([^""]+?)\.exe",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if(m.Success)exe=Path.GetFileName(m.Groups[1].Value);
        if(Banned(exe))return null;
        return new Extra{Name=name,Exe=exe,Folder=OwnFolder(target),Launch=Apps+id};
    }
    internal static Extra FromFile(string file){
        string target=file;
        if(file.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase))
            try{
                var item=Get(Get(Shell(),"NameSpace",Path.GetDirectoryName(file)),"ParseName",Path.GetFileName(file));
                target=Get(Get(item,"GetLink"),"Path") as string??"";
            }catch(Exception){return null;}
        if(!target.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||!File.Exists(target))return null;
        string exe=Path.GetFileNameWithoutExtension(target);
        return Banned(exe)?null:new Extra{Name=Path.GetFileNameWithoutExtension(file),Exe=exe,Folder=OwnFolder(target),Launch=file};
    }
    // The same list as in the Start menu. Shell objects need an STA thread.
    internal static List<Extra> Installed(){
        var found=new List<Extra>();
        var t=new Thread(delegate(){
            try{
                var items=Get(Get(Shell(),"NameSpace","shell:AppsFolder"),"Items");
                foreach(object item in (System.Collections.IEnumerable)items)
                    try{
                        var e=FromEntry(Get(item,"Name") as string,Get(item,"Path") as string,
                            Get(item,"ExtendedProperty","System.Link.TargetParsingPath") as string,Get(item,"ExtendedProperty","System.Link.Arguments") as string);
                        if(e!=null&&!found.Any(f=>f.Launch==e.Launch))found.Add(e);
                    }catch(Exception){}
            }catch(Exception){}
        });
        t.SetApartmentState(ApartmentState.STA);t.IsBackground=true;t.Start();t.Join();
        return found.OrderBy(e=>e.Name,StringComparer.CurrentCultureIgnoreCase).ToList();
    }
    // The built-in app behind an entry, or -1.
    internal static int BuiltIn(Extra e){
        if(e.Exe!=""){int p=new Target{App=e.Exe}.Platform;return p<First?p:-1;}
        return e.Aumid.StartsWith("OpenAI.Codex_",StringComparison.OrdinalIgnoreCase)?0:e.Aumid.StartsWith("Claude_",StringComparison.OrdinalIgnoreCase)?2:
            e.Aumid.StartsWith("Facebook.Muse_",StringComparison.OrdinalIgnoreCase)?3:-1;
    }
    [StructLayout(LayoutKind.Sequential)] struct Extent{public int W,H;}
    [ComImport,Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ImageFactory{[PreserveSig] int GetImage(Extent size,int flags,out IntPtr bitmap);}
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string path,IntPtr context,[MarshalAs(UnmanagedType.LPStruct)] Guid id,[MarshalAs(UnmanagedType.Interface)] out ImageFactory item);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
    internal static BitmapSource Icon(Extra e){
        IntPtr bits=IntPtr.Zero;
        try{
            ImageFactory item;
            if(SHCreateItemFromParsingName(e.Launch,IntPtr.Zero,typeof(ImageFactory).GUID,out item)!=0||item==null)return null;
            if(item.GetImage(new Extent{W=64,H=64},4,out bits)!=0||bits==IntPtr.Zero)return null;
            var image=System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(bits,IntPtr.Zero,System.Windows.Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();return image;
        }catch(Exception){return null;}
        finally{if(bits!=IntPtr.Zero)DeleteObject(bits);}
    }
#if TEST
    internal static bool Check(){
        try{
            File.Delete(FilePath);if(!Load()||Any)return false;
            var chat=FromEntry("微信","Auto.{1}",@"H:\Weixin\Weixin.exe","--scene=startmenu");
            var packed=FromEntry("计算器","Microsoft.WindowsCalculator_8wekyb3d8bbwe!App","","");
            var squirrel=FromEntry("Tool","tool",@"C:\Tools\Tool\Update.exe","--processStart \"Tool.exe\"");
            if(chat.Exe!="Weixin"||chat.Folder!=@"H:\Weixin"||packed.Aumid==""||squirrel.Exe!="Tool")return false;
            if(FromEntry("卸载微信","x",@"H:\Weixin\Uninstall.exe","")!=null||FromEntry("Help","x",@"C:\a\help.chm","")!=null||
                FromEntry("文件","x",@"C:\Windows\explorer.exe","")!=null||OwnFolder(@"H:\QQ.exe")!=""||OwnFolder(@"C:\Windows\system32\notepad.exe")!="")return false;
            int a=Add(chat,new[]{"Codex"}),b=Add(FromEntry("微信","y",@"H:\Other\Other.exe",""),new[]{"Codex","微信"}),c=Add(packed,new string[0]);
            if(a!=First||b!=First+1||At(b).Name!="微信 2"||new Target{App="weixin"}.Platform!=a||new Target{App="Codex"}.Platform!=0)return false;
            if(Match(slots,@"H:\Weixin\4.1\WeChatAppEx.exe","")!=chat||Match(slots,@"H:\WeixinX\a.exe","")!=null||Match(slots,"",packed.Aumid)!=packed)return false;
            Remove(b);
            if(new Target{App="Other"}.Platform!=-1||new Target{App="Weixin"}.Platform!=a||!Load()||Ids().Length!=2||At(a).Name!="微信")return false;
            File.AppendAllText(FilePath,"broken\nx\texplorer\t\t\tC:\\Windows\\explorer.exe\n");
            Load();if(Ids().Length!=2)return false;
            while(Add(new Extra{Name="n",Exe="p",Launch="x"},new string[0])>=0){}
            return Ids().Length==Room&&BuiltIn(new Extra{Exe="Obsidian"})==5&&BuiltIn(new Extra{Aumid="OpenAI.Codex_x!App"})==0&&BuiltIn(chat)==-1;
        }finally{File.Delete(FilePath);slots=new Extra[Room];}
    }
#endif
}
}
