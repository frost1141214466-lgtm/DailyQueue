using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

// Read-only presentation layer. No references to Engine, Batch, DailyBook, queue state or configuration writes.
public sealed class DisplayRun {
    public string Stamp="",Unit="";
    public int? First,Last,Cap;
    public int Samples,Actions,RecordedCost,ChallengeCount,Settled;
    public bool Rising,HasActions;
    public string Reserve="",Daily="",Stage="";
    public readonly List<string> Notes=new List<string>();
    public readonly Dictionary<string,int> Drops=new Dictionary<string,int>();
    public bool Visible {get{return Last.HasValue || Notes.Count>0 || Drops.Count>0 || HasActions || Settled>0 || ChallengeCount>0 || RecordedCost>0 || Daily!="";}}
    public void Observe(string unit,int n,int? cap) {
        if(n<0 || n>9999 || (cap.HasValue && (cap.Value<1 || cap.Value>9999)))return;
        if(!First.HasValue)First=n;
        if(Last.HasValue && Last.Value<n)Rising=true;
        Last=n;Unit=unit;Samples++;if(cap.HasValue)Cap=cap;
    }
    public void Note(string s) {if(!Notes.Contains(s) && Notes.Count<12)Notes.Add(s);}
    public void Drop(string name,string count) {
        int n;
        if(!Int32.TryParse(count,out n) || n<=0 || n>9999999 || Drops.Count>40)return;
        if(!Drops.ContainsKey(name))Drops[name]=0;
        Drops[name]+=n;
    }
    public string Reading {
        get {
            if(!Last.HasValue)return "无体力读数";
            return Unit+"  "+(Samples>1 && (First!=Last || Rising)?First+" → ":"")+Last+(Cap.HasValue?" / "+Cap:"");
        }
    }
    public string Facts {
        get {
            var lines=new List<string>();
            if(RecordedCost>0)lines.Add("行动记录 −"+RecordedCost+" 理智");
            if(Rising)lines.Add("期间读数有回升");
            else if(RecordedCost==0 && First>Last)lines.Add("净减少 "+(First.Value-Last.Value));
            if(HasActions)lines.Add("刷取 "+Actions+" 次");
            if(ChallengeCount>0)lines.Add("挑战完成 "+ChallengeCount+" 次");
            if(Settled>0)lines.Add("已结算 "+Settled+" 次");
            if(Daily!="")lines.Add(Daily);
            if(Reserve!="")lines.Add(Reserve);
            lines.AddRange(Notes);
            if(Drops.Count>0)lines.Add("掉落  "+String.Join("、",Drops.Take(10).Select(pair=>pair.Key+" ×"+pair.Value))+(Drops.Count>10?" 等":""));
            return String.Join("   ·   ",lines);
        }
    }
}
public sealed class Figures {
    public string Title,Kind,Source="",Message="";
    public List<DisplayRun> Rounds=new List<DisplayRun>();
    public string Latest {
        get{
            var recent=Rounds.LastOrDefault(r=>r.Last.HasValue);
            if(recent==null)return Rounds.Count>0?"有明细，无体力读数":"暂无读数";
            return recent.Unit+" "+recent.Last+(recent.Cap.HasValue?"/"+recent.Cap:"");
        }
    }
    DisplayRun Add(string t) {
        var run=new DisplayRun{Stamp=t.Length>5?t.Substring(0,5):t};Rounds.Add(run);return run;
    }
    static IEnumerable<string> Lines(string f) {
        if(!File.Exists(f))yield break;
        using(var stream=File.Open(f,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
            long size=stream.Length;
            if(size>24*1024*1024){stream.Position=size-24*1024*1024;}
            using(var reader=new StreamReader(stream,Encoding.UTF8,true)) {
                string l;int cap=240000;
                while(cap-->0 && (l=reader.ReadLine())!=null)if(l.Length<2200)yield return l;
            }
        }
    }
    static readonly Regex DateStamp=new Regex(@"^\[?(\d{4}-\d{2}-\d{2})[ T](\d{2}:\d{2}:\d{2})");
    static readonly Regex Fraction=new Regex(@"(?:^理智[:：]|当前理智\s*[:：]?|开拓力(?:剩余|[：:]))\s*(\d{1,4})\s*/\s*(\d{1,4})");
    static readonly Regex ActionCost=new Regex(@"开始行动\s+\d+(?:~\d+)?\s*次[,，]\s*-(\d{1,4})\s*理智");
    static readonly Regex DropLine=new Regex(@"^\s*([\u4e00-\u9fffA-Za-z0-9·-]{1,24})\s*[:：]\s*\d+\s*\(\+(\d{1,7})\)");
    static readonly Regex StageLine=new Regex(@"([A-Za-z0-9-]{1,20})\s+掉落统计\s*[:：]");
    static int N(Match m,int i){return int.Parse(m.Groups[i].Value,CultureInfo.InvariantCulture);}
    internal void Arknights(IEnumerable<string> lines,string date){
        DisplayRun r=null;string stamp="";bool drops=false;
        foreach(var line in lines){
            if(line.StartsWith("[")){
                var ts=DateStamp.Match(line);
                stamp=ts.Success && ts.Groups[1].Value==date?ts.Groups[2].Value:"";
                drops=false;
                if(line.Contains("LinkStart Enter") || line.Contains("任务已全部完成") || stamp=="")r=null;
            }
            if(stamp=="")continue;
            if(r==null)r=Add(stamp);
            var m=Fraction.Match(line);
            if(m.Success && line.StartsWith("理智"))r.Observe("理智",N(m,1),N(m,2));
            if(line.Contains("开始行动") && (m=ActionCost.Match(line)).Success)r.RecordedCost+=N(m,1);
            if(line.Contains("掉落统计") && (m=StageLine.Match(line)).Success){drops=true;r.Stage=m.Groups[1].Value;}
            if(drops && (m=DropLine.Match(line)).Success)r.Drop(m.Groups[1].Value,m.Groups[2].Value);
            if(drops && (m=Regex.Match(line,@"^当前次数\s*[:：]\s*(\d{1,5})")).Success){
                r.Notes.RemoveAll(x=>x.StartsWith(r.Stage+"  "));
                r.Note(r.Stage+"  "+N(m,1)+" 次");
            }
        }
    }
    static readonly Regex Energy9=new Regex(@"(?:剩余体力|当前体力)[:：]\s*(\d{1,4})(?:/(\d{1,4}))?");
    static readonly Regex Count9=new Regex(@"任务结束[，,]\s*总共刷了\s*(\d{1,5})\s*次");
    static readonly Regex Drop9=new Regex(@">([\u4e00-\u9fffA-Za-z0-9·-]{1,22})\s+[x×](\d{1,7})</span>");
    internal void Reverse(IEnumerable<string> main,IEnumerable<string> custom,string date) {
        var records=new List<KeyValuePair<string,string>>();
        foreach(string line in main.Concat(custom)) {
            if(!(line.Contains("op=MonitorMarkdown") || line.Contains("op=StartTask") || line.Contains("总共刷了") || line.Contains("当前体力") || line.Contains("剩余体力") || line.Contains("任务已全部完成")))continue;
            var ts=DateStamp.Match(line);
            if(ts.Success && ts.Groups[1].Value==date)records.Add(new KeyValuePair<string,string>(ts.Groups[2].Value,line));
        }
        DisplayRun r=null;bool drops=false;
        foreach(var pair in records.OrderBy(x=>x.Key,StringComparer.Ordinal)){
            var line=pair.Value;
            if(line.Contains("[op=StartTask] 用户操作：启动任务") || line.Contains("任务已全部完成")){r=null;drops=false;continue;}
            if(r==null)r=Add(pair.Key);
            var m=Energy9.Match(line);
            if(m.Success)r.Observe("体力",N(m,1),m.Groups[2].Success?(int?)N(m,2):null);
            if(line.Contains("op=MonitorLog") && (m=Count9.Match(line)).Success){r.Actions+=N(m,1);r.HasActions=true;}
            if(line.Contains("[op=MonitorMarkdown] 材料掉落总结"))drops=true;
            if(drops && line.Contains("op=MonitorMarkdown"))foreach(Match hit in Drop9.Matches(line))r.Drop(hit.Groups[1].Value,hit.Groups[2].Value);
        }
    }
    public class EndSession {
        public string startedAt {get;set;}
        public List<EndMessage> logs {get;set;}
        public List<EndItem> tasks {get;set;}
    }
    public class EndMessage {public string message {get;set;}}
    public class EndItem {public string name {get;set;}public string status {get;set;}}
    internal void Endfield(string root,string day) {
        if(!Directory.Exists(root))return;
        var parser=new JavaScriptSerializer{MaxJsonLength=33554432};
        foreach(string f in Directory.GetFiles(root,"*.json").OrderByDescending(File.GetLastWriteTimeUtc).Take(24)) {
            try{
                using(var stream=File.Open(f,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                    if(stream.Length>33554432)continue;
                    using(var sr=new StreamReader(stream,Encoding.UTF8)){
                        var items=parser.Deserialize<List<EndSession>>(sr.ReadToEnd());
                        foreach(var run in items){
                            DateTimeOffset stamp;
                            if(!DateTimeOffset.TryParse(run.startedAt,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out stamp) ||
                               stamp.LocalDateTime.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)!=day)continue;
                            var record=Add(stamp.LocalDateTime.ToString("HH:mm",CultureInfo.InvariantCulture));
                            if(run.tasks!=null && run.tasks.Count>0) {
                                int ok=run.tasks.Count(t=>t.status=="succeeded"),fail=run.tasks.Count(t=>t.status=="failed");
                                record.Note("子任务成功 "+ok+" / "+run.tasks.Count+(fail>0?"，失败 "+fail+" 项":""));
                                if(run.tasks.Any(t=>t.status=="succeeded" && (t.name??"").Contains("日常奖励领取")))record.Note("日常奖励流程完成");
                            }
                            if(run.logs!=null)foreach(var entry in run.logs) {
                                string text=entry.message??"";
                                var m=Fraction.Match(text);
                                if(m.Success && text.Contains("当前理智"))record.Observe("理智",N(m,1),N(m,2));
                                if(text.Contains("理智不足，结束任务"))record.Note("理智不足");
                            }
                        }
                    }
                }
            }catch{Message="部分历史文件暂不可读";}
        }
    }
    static readonly Regex ZCount=new Regex(@"指令\[\s*体力刷本\s*\]\s*节点.*?->\s*挑战完成\s*返回状态\s*成功");
    static readonly Regex ZEnergy=new Regex(@"剩余电量\s*(\d{1,4})\s+储蓄电量\s*(\d{1,4})\s+以太电池\s*(\d{1,4})");
    internal void Zenless(IEnumerable<string> lines) {
        DisplayRun r=null;
        foreach(string line in lines){
            if(line.Length<10 || line[0]!='[' || line[3]!=':' || line[6]!=':')continue;
            if(line.Contains("指令[ 一条龙 ] 执行")){r=null;continue;}
            var m=ZEnergy.Match(line);
            bool challenge=ZCount.IsMatch(line),reward=line.Contains("指令[ 活跃度奖励 ] 执行成功");
            if(!m.Success && !challenge && !reward)continue;
            if(r==null)r=Add(line.Substring(1,5));
            if(m.Success){
                r.Observe("电量",N(m,1),null);
                r.Reserve="储蓄电量 "+N(m,2)+"，以太电池 "+N(m,3);
            }
            if(challenge)r.ChallengeCount++;
            if(reward)r.Note("活跃度奖励流程完成");
        }
    }
    internal void Rail(IEnumerable<string> lines,string day) {
        DisplayRun r=null;
        foreach(var line in lines){
            if(line.Contains("开始清体力")){r=null;continue;}
            if(!line.StartsWith(day) || !line.Contains("| INFO |"))continue;
            var ts=DateStamp.Match(line);if(!ts.Success)continue;
            var m=Fraction.Match(line);
            if(m.Success && line.Contains("开拓力")) {
                if(r==null)r=Add(ts.Groups[2].Value);
                r.Observe("开拓力",N(m,1),N(m,2));
                if(line.Contains("开拓力剩余"))r=null;
            }else if((m=Regex.Match(line,@"已结算\s*(\d{1,5})\s*次")).Success){
                if(r==null)r=Add(ts.Groups[2].Value);
                r.Settled+=N(m,1);
            }else if((m=Regex.Match(line,@"每日实训活跃度\s*(\d{1,4}/\d{1,4})")).Success){
                if(r==null)r=Add(ts.Groups[2].Value);
                r.Daily="实训 "+m.Groups[1].Value;
            }else if((m=Regex.Match(line,@"已领取(委托|实训档位|邮件)奖励")).Success){
                if(r==null)r=Add(ts.Groups[2].Value);
                r.Note(m.Value);
            }
        }
    }
    public void Finish(){
        Rounds=Rounds.Where(r=>r.Visible).OrderBy(r=>r.Stamp,StringComparer.Ordinal).ToList();
        if(Rounds.Count==0 && Message=="")Message="暂无可识别记录，日志可能已滚动或助手未提供数据";
    }
    public static Figures Load(Job j,string day){
        var f=new Figures{Title=j.Title,Kind=j.Kind};
        try {
            DateTime when;
            if(!DateTime.TryParseExact(day,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out when))throw new FormatException();
            var root=j.Folder;
            if(!System.Text.RegularExpressions.Regex.IsMatch(root,@"^[a-zA-Z]:\\"))throw new FormatException();
            switch(j.Kind){
            case "MAA":
                f.Source=@"debug\gui.log";
                f.Arknights(Lines(Path.Combine(root,f.Source)),day);break;
            case "M9A":
                f.Source=@"logs\log-日期.log  +  debug\custom\日期.log";
                f.Reverse(Lines(Path.Combine(root,"logs","log-"+day.Replace("-","")+".log")),Lines(Path.Combine(root,@"debug\custom",day+".log")),day);break;
            case "MaaEnd":
                f.Source=@"history\*.json";f.Endfield(Path.Combine(root,"history"),day);break;
            case "ZZZ":
                string basePath=Path.Combine(root,@".log\log.txt"),rolled=basePath+"."+day;
                f.Source=@".log\log.txt";
                if(File.Exists(rolled)){f.Source+="."+day;f.Zenless(Lines(rolled));}
                else if(File.Exists(basePath) && File.GetLastWriteTime(basePath).Date==when.Date)f.Zenless(Lines(basePath));
                break;
            case "March7th":
                f.Source=@"userdata\logs\"+day+".log";
                f.Rail(Lines(Path.Combine(root,f.Source)),day);break;
            default:f.Message="自定义助手暂未配置统计格式";break;
            }
        }catch{f.Message="暂时无法读取助手日志，稍后可刷新";}
        f.Finish();return f;
    }
}
