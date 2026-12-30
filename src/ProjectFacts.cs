using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace AIRail {
// Facts for a handoff that the conversation log itself does not state.
internal sealed partial class Feed {
    static readonly string[] skipped={"node_modules","bin","obj","build","dist","target","venv","__pycache__","_checkpoints"};

    // Slow on a large project, so only for a handoff, never during a scan.
    internal static void Complete(Activity row,ChatFacts facts,CancellationToken stop=default(CancellationToken)){
        if(row.App==1)facts.Folder=HubFolder(row.LogPath)??facts.Folder;
        Changed(facts,TimeSpan.FromSeconds(3),stop);
    }

    // Antigravity shortens long messages in transcript.jsonl, and keeps them
    // whole in a second log beside it.
    static string Whole(string log){
        if(!string.Equals(Path.GetFileName(log),"transcript.jsonl",StringComparison.OrdinalIgnoreCase))return log;
        var full=new FileInfo(Path.Combine(Path.GetDirectoryName(log),"transcript_full.jsonl"));
        return full.Exists&&full.Length>0&&(full.Attributes&FileAttributes.ReparsePoint)==0?full.FullName:log;
    }

    // Antigravity lists each conversation and its folder in one table:
    // antigravity\brain\<id>\.system_generated\logs\transcript.jsonl
    static string HubFolder(string log){
        try{
            var dir=new FileInfo(log).Directory.Parent.Parent;
            var table=new FileInfo(Path.Combine(dir.Parent.Parent.FullName,"agyhub_summaries_proto.pb"));
            if(!table.Exists||table.Length>32*1024*1024)return null;
            using(var stream=new FileStream(table.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                var data=new byte[(int)stream.Length];int used=0,n;
                while(used<data.Length&&(n=stream.Read(data,used,data.Length-used))>0)used+=n;
                return HubFolder(data,dir.Name);
            }
        }catch(Exception ex){
            if(ex is IOException||ex is UnauthorizedAccessException||ex is NullReferenceException||ex is ArgumentException)return null;
            throw;
        }
    }
    static string HubFolder(byte[] data,string id){
        foreach(var entry in Fields(data,1)){
            if(!Fields(entry,1).Any(f=>Encoding.UTF8.GetString(f)==id))continue;
            foreach(var place in Fields(entry,2).SelectMany(s=>Fields(s,9)).SelectMany(p=>Fields(p,1))){
                Uri uri;
                if(Uri.TryCreate(Encoding.UTF8.GetString(place),UriKind.Absolute,out uri)&&uri.IsFile&&!uri.IsUnc)
                    return uri.LocalPath.Replace('/','\\');
            }
        }
        return null;
    }
    // The length-delimited protobuf fields with this number. Stops at the
    // first thing it does not understand.
    static List<byte[]> Fields(byte[] data,int number){
        var found=new List<byte[]>();
        int at=0;ulong key,size;
        while(at<data.Length&&Varint(data,ref at,out key)){
            int kind=(int)(key&7);
            if(kind==0){if(!Varint(data,ref at,out size))break;}
            else if(kind==1)at+=8;
            else if(kind==5)at+=4;
            else if(kind==2){
                if(!Varint(data,ref at,out size)||size>(ulong)(data.Length-at))break;
                if(key>>3==(ulong)number){var part=new byte[(int)size];Buffer.BlockCopy(data,at,part,0,part.Length);found.Add(part);}
                at+=(int)size;
            }else break;
        }
        return found;
    }
    static bool Varint(byte[] data,ref int at,out ulong value){
        value=0;
        for(int shift=0;shift<64&&at<data.Length;shift+=7){
            byte b=data[at++];value|=(ulong)(b&127)<<shift;
            if(b<128)return true;
        }
        return false;
    }

    // Commands change files without naming them in the log. The time of the
    // last write shows those, along with any made by the user or a build.
    static void Changed(ChatFacts facts,TimeSpan limit,CancellationToken stop){
        if(facts.Folder==""||facts.From==default(DateTime))return;
        string root;
        try{
            root=Path.GetFullPath(facts.Folder).TrimEnd('\\');
            string home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)+"\\";
            // A whole drive or the user's profile is not a project.
            if(root.Length<3||root.StartsWith(@"\\")||home.StartsWith(root+"\\",StringComparison.OrdinalIgnoreCase)||!Directory.Exists(root))return;
        }catch(Exception ex){if(ex is ArgumentException||ex is NotSupportedException||ex is IOException)return;throw;}
        var known=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string file in facts.Files)
            try{known.Add(Path.GetFullPath(Path.Combine(root,file)));}catch(ArgumentException){}catch(NotSupportedException){}catch(IOException){}
        DateTime from=facts.From.AddSeconds(-2),to=facts.To.AddMinutes(1);
        var found=new List<KeyValuePair<DateTime,string>>();
        var queue=new Queue<DirectoryInfo>();queue.Enqueue(new DirectoryInfo(root));
        var clock=Stopwatch.StartNew();
        while(queue.Count>0){
            stop.ThrowIfCancellationRequested();
            if(clock.Elapsed>limit){facts.Cut=true;break;}
            try{
                foreach(var item in queue.Dequeue().EnumerateFileSystemInfos()){
                    if((item.Attributes&(FileAttributes.ReparsePoint|FileAttributes.System))!=0||item.Name.StartsWith("."))continue;
                    var dir=item as DirectoryInfo;
                    if(dir!=null){if(!skipped.Contains(dir.Name,StringComparer.OrdinalIgnoreCase))queue.Enqueue(dir);continue;}
                    var time=item.LastWriteTimeUtc;
                    if(time>=from&&time<=to&&!known.Contains(item.FullName))
                        found.Add(new KeyValuePair<DateTime,string>(time,item.FullName.Substring(root.Length+1)));
                }
            }catch(IOException){facts.Cut=true;}catch(UnauthorizedAccessException){facts.Cut=true;}
             catch(System.Security.SecurityException){facts.Cut=true;}
        }
        if(found.Count>40)facts.Cut=true;
        facts.Changed.AddRange(found.OrderByDescending(f=>f.Key).Take(40).Select(f=>f.Value));
    }

#if TEST
    internal static bool CheckProjectFacts(){
        Func<int,byte[],byte[]> field=(n,b)=>new[]{(byte)(n<<3|2),(byte)b.Length}.Concat(b).ToArray();
        Func<string,byte[]> words=Encoding.UTF8.GetBytes;
        Func<string,string,byte[]> entry=(id,uri)=>field(1,field(1,words(id)).Concat(field(2,new byte[]{16,200,1}
            .Concat(uri==null?new byte[0]:field(9,field(1,words(uri)))).ToArray())).ToArray());
        var table=entry("a","file:///G:/x%20y/%E5%B1%95").Concat(entry("b",null)).ToArray();
        if(HubFolder(table,"a")!="G:\\x y\\\u5c55"||HubFolder(table,"b")!=null||HubFolder(table,"c")!=null||
            HubFolder(table.Take(9).ToArray(),"a")!=null)return false;
        string root=Path.Combine(Path.GetTempPath(),"AIRail-facts-"+Guid.NewGuid().ToString("N"));
        try{
            var start=new DateTime(2026,1,2,3,0,0,DateTimeKind.Utc);
            Action<string,int> put=(name,minutes)=>{
                string path=Path.Combine(root,name);Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path,"");File.SetLastWriteTimeUtc(path,start.AddMinutes(minutes));
            };
            string brief=Path.Combine(root,"transcript.jsonl"),whole=Path.Combine(root,"transcript_full.jsonl");
            Directory.CreateDirectory(root);
            if(Whole(brief)!=brief)return false;
            File.WriteAllText(whole,"x");
            if(Whole(brief)!=whole||Whole(root+"\\other.jsonl")!=root+"\\other.jsonl")return false;
            File.Delete(whole);
            put("old.txt",-9);put("edited.txt",1);put(@"sub\new.txt",2);put("last.txt",3);put("late.txt",20);
            put(@"node_modules\x.js",2);put(@".git\index",2);
            var facts=new ChatFacts{Folder=root,From=start,To=start.AddMinutes(5)};facts.Touch("edited.txt");
            Changed(facts,TimeSpan.FromSeconds(30),default(CancellationToken));
            if(string.Join("|",facts.Changed)!=@"last.txt|sub\new.txt"||facts.Cut)return false;
            var drive=new ChatFacts{Folder=Path.GetPathRoot(root),From=start,To=start.AddMinutes(5)};
            Changed(drive,TimeSpan.FromSeconds(30),default(CancellationToken));
            return drive.Changed.Count==0;
        }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
#endif
}
}
