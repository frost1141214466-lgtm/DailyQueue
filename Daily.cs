using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Globalization;

public class DayEntry {
    public string Id,Title,Kind,Day,Start="",End="",Result="",Trigger="";
    public bool Completed;
    public bool Mobile;
}
public sealed class DailyBook {
    public List<DayEntry> Records=new List<DayEntry>();
    readonly Dictionary<string,DayEntry> live=new Dictionary<string,DayEntry>();
    readonly string path;
    readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=32000000};
    public string Problem="";
    public static string Key(DateTime value) {return value.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);}
    public static string Clock(DateTime value) {return value.ToString("HH:mm:ss",CultureInfo.InvariantCulture);}
    public DailyBook(Plan plan,string dir) {
        plan.AssignIds();
        path=Path.Combine(dir,"daily.json");
        try {
            string pending=path+".new";
            string source=File.Exists(pending) && (!File.Exists(path) || File.GetLastWriteTimeUtc(pending)>=File.GetLastWriteTimeUtc(path))?pending:path;
            if(File.Exists(source)){
                Records=json.Deserialize<List<DayEntry>>(File.ReadAllText(source,Encoding.UTF8));
                if(Records==null || Records.Any(r=>r==null || String.IsNullOrEmpty(r.Id) || String.IsNullOrEmpty(r.Day)))throw new InvalidDataException("记录格式无效");
                foreach(var r in Records.Where(x=>x.Result=="运行中" || x.Result=="收尾中"))
                    r.Result=r.Completed?"已完成 · 未确认退出":"上次中断";
            }else{
                Import(plan,Path.Combine(dir,"history.log.old"));
                Import(plan,Path.Combine(dir,"history.log"));
            }
        }catch(Exception ex){Records=new List<DayEntry>();Problem="每日记录无法读取，已阻止重复启动。"+ex.Message;}
    }
    // Old versions identified tasks by title only. Never guess between namesakes.
    void Import(Plan plan,string file) {
        if(!File.Exists(file))return;
        var map=plan.Jobs.GroupBy(j=>j.Title).Where(g=>g.Count()==1).ToDictionary(g=>g.Key,g=>g.Single());
        var pattern=new Regex(@"^(\d{4}-\d\d-\d\d) (\d\d:\d\d:\d\d)\s+(?:\[(?:模拟器|程序)\]\s+)?(.+)$");
        var recent=new Dictionary<string,DayEntry>();
        foreach(string text in File.ReadLines(file,Encoding.UTF8)) {
            var match=pattern.Match(text);if(!match.Success)continue;
            string day=match.Groups[1].Value,at=match.Groups[2].Value,msg=match.Groups[3].Value;
            bool start=msg.StartsWith("开始   "),finish=msg.StartsWith("结束   ");
            const string signal="收到本轮完成信号";
            bool ok=msg.EndsWith(signal);
            if(!start && !finish && !ok)continue;
            string name=ok?msg.Substring(0,msg.Length-signal.Length).TrimEnd(' ','·'):msg.Substring(5).Trim();
            Job job;if(!map.TryGetValue(name,out job))continue;
            DayEntry row;
            if(start || !recent.TryGetValue(job.Id,out row) || row.Result=="已完成") {
                row=new DayEntry{Day=day,Id=job.Id,Title=name,Kind=job.Kind,Mobile=job.Mobile,Result="未确认完成",Trigger="旧版日志"};
                Records.Add(row);recent[job.Id]=row;
            }
            if(start){row.Start=at;continue;}
            row.Completed=true;row.End=at;row.Day=day;
            row.Result=ok?"已完成 · 收到信号":"已完成";
        }
    }
    public void Save(){
        if(Problem!="")throw new InvalidDataException(Problem);
        string tmp=path+".new";
        File.WriteAllText(tmp,json.Serialize(Records),new UTF8Encoding(false));
        if(File.Exists(path))File.Replace(tmp,path,path+".bak");else File.Move(tmp,path);
    }
    public DayEntry Success(Job job, DateTime date) {
        string day=Key(date);
        return Records.LastOrDefault(r=>r.Id==job.Id && r.Day==day && r.Completed);
    }
    public List<Job> Pending(IEnumerable<Job> jobs,DateTime date) {
        return jobs.Where(j=>Success(j,date)==null).ToList();
    }
    public bool Mark(Job job,string state,string trigger,DateTime now) {
        DayEntry record;
        if(state=="检查中") {
            record=new DayEntry{Id=job.Id,Title=job.Title,Kind=job.Kind,Mobile=job.Mobile,Day=Key(now),Start=Clock(now),Result="运行中",Trigger=trigger};
            live[job.Id]=record;Records.Add(record);return true;
        }
        if(!live.TryGetValue(job.Id,out record))return false;
        if(state=="任务完成"){
            record.Completed=true;record.Day=Key(now);record.End=Clock(now);record.Result="收尾中";return true;
        }
        if(!new[]{"已完成","未完成","需处理","已停止"}.Contains(state))return false;
        if(state=="已完成" && !record.Completed){record.Completed=true;record.Day=Key(now);}
        if(record.End=="")record.End=Clock(now);
        record.Result=record.Completed?(state=="已完成"?"已完成":"已完成 · 待收尾"):state;
        live.Remove(job.Id);
        return true;
    }
}
