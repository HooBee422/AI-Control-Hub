using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using J=System.Collections.Generic.Dictionary<string,object>;

namespace AIRail {
internal sealed class Activity {
    public int App;
    public DateTime Time;
    public string Title="",Text="",State="",Source="",Id="",Folder="";
    // Bound to the scanned file, never looked up again by title or list position.
    internal string LogPath;
    public bool Running {get {return State=="进行中"||State=="有活动"||State=="排队中";}}
    public string Tone {get{return Running?"#1470CC":(State=="已回复"||State=="已完成")?"#188467":State=="已中断"||State=="异常"||State=="失败"?"#B55A2E":"#757B84";}}
    public Activity(int app,DateTime time){ App=app;Time=time; }
    // The apps' own links to one conversation. Antigravity has none, and a
    // Muse row is a device job. The id is read from a file, so check it.
    public string Link{get{
        string root=App==0?"codex://threads/":App==4?"workbuddy://chat/":App==2&&Source==Feed.Editor?"vscode://anthropic.claude-code/open?session=":null;
        Guid id;
        return root!=null&&Guid.TryParseExact(Id,"D",out id)?root+id.ToString("D"):null;
    }}
    public Activity Copy(){return (Activity)MemberwiseClone();}
    public string Age {
        get { if(Time==DateTime.MinValue)return "";var span=DateTime.Now-Time; if(span.TotalMinutes<1)return "刚刚";if(span.TotalMinutes<60)return Math.Floor(span.TotalMinutes)+" 分钟前";
            if(Time.Date==DateTime.Today)return Time.ToString("HH:mm");return Time.ToString("M/d HH:mm");}
    }
}
internal sealed partial class Feed {
    sealed class Saved {public long Bytes;public DateTime Stamp;public Activity Item;}
    readonly Dictionary<string,Saved> cache=new Dictionary<string,Saved>(StringComparer.OrdinalIgnoreCase);
    readonly JavaScriptSerializer parser=new JavaScriptSerializer {MaxJsonLength=1024*1024,RecursionLimit=48};
    readonly string home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    static object Val(J obj,string k){object v;return obj!=null&&obj.TryGetValue(k,out v)?v:null;}
    static J Obj(J obj,string k){return Val(obj,k) as J;}
    static string Str(J obj,string k){return Val(obj,k) as string??"";}
    static bool Flag(J obj,string k){return true.Equals(Val(obj,k));}
    static string Parts(J obj) {
        if(Str(obj,"content")!="")return Str(obj,"content");
        var a=Val(obj,"content") as System.Collections.IEnumerable;
        if(a==null)return "";
        return string.Join(" ",a.OfType<J>().Where(x=>new[]{"text","Text","input_text","output_text"}.Contains(Str(x,"type"))).Select(x=>Str(x,"text")).Where(s=>!s.StartsWith("# AGENTS.md")&&!s.StartsWith("<environment_context>")&&!s.StartsWith("<system-reminder>")&&!s.StartsWith("<ide_")).ToArray());
    }
    const string Credential=@"(?i)(?:(?<![a-z])(?:password|passwd|pwd|token|secret|api[_-]?key|bearer)|密码|密钥|口令)[""'”’]?\s*(?:(?:is|是|为|[:=：])\s*)*";
    static string Clean(string s) {
        if(string.IsNullOrWhiteSpace(s))return "";
        s=s.Substring(0,Math.Min(s.Length,3000));
        if(Regex.IsMatch(s,@"(?i)验证码|校验码|动态码|短信口令|一次性密码|\botp\b|verification code|one.time (?:password|code)|\bsk-[a-z0-9_-]{12,}"))return "敏感信息已隐藏";
        // Quoted values can contain spaces, escaped quotes and line breaks.
        // An incomplete or truncated quote must not reveal the remaining words.
        if(Regex.IsMatch(s,Credential+@"[""'“‘「『]"))return "敏感信息已隐藏";
        // Redact complete keys before runs of digits can split them.
        s=Regex.Replace(s,@"(?<![A-Za-z0-9])(?:AKIA|ASIA)[A-Z0-9]{16}(?![A-Za-z0-9])","•••");
        s=Regex.Replace(s,@"(?<!\d)\d{6,}(?!\d)","•••");
        s=Regex.Replace(s,@"(?s)<(?:system-reminder|environment_context|ide_opened_file)>.*?(?:</(?:system-reminder|environment_context|ide_opened_file)>|$)"," ");
        s=Regex.Replace(s,@"(?i)(?:https?://|[a-z]:[\\/])\S+","…");
        s=Regex.Replace(s,Credential+@"\S+","•••");
        s=Regex.Replace(s,@"(?i)(?<![a-z])pin\s*码?\s*(?:(?:is|是|为|[:=：])\s*)*\d{4,}","•••");
        // Mobile and card numbers written in groups. Dates stay readable.
        s=Regex.Replace(s,@"(?<!\d)(?:\+?86[ -]?)?1[3-9]\d[ -]?\d{4}[ -]?\d{4}(?!\d)|(?<!\d)\d{4}(?:[ -]\d{4}){2,4}(?:[ -]\d{1,3})?(?!\d)","•••");
        s=Regex.Replace(s,@"[\w+-]{28,}|[\w.+-]+@[\w.-]+\.\w+","•••",RegexOptions.ECMAScript);
        s=Regex.Replace(s,@"!?\[([^\]]{1,120})\]\([^)]*\)","$1");
        s=Regex.Replace(s,@"\s+"," ").Replace("**","").Replace("\u0060","").Trim(' ','#','-','*');
        return s.Length<=124?s:s.Substring(0,123)+"…";
    }
#if TEST
    internal static bool CheckRedaction(){
        foreach(string text in new[]{"password: \"sample test 42\"","密码为“sample 测试”","token='demo trailing",
            "{\"api_key\": \"example \\\"quoted\\\" last\"}","口令是「示例 123」"})
            if(Clean(text)!="敏感信息已隐藏")return false;
        if(Clean("key AKIA123456XYZ1234500")!="key •••")return false;
        foreach(string text in new[]{"password is Qx7secret","密码 是 Qx7secret","密码是Qx7secret","password: Qx7secret","{\"password\": \"Qx7secret\"}",
            "access_token=Qx7secret","密钥 为：Qx7secret","key AKIAQX7SECRETQX7SECR","PIN 4821","电话 138 0013 8000","电话 +86 138-0013-8000","卡号 6222 0212 3456 7890 123"}){
            string shown=Clean(text);
            if(shown.IndexOf("Qx7",StringComparison.OrdinalIgnoreCase)>=0||Regex.IsMatch(shown,@"\d{3}"))return false;
        }
        foreach(string text in new[]{"2026-12-26 修改展厅入口","尺寸 1200 x 2400，第 3 版","shipping 的地址栏"})
            if(Clean(text)!=text)return false;
        return true;
    }
#endif
    static void Begin(Activity a,string title) {a.State=a.App==0?"进行中":"有活动";a.Title=Clean(title);a.Text="";}
    static void Reply(Activity a,string text){a.State="已回复";a.Text=Clean(text);}
    internal static void Event(Activity a,J e) {
        if(a.App==4){Buddy(a,e);return;}
        var type=Str(e,"type");
        if(a.App==0){
            var p=Obj(e,"payload");var kind=Str(p,"type");
            if(type=="response_item"&&kind=="message"&&Str(p,"role")=="user"&&a.Title==""){
                string text=Parts(p);
                if(text.Trim().Length>0&&!text.StartsWith("<"))a.Title=Clean(text);
            }
            if(type!="event_msg")return;
            if(kind=="task_started")Begin(a,"");
            if(kind=="user_message")Begin(a,Str(p,"message"));
            if(kind=="item_completed"){
                var it=Obj(p,"item");
                if(Str(it,"type")=="UserMessage")Begin(a,Parts(it));
                if(Str(it,"type")=="AgentMessage"&&Str(it,"phase")=="commentary")a.Text=Clean(Parts(it));
            }
            if(kind=="task_complete")Reply(a,Str(p,"last_agent_message"));
            if(kind=="turn_aborted"||kind=="task_aborted"){a.State="已中断";a.Text="";}
        }
        if(a.App==1){
            if(type=="USER_INPUT"&&Str(e,"source")=="USER_EXPLICIT"){
                var m=Regex.Match(Str(e,"content"),@"(?s)<USER_REQUEST>(.*?)</USER_REQUEST>");
                Begin(a,m.Success?m.Groups[1].Value:"");
            }
            if(type=="PLANNER_RESPONSE"){
                var calls=Val(e,"tool_calls") as System.Collections.ICollection;
                if(Str(e,"status")=="DONE"&&(calls==null||calls.Count==0)&&Str(e,"content").Trim()!="")Reply(a,Str(e,"content"));
                else { a.State="有活动";a.Text=""; }
            }
            if(type=="GENERIC"&&Str(e,"source")=="MODEL"){a.State="有活动";a.Text="";}
            if(type=="PLANNER_RESPONSE"&&Str(e,"status")=="ERROR"){a.State="异常";a.Text="";}
        }
        if(a.App==2){
            if(Flag(e,"isSidechain")||Flag(e,"isMeta")||Flag(e,"isCompactSummary"))return;
            if(Str(e,"entrypoint")!="")a.Source=Str(e,"entrypoint");
            var msg=Obj(e,"message");
            if(type=="user"&&Val(e,"toolUseResult")==null&&Val(e,"sourceToolAssistantUUID")==null){
                var s=Regex.Replace(Parts(msg),@"</?pasted_content[^>]*>"," ").Trim();
                if(s.StartsWith("[Request interrupted")){a.State="已中断";a.Text="";}
                else if(s.Length>0&&!s.StartsWith("<"))Begin(a,s);
            }
            if(type=="last-prompt"&&a.Title=="")a.Title=Clean(Str(e,"lastPrompt"));
            if(type=="assistant"){
                if(Flag(e,"isApiErrorMessage")){a.State="异常";a.Text="";}
                else if(Str(msg,"stop_reason")=="end_turn"||Str(msg,"stop_reason")=="stop_sequence"){
                    var body=Parts(msg);
                    if(body.Length>0||a.State!="已回复")Reply(a,body);
                } else {a.State="有活动";a.Text="";}
            }
            // Opening or closing a conversation also writes to its log.
            DateTime at;
            if((type=="user"||type=="assistant")&&DateTime.TryParse(Str(e,"timestamp"),System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal|System.Globalization.DateTimeStyles.AssumeUniversal,out at))a.Time=at.ToLocalTime();
        }
    }
    static bool Relevant(int kind,string line){
        if(line.Length>1024*1024||line.Length<2)return false;
        string h=line.Substring(0,Math.Min(line.Length,800));
        if(kind==4)return Regex.IsMatch(h,@"""type""\s*:\s*""(message|function_call|function_call_result)""");
        if(kind==0) return (h.Contains("\"event_msg\"")&&Regex.IsMatch(h,@"""(task_started|task_complete|turn_aborted|task_aborted|user_message|UserMessage|AgentMessage)""")) ||
            (h.Contains("\"response_item\"")&&h.Contains("\"message\"")&&h.Contains("\"user\""));
        if(kind==1)return Regex.IsMatch(h,@"""(USER_INPUT|PLANNER_RESPONSE|GENERIC)""");
        return Regex.IsMatch(h,@"""(user|assistant|last-prompt)""");
    }
    static IEnumerable<FileInfo> Logs(DirectoryInfo root,string suffix) {
        if(!root.Exists)return new FileInfo[0];
        var all=new List<FileInfo>();
        foreach(var dir in root.EnumerateDirectories()){
            if((dir.Attributes&FileAttributes.ReparsePoint)!=0)continue;
            if(suffix==null)all.AddRange(dir.GetFiles("*.jsonl",SearchOption.TopDirectoryOnly));
            else {
                var f=new FileInfo(Path.Combine(dir.FullName,suffix));
                if(f.Exists)all.Add(f);
            }
        }
        return all;
    }
    // While a program keeps its log open, a directory listing still reports
    // the size and time from before. Ask each file itself.
    IEnumerable<FileInfo> Files(int k) {
        foreach(var f in Listed(k)){f.Refresh();yield return f;}
    }
    // Codex can leave the file time at the start of a conversation for hours.
    // Its rows begin with their own time, so the last one is the real time.
    static DateTime? Stamp(string row){
        var m=Regex.Match(row.Substring(0,Math.Min(row.Length,80)),@"^\{""timestamp""\s*:\s*""([^""]{10,40})""");
        DateTime t;
        return m.Success&&DateTime.TryParse(m.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AdjustToUniversal|System.Globalization.DateTimeStyles.AssumeUniversal,out t)?t:(DateTime?)null;
    }
    sealed class Ending {internal long Bytes;internal DateTime Stamp,Time;}
    readonly Dictionary<string,Ending> endings=new Dictionary<string,Ending>(StringComparer.OrdinalIgnoreCase);
    DateTime LastEvent(FileInfo f,int kind){
        if(!f.Exists)return DateTime.MinValue;
        if(kind!=0||DateTime.UtcNow-f.LastWriteTimeUtc>TimeSpan.FromDays(30))return f.LastWriteTimeUtc;
        Ending known;
        if(endings.TryGetValue(f.FullName,out known)&&known.Bytes==f.Length&&known.Stamp==f.LastWriteTimeUtc)return known.Time;
        DateTime? time=null;
        try{
            using(var input=new FileStream(f.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            foreach(int size in new[]{16384,3145728}){
                long start=Math.Max(0,input.Length-size);
                input.Position=start;
                var data=new byte[(int)(input.Length-start)];int n=0;
                while(n<data.Length){int got=input.Read(data,n,data.Length-n);if(got<=0)break;n+=got;}
                // The first piece may start inside a row.
                var rows=Encoding.UTF8.GetString(data,0,n).Split('\n');
                for(int i=rows.Length-1;i>=(start>0?1:0)&&time==null;i--)time=Stamp(rows[i]);
                if(time!=null||start==0)break;
            }
        }catch(IOException){return f.LastWriteTimeUtc;}catch(UnauthorizedAccessException){return f.LastWriteTimeUtc;}
        var result=time??f.LastWriteTimeUtc;
        endings[f.FullName]=new Ending{Bytes=f.Length,Stamp=f.LastWriteTimeUtc,Time=result};
        return result;
    }
    // Antigravity logs its helpers next to the user's conversations. Their
    // first row is a system message, not something the user asked.
    static bool HelperLog(string header){
        return Regex.IsMatch(header.Substring(0,Math.Min(header.Length,300)),@"""type""\s*:\s*""SYSTEM_MESSAGE""");
    }
    IEnumerable<FileInfo> Listed(int k) {
        string path=Environment.GetEnvironmentVariable("CODEX_HOME");
        if(string.IsNullOrWhiteSpace(path))path=Path.Combine(home,".codex");
        if(k==0) {
            var all=new List<FileInfo>();
            var sessions=new DirectoryInfo(Path.Combine(path,"sessions"));
            if(sessions.Exists)foreach(var y in sessions.GetDirectories("20??"))
                foreach(var m in y.GetDirectories("??"))all.AddRange(Logs(m,null));
            return all.Where(f=>f.Name.StartsWith("rollout-",StringComparison.OrdinalIgnoreCase));
        }
        if(k==4)return Logs(new DirectoryInfo(Path.Combine(home,".workbuddy","projects")),null);
        if(k==1)return Logs(new DirectoryInfo(Path.Combine(home,".gemini","antigravity","brain")),@".system_generated\logs\transcript.jsonl");
        return Logs(new DirectoryInfo(Path.Combine(home,".claude","projects")),null);
    }
    // Rows name the current folder, which can be a subfolder by then. Claude
    // names the directory of its logs after the one it was started in.
    string StartFolder(string rows,string project,bool top){
        string first="";
        foreach(Match m in Regex.Matches(rows,@"""cwd""\s*:\s*(""(?:[^""\\]|\\.){1,600}"")")){
            string dir;
            try{dir=parser.Deserialize<string>(m.Groups[1].Value);}catch(ArgumentException){continue;}
            if(string.Equals(Regex.Replace(dir,"[^A-Za-z0-9]","-"),project,StringComparison.OrdinalIgnoreCase))return dir;
            if(first=="")first=dir;
        }
        // Long names are shortened there. The first row is right as well.
        return top?first:"";
    }
    Activity Read(FileInfo file,int kind) {
        Saved last;cache.TryGetValue(file.FullName,out last);
        if(last!=null&&last.Stamp==file.LastWriteTimeUtc&&last.Bytes==file.Length)return last.Item;
        var a=new Activity(kind,file.LastWriteTime){LogPath=file.FullName};
        using(var input=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            long length=Math.Min(file.Length,input.Length);
            if(kind==4||kind==2)a.Id=Path.GetFileNameWithoutExtension(file.Name);
            if(kind==2&&last!=null&&last.Item!=null)a.Folder=last.Item.Folder;
            else if(kind==2){
                // The folder that the conversation was started in.
                byte[] first=new byte[65536];int count=input.Read(first,0,first.Length);
                a.Folder=StartFolder(Encoding.UTF8.GetString(first,0,count),file.Directory.Name,true);
            }
            if(kind==1&&last==null){
                byte[] first=new byte[1024];int count=input.Read(first,0,first.Length);
                if(HelperLog(Encoding.UTF8.GetString(first,0,count).Split('\n')[0]))a.Source="helper";
            }
            if(kind==0){
                byte[] first=new byte[4096];int count=input.Read(first,0,first.Length);
                string meta=Encoding.UTF8.GetString(first,0,count).Split('\n')[0];
                if(Regex.IsMatch(meta,@"""source""\s*:\s*\{\s*""subagent""") || !Regex.IsMatch(meta,@"""originator""\s*:\s*""Codex Desktop""|""source""\s*:\s*""vscode""",RegexOptions.IgnoreCase)){
                    cache[file.FullName]=new Saved{Stamp=file.LastWriteTimeUtc,Bytes=length};return null;
                }
                // A resumed conversation continues in a new file with the same id.
                a.Id=Regex.Match(meta,@"""id""\s*:\s*""([0-9a-fA-F-]{36})""").Groups[1].Value;
            }
            const int cap=3145728;
            bool incremental=last!=null&&last.Item!=null&&length>last.Bytes&&length-last.Bytes<cap;
            long start=incremental?last.Bytes:Math.Max(0,length-cap);
            if(last!=null&&last.Item!=null&&kind==1)a.Source=last.Item.Source;
            if(incremental){a=last.Item.Copy();if(kind!=2)a.Time=file.LastWriteTime;}
            input.Position=start;
            byte[] tail=new byte[(int)(length-start)];int n=0;
            while(n<tail.Length){int got=input.Read(tail,n,tail.Length-n);if(got<=0)break;n+=got;}
            if(n==0)return null;
            int through=Array.LastIndexOf(tail,(byte)10,n-1,n)+1;
            if(through==0)return last==null?null:last.Item;
            string part=Encoding.UTF8.GetString(tail,0,through);
            if(kind==2&&a.Folder=="")a.Folder=StartFolder(part,file.Directory.Name,false);
            var rows=part.Split('\n');
            DateTime? told=null;
            for(int i=(start>0&&!incremental)?1:0;i<rows.Length;i++){
                try{
                    if(!Relevant(kind,rows[i]))continue;
                    if(kind==0)told=Stamp(rows[i])??told;
                    Event(a,parser.Deserialize<J>(rows[i]));
                }catch(ArgumentException){}catch(InvalidOperationException){}catch(FormatException){}
            }
            if(kind==0){
                // At work, any row counts. Afterwards, keep the time of the reply.
                DateTime? newest=null;
                for(int i=rows.Length-1;i>=0&&newest==null;i--)newest=Stamp(rows[i]);
                if(a.Running&&newest!=null)a.Time=newest.Value.ToLocalTime();
                else if(told!=null)a.Time=told.Value.ToLocalTime();
                else if(newest!=null)a.Time=incremental?last.Item.Time:newest.Value.ToLocalTime();
            }
            cache[file.FullName]=new Saved{Item=a,Bytes=start+through,Stamp=file.LastWriteTimeUtc};
            return a;
        }
    }
    // Apps that seem to be working, judged by the local records only. Claude
    // Code in an editor or a terminal does not end with the desktop app.
    // With editor, the tasks in VS Code count as well: it closes too.
    internal const string Editor="claude-vscode";
    static bool BusyDesktop(Activity a,bool editor){
        return a.Running&&(a.App!=2||a.Source.IndexOf("desktop",StringComparison.OrdinalIgnoreCase)>=0||editor&&a.Source==Editor);
    }
    internal static int[] Working(IEnumerable<Activity> items,bool editor=false){
        return items.Where(a=>BusyDesktop(a,editor)).Select(a=>a.App).Distinct().ToArray();
    }
    // The sidebar can keep displaying partial results. A quit check also
    // needs to know which applications could not be checked reliably.
    internal sealed class QuitCheck {
        internal readonly int[] Apps;
        internal bool Editor;
        internal readonly HashSet<int> Unreadable=new HashSet<int>();
        internal int[] Busy;
        internal QuitCheck(int[] apps){Apps=apps;}
    }
    // Codex keeps conversation names in a separate index. A conversation
    // opened by another agent has no user message to take a title from.
    Dictionary<string,string> threadNames=new Dictionary<string,string>();
    DateTime threadNamesAt;
    string ThreadName(string id){
        if(id=="")return "";
        try{
            string root=Environment.GetEnvironmentVariable("CODEX_HOME");
            if(string.IsNullOrWhiteSpace(root))root=Path.Combine(home,".codex");
            var index=new FileInfo(Path.Combine(root,"session_index.jsonl"));
            if(!index.Exists)return "";
            if(index.LastWriteTimeUtc!=threadNamesAt){
                var names=new Dictionary<string,string>();
                using(var input=new FileStream(index.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using(var reader=new StreamReader(input,Encoding.UTF8)){
                    string line;
                    while((line=reader.ReadLine())!=null)
                        try{var row=parser.Deserialize<J>(line);if(Str(row,"id")!="")names[Str(row,"id")]=Str(row,"thread_name");}
                        catch(ArgumentException){}catch(InvalidOperationException){}catch(FormatException){}
                }
                threadNames=names;threadNamesAt=index.LastWriteTimeUtc;
            }
            string name;
            return threadNames.TryGetValue(id,out name)?Clean(name):"";
        }catch(IOException){return "";}catch(UnauthorizedAccessException){return "";}
    }
    // How many recent conversations to list for each app, set by the user.
    internal int[] Rows;
    internal Activity[] Scan(bool includeClaude=true,QuitCheck check=null) {
        var items=new List<Activity>();var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unreadable=check==null?null:check.Unreadable;
        for(int k=0;k<5;k++)try {
            if(check!=null&&!check.Apps.Contains(k))continue;
            if(k==2&&!includeClaude)continue;
            if(k==3){var muse=Muse(unreadable);if(muse!=null)items.Add(muse);continue;}
            var recent=new List<Activity>();var shown=new HashSet<string>();
            int want=Rows==null?1:Math.Max(1,Rows[k]);
            // Codex writes many helper sessions between real conversations.
            // The sidebar must look past them, so only its rows are counted.
            foreach(var log in Files(k).Select(x=>new{File=x,Time=LastEvent(x,k)}).OrderByDescending(x=>x.Time).Take(check==null?int.MaxValue:k==0?60:10)){
                var f=log.File;var idle=DateTime.UtcNow-log.Time;
                // Nothing further down can be at work or have a newer reply.
                if(recent.Count>=want&&idle>TimeSpan.FromMinutes(10)&&
                    log.Time.ToLocalTime()<recent.OrderByDescending(a=>a.Time).ElementAt(want-1).Time)break;
                if(idle>TimeSpan.FromDays(7))break;
                if(check!=null&&k!=4&&idle>TimeSpan.FromMinutes(10))break;
                seen.Add(f.FullName);
                try{
                    var raw=Read(f,k);
                    if(raw==null||raw.State==""||(raw.Title==""&&raw.Text==""&&!(check!=null&&raw.Running)))continue;
                    // Other programs run Claude Code in the background as well.
                    if(k==2&&check==null&&raw.Source!=Editor)continue;
                    var a=raw.Copy();if(DateTime.Now-a.Time>TimeSpan.FromDays(7))continue;
                    if(a.Running&&DateTime.Now-a.Time>TimeSpan.FromMinutes(10))a.State="待核实";
                    if(check==null&&(a.Source=="helper"&&a.Title==""||a.Id!=""&&!shown.Add(a.Id)))continue;
                    if(a.Title==""&&k==0&&check==null)a.Title=ThreadName(a.Id);
                    if(a.Title=="")a.Title="最近对话";
                    if(check!=null){
                        if(!BusyDesktop(a,check.Editor))continue;
                        items.Add(a);break;
                    }
                    recent.Add(a);
                }catch(IOException){if(unreadable!=null)unreadable.Add(k);}
                 catch(UnauthorizedAccessException){if(unreadable!=null)unreadable.Add(k);}
            }
            // The chosen number of rows, plus everything that is still at work.
            // Merely opening an old conversation does not make it recent.
            var latest=recent.OrderByDescending(a=>a.Time).Take(want).ToList();
            items.AddRange(recent.Where(a=>a.Running||latest.Contains(a)));
        }catch{if(unreadable!=null)unreadable.Add(k);}
        foreach(var name in cache.Keys.Where(s=>!seen.Contains(s)).ToList())cache.Remove(name);
        foreach(var name in endings.Keys.Where(s=>!File.Exists(s)).ToList())endings.Remove(name);
        if(check!=null)return items.ToArray();
        for(int i=0;i<5;i++){
            int k=i;
            if(k==2&&!includeClaude)continue;
            if(!items.Any(t=>t.App==k))items.Add(new Activity(k,DateTime.MinValue){Title="近 7 天暂无可用记录",State="暂无记录"});
        }
        return items.OrderByDescending(a=>a.Running).ThenByDescending(a=>a.Time).ToArray();
    }
#if TEST
    // The file time stays at the start of the conversation, as Codex leaves
    // it, and the log is still open. Rows decide the order, age and state.
    internal static bool CheckLogTimes(){
        string previous=Environment.GetEnvironmentVariable("CODEX_HOME");
        string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"feed-"+Guid.NewGuid().ToString("N"));
        var day=Directory.CreateDirectory(Path.Combine(root,@"sessions\2026\01\01"));
        try{
            Environment.SetEnvironmentVariable("CODEX_HOME",root);
            var now=DateTime.UtcNow;
            string id="00000000-0000-0000-0000-000000000007";
            Func<double,string> at=minutes=>"{\"timestamp\":\""+now.AddMinutes(-minutes).ToString("o")+"\",";
            Func<string,double,string> head=(own,minutes)=>at(minutes)+"\"payload\":{\"id\":\""+own+"\",\"originator\":\"Codex Desktop\",\"source\":\"vscode\"}}\n";
            Func<double,string,string> ask=(minutes,text)=>at(minutes)+"\"type\":\"event_msg\",\"payload\":{\"type\":\"user_message\",\"message\":\""+text+"\"}}\n";
            Func<double,string> done=minutes=>at(minutes)+"\"type\":\"event_msg\",\"payload\":{\"type\":\"task_complete\",\"last_agent_message\":\"reply\"}}\n";
            Func<double,string> step=minutes=>at(minutes)+"\"type\":\"response_item\",\"payload\":{\"type\":\"function_call\"}}\n";
            Action<string,string,double> save=(name,text,minutes)=>{
                string path=Path.Combine(day.FullName,"rollout-test-"+name+".jsonl");
                File.WriteAllText(path,text);File.SetLastWriteTimeUtc(path,now.AddMinutes(-minutes));
            };
            save("long",head(id.Replace('7','8'),200)+ask(199,"long")+step(1),200);
            save("early",head(id,90)+ask(89,"early")+done(80),90);
            save("later",head(id,60)+ask(59,"later")+done(30)+at(2)+"\"type\":\"event_msg\",\"payload\":{\"type\":\"thread_settings_applied\"}}\n",60);
            save("other",head(id.Replace('7','9'),25)+ask(24,"other")+done(20),25);
            // The resumed one is at work in its older file only on paper.
            save("early",head(id,90)+ask(89,"early")+step(5),90);
            Func<Activity[]> list=()=>new Feed().Scan(includeClaude:false).Where(a=>a.App==0).ToArray();
            var rows=list();
            if(rows.Length!=1||rows[0].Title!="long"||!rows[0].Running)return false;
            // Quitting must notice a task that has been running for hours.
            if(!Working(new Feed().Scan(check:new QuitCheck(new[]{0}))).SequenceEqual(new[]{0}))return false;
            // Opened again two minutes ago, but its reply is the older one.
            File.Delete(Path.Combine(day.FullName,"rollout-test-long.jsonl"));
            rows=list();
            if(rows.Length!=1||rows[0].Title!="other"||rows[0].State!="已回复")return false;
            File.Delete(Path.Combine(day.FullName,"rollout-test-other.jsonl"));
            rows=list();
            if(rows.Length!=1||rows[0].Title!="later"||Math.Abs((rows[0].Time.ToUniversalTime()-now.AddMinutes(-30)).TotalSeconds)>1)return false;
            bool partial;
            var selected=ReadChat(rows[0],out partial);
            if(selected.Count!=2||selected[0].Text!="later"||selected[1].Text!="reply")return false;
            // The part before it was resumed belongs to the same conversation.
            string before=Path.Combine(day.FullName,"rollout-2020-01-01T00-00-00-"+id+".jsonl"),after=Path.Combine(day.FullName,"rollout-2020-01-02T00-00-00-"+id+"_"+id+".jsonl");
            File.WriteAllText(before,head(id,9)+ask(9,"first"));File.WriteAllText(after,head(id,8)+ask(8,"second"));
            selected=ReadChat(new Activity(0,now){LogPath=after,Id=id},out partial);
            File.Delete(before);File.Delete(after);
            if(string.Join("|",selected.Select(l=>l.Text))!="first|second")return false;
            string open=Path.Combine(day.FullName,"rollout-test-open.jsonl");
            var bytes=Encoding.UTF8.GetBytes(head(id.Replace('7','6'),5)+ask(4,"open"));
            using(var writer=new FileStream(open,FileMode.Create,FileAccess.Write,FileShare.ReadWrite)){
                writer.Write(bytes,0,bytes.Length);writer.Flush();
                var feed=new Feed();
                if(feed.Files(0).First(f=>f.FullName==open).Length!=bytes.Length)return false;
                if(!feed.Scan(includeClaude:false).Any(a=>a.Title=="open"&&a.Running))return false;
            }
            // Antigravity helpers: known by their first row, without an alert.
            string reply="{\"step_index\":1,\"source\":\"MODEL\",\"type\":\"PLANNER_RESPONSE\",\"status\":\"DONE\",\"content\":\"ok\"}\n";
            string helper=Path.Combine(root,"helper.jsonl"),mine=Path.Combine(root,"mine.jsonl");
            File.WriteAllText(helper,"{\"step_index\":0,\"source\":\"SYSTEM\",\"type\":\"SYSTEM_MESSAGE\",\"content\":\"x\"}\n"+reply);
            File.WriteAllText(mine,"{\"step_index\":0,\"source\":\"USER_EXPLICIT\",\"type\":\"USER_INPUT\",\"content\":\"<USER_REQUEST>hi</USER_REQUEST>\"}\n"+reply);
            var src=new Feed();
            if(src.Read(new FileInfo(helper),1).Source!="helper"||src.Read(new FileInfo(mine),1).Source!="")return false;
            foreach(var path in new[]{helper,mine})File.SetLastWriteTimeUtc(path,now.AddMinutes(1));
            return !src.CheckNew(new FileInfo(helper),1,false)&&src.CheckNew(new FileInfo(mine),1,false);
        }finally{
            Environment.SetEnvironmentVariable("CODEX_HOME",previous);
            Directory.Delete(root,true);
        }
    }
    internal static bool CheckFolders(){
        string home=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"G--only"),path=Path.Combine(home,"folders.jsonl");
        try{
            Directory.CreateDirectory(home);
            string row="{\"type\":\"user\",\"entrypoint\":\"claude-vscode\",\"cwd\":\"G:\\\\NAME\",\"message\":{\"role\":\"user\",\"content\":\"hi\"}}\n";
            string filler="{\"type\":\"attachment\",\"x\":\""+new string('x',70000)+"\"}\n";
            File.WriteAllText(path,row.Replace("NAME","first")+row.Replace("NAME","later"));
            var feed=new Feed();
            if(feed.Read(new FileInfo(path),2).Folder!="G:\\first")return false;
            // So much at once that only the end is read again.
            File.AppendAllText(path,string.Concat(Enumerable.Repeat(filler,50))+row.Replace("NAME","later"));
            if(feed.Read(new FileInfo(path),2).Folder!="G:\\first")return false;
            File.WriteAllText(path,filler+row.Replace("NAME","only\\\\scripts")+row.Replace("G:\\\\NAME","/g/only")+row.Replace("NAME","only"));
            return new Feed().Read(new FileInfo(path),2).Folder=="G:\\only";
        }finally{File.Delete(path);Directory.Delete(home);}
    }
    internal static bool CheckLatestRows(){
        string previous=Environment.GetEnvironmentVariable("CODEX_HOME");
        string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"feed-"+Guid.NewGuid().ToString("N"));
        var day=Directory.CreateDirectory(Path.Combine(root,@"sessions\2026\01\01"));
        try{
            Environment.SetEnvironmentVariable("CODEX_HOME",root);
            var now=DateTime.UtcNow;
            string done="{\"type\":\"event_msg\",\"payload\":{\"type\":\"task_complete\",\"last_agent_message\":\"reply\"}}\n";
            string ask="{\"type\":\"event_msg\",\"payload\":{\"type\":\"user_message\",\"message\":\"NAME\"}}\n";
            Action<string,string,int> save=(id,text,age)=>{
                string path=Path.Combine(day.FullName,"rollout-test-"+id+".jsonl");
                File.WriteAllText(path,text);File.SetLastWriteTimeUtc(path,now.AddSeconds(-age));
            };
            string user="{\"originator\":\"Codex Desktop\",\"source\":\"vscode\"}\n";
            Func<string,string> own=id=>user.Replace("{\"orig","{\"id\":\""+id+"\",\"orig");
            string unnamed="00000000-0000-0000-0000-000000000003";
            save("a",user+ask.Replace("NAME","first")+done,30);
            save("b",user+ask.Replace("NAME","second")+done,10);
            // More helpers than the old file limit sit before the last one.
            for(int i=0;i<70;i++)save("helper"+i,"{\"originator\":\"Codex Desktop\",\"source\":{\"subagent\":{}}}\n"+done,100+i);
            save(unnamed,own(unnamed)+done,300);
            File.WriteAllText(Path.Combine(root,"session_index.jsonl"),"{\"id\":\""+unnamed+"\",\"thread_name\":\"third\"}\n");
            Func<Feed,string> titles=f=>string.Join(",",f.Scan(includeClaude:false).Where(a=>a.App==0).Select(a=>a.Title+a.State));
            var feed=new Feed();
            if(titles(feed)!="second已回复")return false;
            // The newest reply takes the row.
            save("a",user+ask.Replace("NAME","first")+done+done,1);
            if(titles(feed)!="first已回复")return false;
            // Work in progress is never dropped.
            save("busy",user+ask.Replace("NAME","busy"),25);
            if(titles(feed)!="busy进行中,first已回复")return false;
            // Two rows: both stay after both have finished.
            feed.Rows=new[]{2,1,1,1,1};
            if(titles(feed)!="busy进行中,first已回复,second已回复")return false;
            save("busy",user+ask.Replace("NAME","busy")+done,0);
            if(titles(feed)!="busy已回复,first已回复")return false;
            feed.Rows[0]=3;
            if(titles(feed)!="busy已回复,first已回复,second已回复")return false;
            feed.Rows[0]=1;
            if(titles(feed)!="busy已回复")return false;
            // The only real conversation, untitled and behind all helpers.
            foreach(string name in new[]{"a","b","busy"})File.Delete(Path.Combine(day.FullName,"rollout-test-"+name+".jsonl"));
            return titles(feed)=="third已回复";
        }finally{
            Environment.SetEnvironmentVariable("CODEX_HOME",previous);
            Directory.Delete(root,true);
        }
    }
    internal static bool CheckQuitScan(){
        string previous=Environment.GetEnvironmentVariable("CODEX_HOME");
        string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"feed-"+Guid.NewGuid().ToString("N"));
        var day=Directory.CreateDirectory(Path.Combine(root,@"sessions\2026\01\01"));
        var files=Enumerable.Range(0,6).Select(i=>Path.Combine(day.FullName,"rollout-test-"+i+".jsonl")).ToArray();
        try{
            // Only this test process uses the synthetic sessions.
            Environment.SetEnvironmentVariable("CODEX_HOME",root);
            var now=DateTime.UtcNow;
            for(int i=0;i<files.Length;i++){
                string kind=i==5?"task_started":"task_complete";
                File.WriteAllText(files[i],"{\"originator\":\"Codex Desktop\"}\n"+
                    "{\"type\":\"event_msg\",\"payload\":{\"type\":\""+kind+"\",\"last_agent_message\":\"test\"}}\n");
                File.SetLastWriteTimeUtc(files[i],now.AddSeconds(-i));
            }
            var status=new QuitCheck(new[]{0});
            if(!Working(new Feed().Scan(check:status)).SequenceEqual(new[]{0})||status.Unreadable.Count!=0)return false;
            using(var locked=File.Open(files[5],FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
                return Working(new Feed().Scan(check:status)).Length==0&&status.Unreadable.SetEquals(new[]{0});
            }
        }finally{
            Environment.SetEnvironmentVariable("CODEX_HOME",previous);
            foreach(var f in files)File.Delete(f);
            day.Delete();day.Parent.Delete();day.Parent.Parent.Delete();day.Parent.Parent.Parent.Delete();
            Directory.Delete(root);
        }
    }
#endif
}
}
