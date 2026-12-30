using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace AIRail {
// Where added programs draw their own window buttons, remembered between
// sessions, so that they are covered from the first frame on.
internal static class Covers {
    // Auto: cut out what was found. Always: also when nothing was found.
    internal enum Rule {Auto,Always,Never}
    sealed class Row {internal Rule Rule;internal Native.Caption.Found Found;internal int Color=-1;}
    static readonly object gate=new object();
    static Dictionary<string,Row> rows;
    static string FilePath {
        get {
#if TEST
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"window-buttons-test.txt");
#else
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"window-buttons.txt");
#endif
        }
    }
    static Dictionary<string,Row> Load(){
        var all=new Dictionary<string,Row>(StringComparer.OrdinalIgnoreCase);
        try{
            if(File.Exists(FilePath)&&new FileInfo(FilePath).Length<=65536)
                foreach(string line in File.ReadAllLines(FilePath,Encoding.UTF8)){
                    var v=line.Split('\t');double w,h;Rule rule;int color;
                    if(v.Length!=5||v[0]==""||!Enum.TryParse(v[1],out rule)||!Enum.IsDefined(typeof(Rule),rule)||
                        !double.TryParse(v[2],NumberStyles.Float,CultureInfo.InvariantCulture,out w)||
                        !double.TryParse(v[3],NumberStyles.Float,CultureInfo.InvariantCulture,out h)||
                        !int.TryParse(v[4],NumberStyles.HexNumber,CultureInfo.InvariantCulture,out color))continue;
                    var row=new Row{Rule=rule,Color=color>=0&&color<=0xFFFFFF?color:-1};
                    if(w>=20&&w<=230&&h>=12&&h<=56)row.Found=new Native.Caption.Found{Width=w,Height=h};
                    all[v[0]]=row;
                }
        }catch(IOException){}catch(UnauthorizedAccessException){}
        return all;
    }
    static Row Get(string app){
        if(rows==null)rows=Load();
        Row r;return rows.TryGetValue(app,out r)?r:null;
    }
    // Only a convenience for the next start. Failing to save is no error.
    static void Save(){
        try{
            string tmp=FilePath+".tmp";
            File.WriteAllLines(tmp,rows.Select(p=>string.Join("\t",p.Key.Replace('\t',' '),p.Value.Rule.ToString(),
                (p.Value.Found==null?0:p.Value.Found.Width).ToString("0.0",CultureInfo.InvariantCulture),
                (p.Value.Found==null?0:p.Value.Found.Height).ToString("0.0",CultureInfo.InvariantCulture),
                p.Value.Color.ToString("X"))),new UTF8Encoding(false));
            Disk.Swap(tmp,FilePath);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    // What to cut out now, or null.
    internal static Native.Caption.Found Of(string app){
        lock(gate){
            var r=Get(app);if(r==null||r.Rule==Rule.Never)return null;
            return r.Found??(r.Rule==Rule.Always?new Native.Caption.Found{Width=138,Height=32}:null);
        }
    }
    // Neither found nor decided by the user. True once per session.
    static readonly HashSet<string> told=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    internal static bool Unseen(string app){
        lock(gate){var r=Get(app);return (r==null||r.Rule==Rule.Auto&&r.Found==null)&&told.Add(app);}
    }
    // Cutting out the buttons is a matter of course. Only when they were not
    // recognized, or the user decided before, is there something to choose.
    internal static bool Open(string app){
        lock(gate){var r=Get(app);return told.Contains(app)||r!=null&&(r.Rule==Rule.Never||r.Rule==Rule.Always&&r.Found==null);}
    }
    internal static bool Known(string app){lock(gate){var r=Get(app);return r!=null&&r.Found!=null;}}
    internal static int ColorOf(string app){lock(gate){var r=Get(app);return r==null?-1:r.Color;}}
    internal static void Learn(string app,Native.Caption.Found found,int color){
        lock(gate){
            var r=Get(app);bool fresh=r==null;if(fresh)r=new Row();
            bool same=found==null||found.Near(r.Found);
            if(same&&(color<0||color==r.Color))return;
            if(!same)r.Found=found;if(color>=0)r.Color=color;
            if(fresh)rows[app]=r;Save();
        }
    }
    internal static void Set(string app,Rule rule){
        lock(gate){var r=Get(app);if(r==null)rows[app]=r=new Row();r.Rule=rule;Save();}
    }
#if TEST
    internal static bool Check(){
        try{
            File.Delete(FilePath);rows=null;
            if(Of("Any")!=null||Known("Any")||!Unseen("New")||Unseen("New"))return false;
            Learn("Any",new Native.Caption.Found{Width=102.2,Height=25.6},0xE6EBFA);
            rows=null;var f=Of("any");
            if(f==null||Math.Abs(f.Width-102.2)>0.05||ColorOf("Any")!=0xE6EBFA)return false;
            if(Unseen("Any")||Open("Any")||!Open("New"))return false;
            Set("Any",Rule.Never);rows=null;if(Of("Any")!=null||!Known("Any")||!Open("Any"))return false;
            Set("Any",Rule.Auto);if(Of("Any")==null)return false;
            Set("Other",Rule.Always);rows=null;if(Of("Other")==null||Of("Other").Width!=138)return false;
            File.WriteAllText(FilePath,"broken\nBad\tAuto\t9999\t-3\tFF\nBad2\t7\t100\t30\tFF\n");rows=null;
            return Of("Bad")==null&&Of("Bad2")==null&&Of("Any")==null;
        }finally{File.Delete(FilePath);rows=null;}
    }
#endif
}
}
