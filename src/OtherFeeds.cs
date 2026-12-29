using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using J=System.Collections.Generic.Dictionary<string,object>;
namespace AIRail {
internal sealed partial class Feed {
    static void Buddy(Activity a,J row){
        string kind=Str(row,"type");
        if(kind=="message"){
            string role=Str(row,"role");
            if(role=="user"){
                var parts=Val(row,"content") as System.Collections.IEnumerable;
                if(parts==null)return;
                var text=string.Join("\n",parts.OfType<J>().Where(p=>Str(p,"type")=="input_text").Select(p=>Str(p,"text")));
                var m=Regex.Matches(text,@"(?is)<user_query>(.*?)</user_query>");
                if(m.Count>0)Begin(a,m[m.Count-1].Groups[1].Value);
                else if(text.Trim().Length>0&&!text.TrimStart().StartsWith("<"))Begin(a,text);
                else return;
            }else if(role=="assistant"){
                string body=Parts(row);
                if(Str(row,"status")=="completed"&&body.Length>0)Reply(a,body);
                else if(Str(row,"status")=="failed"){a.State="异常";a.Text="";}
                else if(body.Length>0){a.State="有活动";a.Text=Clean(body);}
                else return;
            }else return;
        }else if(kind=="function_call"||kind=="function_call_result"){
            a.State="有活动";a.Text="";
        }else return;
        long ms;if(long.TryParse(Convert.ToString(Val(row,"timestamp")),out ms)&&ms>1500000000000L&&ms<4102444800000L)
            a.Time=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc).AddMilliseconds(ms).ToLocalTime();
    }
    static string Header(FileInfo f){
        if(f==null||!f.Exists||(f.Attributes&FileAttributes.ReparsePoint)!=0)return "";
        using(var stream=new FileStream(f.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
            byte[] buf=new byte[768];int n=stream.Read(buf,0,buf.Length);
            return Encoding.UTF8.GetString(buf,0,n);
        }
    }
    static string Tag(string header,string key){
        var m=Regex.Match(header,@"(?m)(?:^|[,{])\s*"""+key+@"""\s*:\s*""([a-zA-Z0-9_.-]{1,60})""");
        return m.Success?m.Groups[1].Value.ToLowerInvariant():"";
    }
    internal static Activity MuseEvent(bool device,string bucket,string header,DateTime time){
        var a=new Activity(3,time);
        string action=Tag(header,"action"),agent=Tag(header,"agent"),status=Tag(header,"status");
        bool sensitive=Regex.IsMatch(action,"sms|otp|mail|password|message|clipboard|code");
        a.Title=device?(sensitive?"设备查询（内容已隐藏）":action.StartsWith("ipad")?"iPad 操作":action.Contains("android")?"安卓设备操作":"设备任务"):
            (action=="version"?"检查版本":"本机派发任务")+(agent=="codex"?" · Codex":agent=="claude"?" · Claude":agent=="agy"||agent=="antigravity"?" · 反重力":"");
        if(bucket=="inbox")a.State="排队中";
        else if(bucket=="running")a.State="进行中";
        else if(status.Contains("cancel")||status=="timeout")a.State="已中断";
        else if(status=="failed"||status=="error"||Regex.IsMatch(header,@"""ok""\s*:\s*false\b"))a.State="失败";
        else if(status=="completed"||status=="success"||Regex.IsMatch(header,@"""ok""\s*:\s*true\b"))a.State="已完成";
        else a.State="已返回";
        if((a.State=="排队中"||a.State=="进行中")&&DateTime.Now-time>TimeSpan.FromMinutes(30))a.State="待核实";
        a.Text=device?"Muse · 本机设备任务":"Muse · 本机代理任务";
        return a;
    }
    Activity Muse(ISet<int> unreadable){
        var items=new List<Activity>();
        foreach(bool device in new[]{false,true}){
            var root=Path.Combine(home,device?"MuseDirectDevice":"MuseAgentBridge");
            foreach(string bucket in new[]{"outbox","running","inbox"})try{
                var d=new DirectoryInfo(Path.Combine(root,bucket));
                if(!d.Exists||(d.Attributes&FileAttributes.ReparsePoint)!=0)continue;
                var f=d.EnumerateFiles(bucket=="outbox"?"*.result.json":"*.json").Where(x=>(x.Attributes&FileAttributes.ReparsePoint)==0).OrderByDescending(x=>x.LastWriteTimeUtc).FirstOrDefault();
                if(f==null||DateTime.Now-f.LastWriteTime>TimeSpan.FromDays(7))continue;
                if(bucket!="outbox"&&File.Exists(Path.Combine(root,"outbox",Path.GetFileNameWithoutExtension(f.Name)+".result.json")))continue;
                items.Add(MuseEvent(device,bucket,Header(f),f.LastWriteTime));
            }catch(IOException){if(unreadable!=null)unreadable.Add(3);}
             catch(UnauthorizedAccessException){if(unreadable!=null)unreadable.Add(3);}
        }
        var item=items.OrderByDescending(a=>a.Running).ThenByDescending(a=>a.Time).FirstOrDefault();
        if(item!=null)return item;
        // The transcript is protected. Only its timestamp is used when no delegated job exists.
        var meta=new FileInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Packages\Facebook.Muse_8xx8rvfyw5nnt\LocalState\HatchEmbedDurableCache\chat-main-transcript.bin"));
        if(meta.Exists&&DateTime.Now-meta.LastWriteTime<TimeSpan.FromDays(7))return new Activity(3,meta.LastWriteTime){Title="本机会话记录有更新",State="有更新",Text="暂无本机派发记录"};
        return null;
    }
}
}
