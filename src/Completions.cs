using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using J=System.Collections.Generic.Dictionary<string,object>;

namespace AIRail {
internal sealed partial class Feed {
    // Independent from the optional summary panel. Establish a byte cursor without
    // parsing history. Keep only offsets and timestamps, never message contents.
    sealed class Cursor {
        internal long Next,Size;
        internal DateTime Modified,Created;
        internal bool? Desktop;
        internal bool CheckBoundary;
    }
    readonly Dictionary<string,Cursor> positions=new Dictionary<string,Cursor>(StringComparer.OrdinalIgnoreCase);
    readonly bool[] initialized=new bool[5];
    readonly DateTime openedAt=DateTime.UtcNow;
    static bool Completed(int app,J e){
        string type=Str(e,"type");
        if(app==0)return type=="event_msg"&&Str(Obj(e,"payload"),"type")=="task_complete";
        if(app==1){
            var calls=Val(e,"tool_calls") as System.Collections.ICollection;
            return type=="PLANNER_RESPONSE"&&Str(e,"status")=="DONE"&&(calls==null||calls.Count==0)&&!string.IsNullOrWhiteSpace(Str(e,"content"));
        }
        if(app==2)return type=="assistant"&&!Flag(e,"isMeta")&&!Flag(e,"isSidechain")&&Str(Obj(e,"message"),"stop_reason")=="end_turn";
        if(app==4){
            if(type!="message"||Str(e,"role")!="assistant"||Str(e,"status")!="completed")return false;
            var content=Val(e,"content") as System.Collections.IEnumerable;
            return content!=null&&content.OfType<J>().Any(p=>(Str(p,"type")=="output_text"||Str(p,"type")=="text")&&!string.IsNullOrWhiteSpace(Str(p,"text")));
        }
        return false;
    }
    static bool CodexSession(string meta){
        return !Regex.IsMatch(meta,@"""source""\s*:\s*\{\s*""subagent""")&&Regex.IsMatch(meta,@"""originator""\s*:\s*""Codex Desktop""|""source""\s*:\s*""vscode""",RegexOptions.IgnoreCase);
    }
    const int MaxCompletionRow=1024*1024;
    // Startup records only the file size. On the first append, recover the
    // unfinished row, stopping at the first LF encountered going backwards.
    static long LastRowStart(FileStream input,long boundary){
        long floor=Math.Max(0,boundary-MaxCompletionRow-1);
        var block=new byte[4096];
        while(boundary>floor){
            int count=(int)Math.Min(block.Length,boundary-floor);
            boundary-=count;input.Position=boundary;
            int read=0;
            while(read<count){
                int n=input.Read(block,read,count-read);
                if(n==0)throw new EndOfStreamException();
                read+=n;
            }
            int lf=Array.LastIndexOf(block,(byte)10,count-1,count);
            if(lf>=0)return boundary+lf+1;
        }
        // With no LF in the bounded prefix, any truncated row is over the limit.
        return floor;
    }
    bool CheckNew(FileInfo f,int app,bool baseline){
        if(!f.Exists||(f.Attributes&FileAttributes.ReparsePoint)!=0)return false;
        string path=f.FullName;
        Cursor cur;
        if(!positions.TryGetValue(path,out cur)||cur.Created!=f.CreationTimeUtc||cur.Size>f.Length){
            cur=new Cursor{Created=f.CreationTimeUtc};
            positions[path]=cur;
            if(baseline||f.LastWriteTimeUtc<openedAt){
                cur.Next=cur.Size=f.Length;cur.Modified=f.LastWriteTimeUtc;
                cur.CheckBoundary=app!=3&&cur.Next>0;
                return false;
            }
        }
        if(cur.Size==f.Length&&cur.Modified==f.LastWriteTimeUtc)return false;
        if(app==3){
            // Muse can write a result in stages. A result file can alert at most once.
            bool done=cur.Next==0&&MuseEvent(true,"outbox",Header(f),f.LastWriteTime).State=="已完成";
            if(done)cur.Next=Math.Max(1,f.Length);
            cur.Modified=f.LastWriteTimeUtc;cur.Size=f.Length;
            return done;
        }
        if(cur.Next>=f.Length||cur.Desktop==false){
            cur.Size=f.Length;cur.Modified=f.LastWriteTimeUtc;return false;
        }
        using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            long end=Math.Min(f.Length,input.Length);
            if(end<=cur.Next)return false;
            if(app<=1&&!cur.Desktop.HasValue){
                byte[] header=new byte[4096];int got=input.Read(header,0,(int)Math.Min(end,header.Length));
                int lf=Array.IndexOf(header,(byte)10,0,got);
                // UTF-8 character counts cannot tell us if an LF was written.
                if(lf<0&&got<header.Length)return false;
                string meta=Encoding.UTF8.GetString(header,0,lf<0?got:lf);
                cur.Desktop=app==0?CodexSession(meta):!HelperLog(meta);
                if(cur.Desktop==false)return false;
            }
            const int limit=3145728;
            long start=cur.Next;
            if(cur.CheckBoundary&&start>end-limit)start=LastRowStart(input,start);
            start=Math.Max(start,end-limit);
            input.Position=start;
            byte[] data=new byte[(int)(end-start)];int n=0;
            while(n<data.Length){int got=input.Read(data,n,data.Length-n);if(got==0)break;n+=got;}
            bool result=false;int left=0;
            string key=app==0?"task_complete":app==1?"PLANNER_RESPONSE":app==2?"end_turn":"completed";
            for(int i=0;i<n;i++){
                if(data[i]!=10)continue;
                int count=i-left;
                if(count>1&&count<=MaxCompletionRow){
                    string row=Encoding.UTF8.GetString(data,left,count);
                    if(row.IndexOf(key,StringComparison.Ordinal)>=0){
                        try{if(Completed(app,parser.Deserialize<J>(row)))result=true;}
                        catch(ArgumentException){}catch(InvalidOperationException){}catch(FormatException){}
                    }
                }
                left=i+1;
            }
            cur.CheckBoundary=false;
            cur.Next=start+left;cur.Modified=f.LastWriteTimeUtc;cur.Size=start+n;
            return result;
        }
    }
    IEnumerable<FileInfo> Results(){
        foreach(string dir in new[]{"MuseDirectDevice","MuseAgentBridge"}){
            var folder=new DirectoryInfo(Path.Combine(home,dir,"outbox"));
            if(!folder.Exists||(folder.Attributes&FileAttributes.ReparsePoint)!=0)continue;
            foreach(var f in folder.EnumerateFiles("*.result.json"))yield return f;
        }
    }
    internal DateTime[] Poll(){
        var changes=new DateTime[5];
        for(int app=0;app<5;app++){
            // These records come from Claude Code in VS Code, not from the
            // desktop app behind the icon.
            if(app==2)continue;
            try{
                foreach(var f in (app==3?Results():Files(app))){
                    try{
                        Cursor existing;
                        if(initialized[app]&&f.LastWriteTimeUtc<openedAt&&(!positions.TryGetValue(f.FullName,out existing)||existing.Size==f.Length))continue;
                        if(CheckNew(f,app,!initialized[app])){
                            DateTime now=DateTime.UtcNow;
                            DateTime when=LastEvent(f,app);
                            if(when<openedAt||when>now)when=now;
                            if(when>changes[app])changes[app]=when;
                        }
                    }catch(IOException){}catch(UnauthorizedAccessException){}
                }
                initialized[app]=true;
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        return changes;
    }
#if TEST
    internal static int[] CheckSamples(){
        var reader=new Feed();
        var matches=new int[5];
        for(int app=0;app<5;app++){
            try{
                var sample=(app==3?reader.Results():reader.Files(app)).OrderByDescending(f=>f.LastWriteTimeUtc).Take(20);
                foreach(var f in sample){
                    try{
                        var pos=new Cursor{Created=f.CreationTimeUtc};
                        reader.positions[f.FullName]=pos;
                        if(reader.CheckNew(f,app,false))matches[app]++;
                        if(matches[app]>=2)break;
                    }catch(IOException){}catch(UnauthorizedAccessException){}
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        return matches;
    }
    internal static bool VerifyCompletions(){
        var src=new Feed();
        var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"completion-test.jsonl");
        string answer="{\"type\":\"message\",\"role\":\"assistant\",\"status\":\"completed\",\"content\":[{\"type\":\"output_text\",\"text\":\"test\"}]}";
        File.WriteAllText(path,answer+"\n");
        if(src.CheckNew(new FileInfo(path),4,true))return false;
        File.AppendAllText(path,"{\"type\":\"function_call\"}\n"+answer.Substring(0,25));
        if(src.CheckNew(new FileInfo(path),4,false))return false;
        File.AppendAllText(path,answer.Substring(25)+"\n");
        if(!src.CheckNew(new FileInfo(path),4,false)||src.CheckNew(new FileInfo(path),4,false))return false;
        File.AppendAllText(path,"{\"type\":\"function_call_result\",\"status\":\"completed\"}\n");
        if(src.CheckNew(new FileInfo(path),4,false))return false;
        // A damaged row must neither escape nor hide the reply after it.
        File.AppendAllText(path,answer.Replace("\"test\"","\"\\uZZZZ\"")+"\n"+answer+"\n");
        if(!src.CheckNew(new FileInfo(path),4,false)||src.CheckNew(new FileInfo(path),4,false))return false;
        // The baseline falls inside a UTF-8 character, several blocks into
        // a reply. Only the new row should alert, and only after its LF.
        src=new Feed();
        string log=answer+"\r\n"+answer.Replace("test",new string('x',4800)+"中文");
        byte[] bytes=Encoding.UTF8.GetBytes(log);
        int split=Encoding.UTF8.GetByteCount(log.Substring(0,log.IndexOf('中')))+1;
        using(var output=File.Create(path))output.Write(bytes,0,split);
        if(src.CheckNew(new FileInfo(path),4,true))return false;
        using(var output=File.Open(path,FileMode.Append))output.Write(bytes,split,bytes.Length-split);
        if(src.CheckNew(new FileInfo(path),4,false))return false;
        File.AppendAllText(path,"\r\n");
        if(!src.CheckNew(new FileInfo(path),4,false)||src.CheckNew(new FileInfo(path),4,false))return false;
        // The identifying field can arrive after a non-ASCII project name.
        src=new Feed();
        File.WriteAllText(path,"");
        if(src.CheckNew(new FileInfo(path),0,true))return false;
        File.AppendAllText(path,"{\"type\":\"session_meta\",\"payload\":{\"cwd\":\"中文项目\",");
        if(src.CheckNew(new FileInfo(path),0,false))return false;
        File.AppendAllText(path,"\"originator\":\"Codex Desktop\"}}\n{\"type\":\"event_msg\",\"payload\":{\"type\":\"task_complete\"}}\n");
        if(!src.CheckNew(new FileInfo(path),0,false)||src.CheckNew(new FileInfo(path),0,false))return false;
        Func<int,string,bool> done=(app,json)=>Completed(app,src.parser.Deserialize<J>(json.Replace('\'','"')));
        return done(0,"{'type':'event_msg','payload':{'type':'task_complete'}}")
            &&!done(0,"{'type':'event_msg','payload':{'type':'turn_aborted'}}")
            &&done(1,"{'type':'PLANNER_RESPONSE','status':'DONE','content':'ok'}")
            &&!done(1,"{'type':'PLANNER_RESPONSE','status':'DONE','content':'ok','tool_calls':[{}]}")
            &&done(2,"{'type':'assistant','message':{'stop_reason':'end_turn'}}")
            &&!done(2,"{'type':'assistant','isSidechain':true,'message':{'stop_reason':'end_turn'}}");
    }
#endif
}
}
