using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using J=System.Collections.Generic.Dictionary<string,object>;

namespace AIRail {
internal sealed class ChatLine {
    internal bool User;
    internal string Text;
}

// What the next assistant needs besides the words: where, and which files.
internal sealed class ChatFacts {
    internal string Folder="",State="";
    internal readonly List<string> Files=new List<string>(),Changed=new List<string>();
    // When the conversation took place, in UTC. Cut: Changed is not complete.
    internal DateTime From,To;
    internal bool Cut;
    internal void Seen(object stamp){
        DateTime time;
        // Seconds with a fraction, where milliseconds are a whole number.
        if(stamp is decimal&&(decimal)stamp>0&&(decimal)stamp<100000000000m)stamp=(long)((decimal)stamp*1000);
        if(stamp is long)try{time=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc).AddMilliseconds((long)stamp);}catch(ArgumentOutOfRangeException){return;}
        else if(!DateTime.TryParse(stamp as string,CultureInfo.InvariantCulture,DateTimeStyles.AdjustToUniversal|DateTimeStyles.AssumeUniversal,out time))return;
        if(From==default(DateTime)||time<From)From=time;
        if(time>To)To=time;
    }
    internal void Touch(string path){
        path=(path??"").Trim().Trim('"');
        if(path==""||path.Length>400||path.IndexOfAny(new[]{'\r','\n','<','>','|','*','?','"'})>=0)return;
        Files.RemoveAll(f=>string.Equals(f,path,StringComparison.OrdinalIgnoreCase));
        Files.Add(path);
        if(Files.Count>40)Files.RemoveAt(0);
    }
}

internal sealed partial class Feed {
    // Read only the file selected by the scan. A second scan could pick an
    // unrelated thread with the same title or a more recent timestamp.
    internal static List<ChatLine> ReadChat(Activity row,out bool incomplete,CancellationToken stop=default(CancellationToken),ChatFacts facts=null){
        if(row==null||string.IsNullOrEmpty(row.LogPath)||row.Source=="helper"||
            !(row.App==0||row.App==1||row.App==2&&row.Source==Editor||row.App==4)||
            !string.Equals(Path.GetExtension(row.LogPath),".jsonl",StringComparison.OrdinalIgnoreCase)||
            (File.GetAttributes(row.LogPath)&FileAttributes.ReparsePoint)!=0)
            throw new InvalidDataException("没有可读取的对话记录。");
        var reader=new ChatReader();
        if(facts!=null)reader.Facts=facts;
        List<ChatLine> all=null;incomplete=false;
        bool lost;
        foreach(string path in Parts(row,out lost))
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                all=reader.Load(stream,row.App,out incomplete,stop);
        incomplete|=lost;
        if(facts!=null){
            facts.State=row.State;
            if(!string.IsNullOrEmpty(row.Folder)&&Path.IsPathRooted(row.Folder))facts.Folder=row.Folder;
        }
        return all;
    }
    // Codex continues a resumed conversation in a new file with the same id
    // (…-id_other.jsonl) and does not repeat the earlier turns. Oldest first.
    static string[] Parts(Activity row,out bool lost){
        lost=false;
        var one=new[]{row.App==1?Whole(row.LogPath):row.LogPath};
        Guid id;
        if(row.App!=0||!Guid.TryParse(row.Id,out id))return one;
        string name=Path.GetFileName(row.LogPath);
        if(name.IndexOf("-"+row.Id,StringComparison.OrdinalIgnoreCase)<0)return one;
        // sessions\year\month\day
        var root=new FileInfo(row.LogPath).Directory;
        for(int i=0;i<3&&root!=null;i++)root=root.Parent;
        if(root==null||!string.Equals(root.Name,"sessions",StringComparison.OrdinalIgnoreCase))return one;
        try{
            var files=root.GetDirectories("20??").SelectMany(y=>y.GetDirectories("??")).SelectMany(m=>m.GetDirectories("??"))
                .Where(d=>(d.Attributes&FileAttributes.ReparsePoint)==0)
                .SelectMany(d=>d.GetFiles("rollout-*-"+row.Id+"*"))
                .Where(f=>(f.Attributes&FileAttributes.ReparsePoint)==0&&string.CompareOrdinal(f.Name,name)<0).ToArray();
            // Codex packs old files. Those cannot be read here.
            lost=files.Any(f=>f.Extension==".zst"&&!files.Any(o=>o.Name+".zst"==f.Name));
            return files.Where(f=>f.Extension==".jsonl")
                .OrderBy(f=>f.Name,StringComparer.Ordinal).Select(f=>f.FullName).Concat(one).ToArray();
        }catch(IOException){lost=true;return one;}catch(UnauthorizedAccessException){lost=true;return one;}
    }

    sealed class ChatReader {
        const int MaxFile=64*1024*1024,MaxRow=4*1024*1024,MaxText=384*1024;
        readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=MaxRow,RecursionLimit=64};
        readonly Queue<ChatLine> lines=new Queue<ChatLine>();
        int length;
        bool partial;
        string codexKind="",codexText="";
        internal ChatFacts Facts=new ChatFacts();
        // Codex reports its progress in notes, which its final answer sums up.
        // A run that is cut short, say by a usage limit, has only the notes.
        readonly List<string> notes=new List<string>();
        string Progress(){return "（中途进展，这一轮没有做完）\n"+string.Join("\n\n",notes);}

        // Use a fixed snapshot boundary even if the agent is writing. An
        // image or tool result can take up a whole multi-megabyte JSON line.
        internal List<ChatLine> Load(Stream input,int app,out bool incomplete,CancellationToken stop=default(CancellationToken)){
            long end=input.Length;
            bool skip=end>MaxFile;
            if(skip){partial=true;input.Position=end-MaxFile;}
            var block=new byte[65536];
            var row=new byte[MaxRow];
            int used=0;
            while(input.Position<end){
                stop.ThrowIfCancellationRequested();
                int n=input.Read(block,0,(int)Math.Min(block.Length,end-input.Position));
                if(n==0){partial=true;break;}
                int start=0;
                while(start<n){
                    int lf=Array.IndexOf(block,(byte)10,start,n-start);
                    int size=(lf<0?n:lf)-start;
                    if(used+size>MaxRow)partial=skip=true;
                    if(!skip){Buffer.BlockCopy(block,start,row,used,size);used+=size;}
                    if(lf<0)break;
                    if(!skip&&used>0)Parse(app,row,used);
                    used=0;skip=false;start=lf+1;
                }
            }
            if(!skip&&used>0)Parse(app,row,used);
            incomplete=partial;
            var all=lines.ToList();
            if(notes.Count>0)all.Add(new ChatLine{Text=Progress()});
            return all;
        }

        static readonly Regex patched=new Regex(@"\*\*\* (?:Update|Add|Delete) File: ([^\r\n""]+)");
        // Codex may write a patch as it is, or inside a quoted script string.
        static string Unquoted(string input){
            return Regex.IsMatch(input,@"\*\*\* Begin Patch\r?\n")?input:
                input.Replace(@"\\","\u0001").Replace(@"\r","").Replace(@"\n","\n").Replace("\u0001",@"\");
        }
        static readonly Regex pathValue=new Regex(@"""(?:file_?path|path)""\s*:\s*""((?:[^""\\]|\\.){1,400})""",RegexOptions.IgnoreCase);
        static bool Writes(string tool){return Regex.IsMatch(tool,"edit|write|replace|patch|create_file",RegexOptions.IgnoreCase);}
        // Only the paths of edited files. Commands and tool output stay out.
        void Collect(int app,string type,J e){
            if(app==0){
                var p=Obj(e,"payload");
                if(type=="turn_context"||type=="session_meta"){if(Str(p,"cwd")!="")Facts.Folder=Str(p,"cwd");}
                else if(type=="response_item"&&Str(p,"type").EndsWith("tool_call"))
                    foreach(Match m in patched.Matches(Unquoted(Str(p,"input"))))Facts.Touch(m.Groups[1].Value);
            }else if(app==1){
                var calls=Val(e,"tool_calls") as System.Collections.IEnumerable;
                if(calls!=null&&!(calls is string))foreach(var c in calls.OfType<J>())
                    if(Writes(Str(c,"name")))Facts.Touch(Str(Obj(c,"args"),"Path").Replace(@"\\",@"\"));
            }else if(app==2){
                if(Facts.Folder=="")Facts.Folder=Str(e,"cwd");
                if(type!="assistant"||Flag(e,"isSidechain"))return;
                var parts=Val(Obj(e,"message"),"content") as System.Collections.IEnumerable;
                if(parts!=null&&!(parts is string))foreach(var c in parts.OfType<J>())
                    if(Str(c,"type")=="tool_use"&&Writes(Str(c,"name")))Facts.Touch(Str(Obj(c,"input"),"file_path"));
            }else if(app==4){
                if(Facts.Folder=="")Facts.Folder=Str(e,"cwd");
                if(type=="function_call"&&Writes(Str(e,"name")))
                    foreach(Match m in pathValue.Matches(Str(e,"arguments")))Facts.Touch(m.Groups[1].Value.Replace(@"\\",@"\"));
            }
        }

        void Parse(int app,byte[] row,int size){
            try{
                string raw=Encoding.UTF8.GetString(row,0,size).TrimStart('\uFEFF');
                if(string.IsNullOrWhiteSpace(raw))return;
                var e=json.Deserialize<J>(raw);
                string type=Str(e,"type");
                if(type==""){partial=true;return;}
                Facts.Seen(Val(e,"timestamp")??Val(e,"created_at"));
                // Copied into a new log, a message keeps its own time here only.
                if(app==0)Facts.Seen(Val(Obj(Obj(e,"payload"),"internal_chat_message_metadata_passthrough"),"create_time"));
                Collect(app,type,e);
                if(app==0){
                    // The UI events carry the user's actual prompt. The model
                    // input (response_item) also includes injected context.
                    if(type=="event_msg")Codex(Obj(e,"payload"));
                    else if(type=="response_item")Input(Obj(e,"payload"));
                }else if(app==1){
                    if(type=="USER_INPUT"&&Str(e,"source")=="USER_EXPLICIT")
                        Add(true,Wrapped(Str(e,"content"),"USER_REQUEST"));
                    if(type=="PLANNER_RESPONSE"&&Str(e,"source")=="MODEL"&&Completed(1,e))
                        Add(false,Str(e,"content"));
                }else if(app==2){
                    if(Flag(e,"isMeta")||Flag(e,"isSidechain")||Flag(e,"isCompactSummary")||
                        Flag(e,"isApiErrorMessage")||Val(e,"toolUseResult")!=null||Val(e,"sourceToolAssistantUUID")!=null)return;
                    var msg=Obj(e,"message");
                    if(type=="user")Claude(Body(msg,"text"));
                    else if(type=="attachment"){
                        // Sent while the previous request was still at work.
                        var queued=Obj(e,"attachment");
                        if(Str(queued,"type")=="queued_command"&&Str(queued,"commandMode")=="prompt"&&!Flag(queued,"isMeta"))
                            Claude(Body(queued,"text","prompt"));
                    }else if(type=="assistant")Add(false,Body(msg,"text"));
                }else if(app==4&&type=="message"){
                    if(Str(e,"role")=="user"){
                        var text=Body(e,"input_text");
                        if(text.IndexOf("<user_query>",StringComparison.OrdinalIgnoreCase)>=0)Add(true,Wrapped(text,"user_query"));
                        else if(!text.TrimStart().StartsWith("<"))Add(true,text);
                    }else if(Str(e,"role")=="assistant"&&Str(e,"status")=="completed")
                        Add(false,Body(e,"output_text"));
                }
            }catch(ArgumentException){partial=true;}
             catch(InvalidOperationException){partial=true;}
             catch(FormatException){partial=true;}
             catch(OverflowException){partial=true;}
        }

        // Commands and notices are written in tags of their own. Anything else
        // that begins with a tag, such as a piece of HTML, was typed.
        void Claude(string text){
            text=Regex.Replace(text,@"</?pasted_content[^<>]*>","").Trim();
            if(!Regex.IsMatch(text,@"^(?:<(?:command|local-command|bash|task|system|ide|agent|teammate|cross-session|user-prompt|new-diagnostics)[-_a-z]*[\s>]|\[Request interrupted)"))
                Add(true,text);
        }

        // Ignore tool, reasoning and image blocks even if they have text.
        static string Body(J message,string kind,string key="content"){
            var content=Val(message,key);
            if(content is string)return (string)content;
            var parts=content as System.Collections.IEnumerable;
            if(parts==null)return "";
            return string.Join("\n",parts.OfType<J>().Where(p=>{
                string type=Str(p,"type");
                return type==kind||type=="text"||type=="Text";
            }).Select(p=>Str(p,"text")).Where(s=>!s.TrimStart().StartsWith("<system-reminder>")&&
                !s.TrimStart().StartsWith("<ide_")));
        }

        static string Wrapped(string text,string tag){
            string open="<"+tag+">",close="</"+tag+">";
            int start=text.LastIndexOf(open,StringComparison.OrdinalIgnoreCase);
            if(start<0)return "";
            start+=open.Length;
            int end=text.IndexOf(close,start,StringComparison.OrdinalIgnoreCase);
            return end<0?"":text.Substring(start,end-start);
        }

        // A conversation Codex copied into a new log keeps its earlier turns
        // only as model input. Each part there is labelled, so the user's own
        // words can be told from injected context.
        void Input(J payload){
            if(Str(payload,"type")!="message")return;
            if(Str(payload,"role")=="assistant"){
                if(Str(payload,"phase")=="commentary")Note(Body(payload,"output_text"));
                return;
            }
            if(Str(payload,"role")!="user")return;
            var kinds=Val(Obj(payload,"internal_chat_message_metadata_passthrough"),"content_item_kinds") as System.Collections.IEnumerable;
            var parts=Val(payload,"content") as System.Collections.IEnumerable;
            if(kinds==null||kinds is string||parts==null||parts is string)return;
            string text=string.Join("\n",parts.Cast<object>().Zip(kinds.Cast<object>(),(p,k)=>k as string=="user.text"?Str(p as J,"text"):"").Where(s=>s!="")).Trim();
            if(text==""||text==codexText&&(codexKind=="UserMessage"||codexKind=="user_message"))return;
            if(notes.Count>0)Add(false,Progress());
            notes.Clear();
            codexKind="UserInput";codexText=text;
            Add(true,text);
        }
        void Note(string text){
            text=text.Trim();
            if(text.Length>2000)text=text.Substring(0,2000)+"…";
            if(text==""||notes.Contains(text))return;
            notes.Add(text);
            if(notes.Count>8)notes.RemoveAt(0);
        }

        void Codex(J payload){
            string kind=Str(payload,"type"),text;
            bool user;
            if(kind=="item_completed"){
                var item=Obj(payload,"item");
                kind=Str(item,"type");
                user=kind=="UserMessage";
                if(!user&&(kind!="AgentMessage"||Str(item,"phase")!="final_answer")){
                    if(kind=="AgentMessage")Note(Body(item,"output_text"));
                    return;
                }
                text=Body(item,user?"input_text":"output_text");
            }else if(kind=="user_message"){user=true;text=Str(payload,"message");}
            else if(kind=="task_complete"){user=false;text=Str(payload,"last_agent_message");}
            else return;
            text=text.Trim();
            // Already added from the model input just before this event.
            if(user&&codexKind=="UserInput"&&text==codexText){codexKind=kind;return;}
            if(text!=""&&notes.Count>0){
                if(user)Add(false,Progress());
                notes.Clear();
            }
            // Older logs can have both representations of the same event.
            if(text==codexText&&kind!=codexKind&&user==(codexKind=="user_message"||codexKind=="UserMessage")){
                codexKind=codexText="";
                return;
            }
            codexKind=kind;codexText=text;
            Add(user,text);
        }

        void Add(bool user,string text){
            text=text.Trim();
            if(text=="")return;
            if(text.Length>MaxText){
                partial=true;
                // Keep the label of credentials or a private-key header so
                // the later masking pass can still recognize the value.
                int end=MaxText;
                if(char.IsHighSurrogate(text[end-1]))end--;
                text=text.Substring(0,end);
            }
            while(lines.Count>=4096||length+text.Length>MaxText){
                partial=true;
                length-=lines.Dequeue().Text.Length;
            }
            lines.Enqueue(new ChatLine{User=user,Text=text});
            length+=text.Length;
        }
    }

#if TEST
    internal static bool CheckChatReader(){
        Func<int,string,bool,string> read=(app,data,partial)=>{
            bool cut;
            using(var stream=new MemoryStream(Encoding.UTF8.GetBytes(data))){
                var lines=new ChatReader().Load(stream,app,out cut);
                return cut==partial?string.Join("|",lines.Select(l=>(l.User?"Q":"A")+l.Text)):"bad cut";
            }
        };
        Func<string,string> evt=p=>"{\"type\":\"event_msg\",\"payload\":"+p+"}\n";
        string ask=evt("{\"type\":\"item_completed\",\"item\":{\"type\":\"UserMessage\",\"content\":[{\"type\":\"text\",\"text\":\"hi\"},{\"type\":\"local_image\",\"text\":\"skip\"}]}}");
        string done=evt("{\"type\":\"task_complete\",\"last_agent_message\":\"yes\"}");
        string both=evt("{\"type\":\"item_completed\",\"item\":{\"type\":\"AgentMessage\",\"phase\":\"final_answer\",\"content\":[{\"type\":\"Text\",\"text\":\"yes\"}]}}")+done;
        if(read(0,"{\"type\":\"response_item\",\"payload\":{\"role\":\"user\",\"content\":\"skip\"}}\n"+ask+both+ask+done,false)!="Qhi|Ayes|Qhi|Ayes")return false;
        string note=evt("{\"type\":\"item_completed\",\"item\":{\"type\":\"AgentMessage\",\"phase\":\"commentary\",\"content\":[{\"type\":\"Text\",\"text\":\"half\"}]}}");
        if(read(0,ask+note+both,false)!="Qhi|Ayes"||!read(0,ask+note,false).EndsWith("half")||!read(0,ask+note+ask,false).EndsWith("half|Qhi"))return false;
        Func<string,string,string> input=(kind,words)=>"{\"type\":\"response_item\",\"payload\":{\"type\":\"message\",\"role\":\"user\",\"content\":[{\"type\":\"input_text\",\"text\":\"<image>\"},{\"type\":\"input_text\",\"text\":\""+words+"\"}],\"internal_chat_message_metadata_passthrough\":{\"content_item_kinds\":[\"images.wrapper\",\""+kind+"\"]}}}\n";
        Func<string,string> seen=data=>{bool part;
            using(var stream=new MemoryStream(Encoding.UTF8.GetBytes(data)))
                return string.Join("|",new ChatReader().Load(stream,0,out part).Select(l=>(l.User?"U:":"A:")+l.Text));
        };
        string sent=evt("{\"type\":\"item_completed\",\"item\":{\"type\":\"UserMessage\",\"content\":[{\"type\":\"text\",\"text\":\"go\"}]}}");
        if(seen(input("agents_md.instructions","rules")+input("user.text","go")+done)!="U:go|A:yes")return false;
        if(seen(input("user.text","go")+sent+done+input("user.text","go")+sent+done)!="U:go|A:yes|U:go|A:yes")return false;
        if(seen(sent+input("user.text","go")+done)!="U:go|A:yes")return false;
        var span=new ChatFacts();
        span.Seen("2026-01-02T03:04:05.5Z");span.Seen(null);span.Seen("x");span.Seen(1767323046000L);
        if(span.From!=new DateTime(2026,1,2,3,4,5,500,DateTimeKind.Utc)||span.To!=new DateTime(2026,1,2,3,4,6,DateTimeKind.Utc))return false;
        var copied=new ChatReader();bool some;
        using(var stream=new MemoryStream(Encoding.UTF8.GetBytes("{\"timestamp\":\"2026-01-02T05:00:00Z\",\"type\":\"response_item\",\"payload\":{\"type\":\"message\",\"internal_chat_message_metadata_passthrough\":{\"create_time\":1767323045.5}}}\n")))copied.Load(stream,0,out some);
        if(copied.Facts.From!=span.From||copied.Facts.To!=new DateTime(2026,1,2,5,0,0,DateTimeKind.Utc))return false;
        Func<int,string,string> facts=(app,data)=>{
            bool cut;var reader=new ChatReader();
            using(var stream=new MemoryStream(Encoding.UTF8.GetBytes(data)))reader.Load(stream,app,out cut);
            return reader.Facts.Folder+"|"+string.Join("|",reader.Facts.Files);
        };
        if(facts(0,"{\"type\":\"turn_context\",\"payload\":{\"cwd\":\"G:\\\\p\"}}\n{\"type\":\"response_item\",\"payload\":{\"type\":\"custom_tool_call\",\"input\":\"*** Begin Patch\\n*** Update File: src/a b.cs\\n@@\\n*** Add File: G:\\\\p\\\\n.cs\\n+x\"}}\n")!=@"G:\p|src/a b.cs|G:\p\n.cs")return false;
        if(facts(0,"{\"type\":\"response_item\",\"payload\":{\"type\":\"custom_tool_call\",\"input\":\"run('*** Begin Patch\\\\n*** Update File: G:\\\\\\\\new\\\\\\\\a.cs\\\\n@@')\"}}\n")!=@"|G:\new\a.cs")return false;
        if(facts(1,"{\"type\":\"PLANNER_RESPONSE\",\"tool_calls\":[{\"name\":\"edit_file\",\"args\":{\"Path\":\"\\\"G:\\\\\\\\p\\\\\\\\a.cs\\\"\"}},{\"name\":\"read_file\",\"args\":{\"Path\":\"b\"}}]}\n")!=@"|G:\p\a.cs")return false;
        if(facts(2,"{\"type\":\"assistant\",\"cwd\":\"G:\\\\p\",\"message\":{\"content\":[{\"type\":\"tool_use\",\"name\":\"Edit\",\"input\":{\"file_path\":\"a.cs\"}},{\"type\":\"tool_use\",\"name\":\"Read\",\"input\":{\"file_path\":\"b.cs\"}}]}}\n")!=@"G:\p|a.cs")return false;
        if(read(0,ask+new string('x',4*1024*1024+1)+"\n"+done+"{",true)!="Qhi|Ayes")return false;
        if(read(1,"{\"type\":\"USER_INPUT\",\"source\":\"USER_EXPLICIT\",\"content\":\"<USER_REQUEST>问题</USER_REQUEST>skip\"}\n"+
            "{\"type\":\"PLANNER_RESPONSE\",\"source\":\"MODEL\",\"status\":\"DONE\",\"thinking\":\"skip\",\"content\":\"答\\n复\"}",false)!="Q问题|A答\n复")return false;
        if(read(2,"{\"type\":\"user\",\"isMeta\":true,\"message\":{\"content\":\"skip\"}}\n"+
            "{\"type\":\"user\",\"message\":{\"content\":\"ask\"}}\n"+
            "{\"type\":\"user\",\"message\":{\"content\":\"<command-name>skip</command-name>\"}}\n"+
            "{\"type\":\"attachment\",\"attachment\":{\"type\":\"queued_command\",\"commandMode\":\"task-notification\",\"prompt\":\"skip\"}}\n"+
            "{\"type\":\"attachment\",\"attachment\":{\"type\":\"queued_command\",\"commandMode\":\"prompt\",\"prompt\":[{\"type\":\"text\",\"text\":\"<div> more\"}]}}\n"+
            "{\"type\":\"assistant\",\"message\":{\"content\":[{\"type\":\"thinking\",\"text\":\"skip\"},{\"type\":\"text\",\"text\":\"ok\"}]}}",false)!="Qask|Q<div> more|Aok")return false;
        return read(4,"{\"type\":\"message\",\"role\":\"user\",\"content\":[{\"type\":\"input_text\",\"text\":\"<user_query>ask</user_query>skip\"}]}\n"+
            "{\"type\":\"message\",\"role\":\"assistant\",\"status\":\"completed\",\"content\":[{\"type\":\"output_text\",\"text\":\"ok\"}]}",false)=="Qask|Aok";
    }
#endif
}
}
