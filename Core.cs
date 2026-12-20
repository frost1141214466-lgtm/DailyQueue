using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using System.Diagnostics;
using System.Web.Script.Serialization;
using System.Text.RegularExpressions;

public class Plan
{
    public int Version=3;
    [ScriptIgnore] public bool Migrated;
    public bool RetryPlayer=true;
    public bool StartOnOpen=false, HideDuringPC=true;
    public List<Job> Jobs = new List<Job>();
    public bool ShutdownPlayer = true;
    public bool Daily = false, FloatEnabled=true, GroupConsent=true;
    public double FloatLeft=-1, FloatTop=-1;
    public string At = "07:30", LastDay = "";
    public static Plan Defaults()
    {
        var plan = new Plan();
        string player = @"C:\Games\MuMu Player 12\nx_main\MuMuManager.exe";
        string hoyo = @"C:\Program Files\miHoYo Launcher\games\";
        plan.Jobs.Add(new Job {
            Title="明日方舟", Kind="MAA", Mode=1, Game=player, Package="com.hypergryph.arknights",
            Exe=@"C:\Assistants\MAA\MAA.exe", Args="--skip-startup-auto-run",
            Log=@"debug\gui.log", Success="任务已全部完成！", Failure="任务已停止", Minutes=120
        });
        plan.Jobs.Add(new Job {
            Title="重返未来：1999", Kind="M9A", Mode=1, Game=player, Package="com.shenlan.m.reverse1999",
            Exe=@"C:\Assistants\M9A\m9a.exe", Args="--autostart -i \"日常-长草\" --quit-after-run",
            Log=@"logs\log-????????.log", Success="[op=MonitorLog] 任务已全部完成！", Failure="停止前状态：FAILED"
        });
        plan.Jobs.Add(new Job {
            Title="明日方舟：终末地", Kind="MaaEnd", Mode=1, Admin=true,
            Exe=@"C:\Assistants\MaaEnd\MaaEnd.exe", Args="--autostart -i \"全套日常\" --quit-after-run",
            Game=@"C:\Program Files\Hypergryph Launcher\games\Arknights Endfield\Endfield.exe",
            Log=@"debug\????-??-??-*.log", Success="kind: tasks-completed", Failure="停止任务请求已发送", Minutes=120
        });
        plan.Jobs.Add(new Job {
            Title="绝区零", Kind="ZZZ", Mode=1, Admin=true,
            Exe=@"C:\Assistants\ZZZOneDragon\OneDragon-Launcher.exe", Args="--onedragon --close-game",
            Game=hoyo+@"ZenlessZoneZero Game\ZenlessZoneZero.exe",
            Log=@".log\log.txt", Success="指令[ 一条龙 ] 执行成功", Failure="指令[ 一条龙 ] 执行失败"
        });
        plan.Jobs.Add(new Job {
            Title="崩坏：星穹铁道", Kind="March7th", Mode=0,
            Exe=@"C:\Assistants\March7thAssistant\m7a.exe", Args="main --after-finish Exit",
            Game=hoyo+@"Star Rail Game\StarRail.exe"
        });
        foreach(Job j in plan.Jobs){j.SetBuiltInOptions();j.Enabled=false;}
        plan.AssignIds();
        return plan;
    }
    public void AssignIds() {
        var taken=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var j in Jobs){
            if(String.IsNullOrWhiteSpace(j.Id))j.Id=(j.Kind=="自定义"?Guid.NewGuid().ToString("N"):"builtin-"+j.Kind);
            while(!taken.Add(j.Id))j.Id=Guid.NewGuid().ToString("N");
        }
    }
    public bool GroupFor(List<Job> jobs) {
        if(!GroupConsent || jobs.Count==0 || !jobs.Any(j=>j.Admin || j.Kind=="M9A" || j.Kind=="March7th"))return false;
        var presets=Defaults().Jobs;
        return jobs.All(j=>presets.Any(k=>j.Kind==k.Kind && String.Equals(j.Exe,k.Exe,StringComparison.OrdinalIgnoreCase)
            && String.Equals(j.Game,k.Game,StringComparison.OrdinalIgnoreCase)));
    }
    public List<Job> Review(string indexes) {
        var list=new List<Job>();
        foreach(string s in indexes.Split(',')) {
            int i;
            if(!Int32.TryParse(s,out i) || i<0 || i>=Jobs.Count || list.Contains(Jobs[i]))return new List<Job>();
            list.Add(Jobs[i]);
        }
        return GroupFor(list)?list:new List<Job>();
    }
    public bool Due(DateTime now) {
        return Daily && LastDay != now.ToString("yyyy-MM-dd") && At == now.ToString("HH':'mm");
    }
}

public class Job
{
    public string Id="",Title="", Kind="自定义", Exe="", Args="", Game="", GameArgs="", Package="";
    public bool Enabled=true, StartGame=false, CloseGame=true, CloseApp=true, Admin=false;
    public bool Android=false, AutoConfirm=true, ForceClose=false, Follow=false;
    public string ConfirmText="",ConfirmButton="",Launcher="";
    public const string Gryph=@"C:\Program Files\Hypergryph Launcher\Launcher.exe";
    public int Wait=10, Minutes=90, Mode=0;
    public string Log="", Success="", Failure="";
    [ScriptIgnore] public bool Mobile { get { return Android || Kind=="MAA" || Kind=="M9A"; } }
    [ScriptIgnore] public string Folder { get { return Path.GetDirectoryName(Exe); } }
    [ScriptIgnore] public string LogPath { get { return Path.IsPathRooted(Log) ? Log : Path.Combine(Folder,Log); } }
    public Job Copy() { return (Job)MemberwiseClone(); }
    public void SetBuiltInOptions() {
        if(Kind=="MaaEnd") { Launcher=Gryph; Follow=true; }
        ForceClose=(Kind=="MaaEnd" || Kind=="ZZZ" || Kind=="March7th" || Kind=="MAA" || Kind=="M9A");
    }
    public static List<string> Profiles(string kind,string path)
    {
        var names=new List<string>();
        try {
            var dir=Path.Combine(Path.GetDirectoryName(path),"config");
            var json=new JavaScriptSerializer{MaxJsonLength=4000000};
            if(kind=="MaaEnd") {
                var profile=json.Deserialize<EndProfiles>(File.ReadAllText(Path.Combine(dir,"mxu-MaaEnd.json"),Encoding.UTF8));
                foreach(var item in profile.instances)names.Add(item.name);
            } else if(kind=="M9A") {
                foreach(string file in Directory.GetFiles(Path.Combine(dir,"instances"),"*.json")) {
                    try { names.Add(json.Deserialize<M9Profile>(File.ReadAllText(file,Encoding.UTF8)).InstanceName); }
                    catch { }
                }
            }
        } catch { }
        return names.Where(n=>!String.IsNullOrWhiteSpace(n) && n.IndexOfAny(new[]{'"','\r','\n'})<0).Distinct().ToList();
    }
    public class EndProfiles { public List<EndProfile> instances {get;set;} }
    public class EndProfile {
        public string name {get;set;}
        public string controllerName {get;set;}
        public List<EndTask> tasks {get;set;}
    }
    public class EndTask {
        public string taskName {get;set;}
        public bool enabled {get;set;}
        public Dictionary<string,bool> enabledByController {get;set;}
        public bool On(string control){
            return enabledByController!=null && enabledByController.ContainsKey(control)?enabledByController[control]:enabled;
        }
    }
    // 0 unknown, 1 has prelaunch, 2 needs PC game, 3 no executable tasks.
    public int EndfieldPlan() {
        if(Kind!="MaaEnd")return 0;
        try {
            var m=Regex.Match(Args??"","(?:-i|--instance)(?:\\s+|=)(?:\"([^\"]+)\"|(\\S+))");
            if(!m.Success)return 0;
            string name=m.Groups[1].Success?m.Groups[1].Value:m.Groups[2].Value;
            var all=new JavaScriptSerializer{MaxJsonLength=4000000}.Deserialize<EndProfiles>(
                File.ReadAllText(Path.Combine(Folder,"config","mxu-MaaEnd.json"),Encoding.UTF8));
            var item=all.instances.FirstOrDefault(x=>x.name==name);
            if(item==null || item.tasks==null || !(item.controllerName??"").StartsWith("Win32"))return 0;
            var enabled=item.tasks.Where(t=>t.On(item.controllerName) && !String.IsNullOrEmpty(t.taskName)).ToList();
            if(!enabled.Any(t=>!t.taskName.StartsWith("__MXU_")))return 3;
            return enabled.Any(t=>t.taskName=="__MXU_PRETASK__LaunchGamePC")?1:2;
        }catch{return 0;}
    }
    public class M9Profile { public string InstanceName {get;set;} }
    public string Check(bool onDisk)
    {
        try {
            if (String.IsNullOrWhiteSpace(Title)) return "请填写任务名称";
            if (String.IsNullOrWhiteSpace(Exe) || !Regex.IsMatch(Exe,@"^[a-zA-Z]:\\.+\.exe$",RegexOptions.IgnoreCase)) return "请选择本机助手的 EXE 文件";
            if (onDisk && !File.Exists(Exe)) return "找不到助手文件  " + Exe;
            if (String.Equals(Path.GetFullPath(Exe),System.Reflection.Assembly.GetExecutingAssembly().Location,StringComparison.OrdinalIgnoreCase)) return "不能将管理器自身添加为任务";
            if (Mobile && (!Regex.IsMatch(Package??"", @"^[A-Za-z0-9_]+(\.[A-Za-z0-9_]+)+$") || !String.Equals(Path.GetFileName(Game),"MuMuManager.exe",StringComparison.OrdinalIgnoreCase))) return "请检查 MuMuManager.exe 和应用包名";
            if ((Mobile || StartGame) && String.IsNullOrWhiteSpace(Game)) return "请填写游戏程序地址";
            if (!String.IsNullOrWhiteSpace(Game)) {
                if (!Regex.IsMatch(Game,@"^[a-zA-Z]:\\.+\.exe$",RegexOptions.IgnoreCase)) return "游戏程序应为本机 EXE 文件";
                if (onDisk && !File.Exists(Game)) return "找不到游戏或模拟器  " + Game;
                if (String.Equals(Path.GetFullPath(Exe),Path.GetFullPath(Game),StringComparison.OrdinalIgnoreCase)) return "游戏和助手不能指向同一文件";
            }
            if(!String.IsNullOrWhiteSpace(Launcher)) {
                if(!Regex.IsMatch(Launcher,@"^[a-zA-Z]:\\.+\.exe$",RegexOptions.IgnoreCase))return "启动器应为本机 EXE 文件";
                if(!File.Exists(Launcher) && onDisk && AutoConfirm && Kind!="MaaEnd")return "找不到关联的启动器文件";
            }
            if(AutoConfirm && !String.IsNullOrWhiteSpace(ConfirmButton) && String.IsNullOrWhiteSpace(ConfirmText))
                return "指定按钮时请同时填写弹窗关键词";
            if (Minutes<1 || Minutes>1440 || Wait<0 || Wait>900) return "超时范围为 1–1440 分钟，等待范围为 0–900 秒";
            if (Mode<0 || Mode>1) return "请选择有效的结束方式";
            if (Mode==1) {
                if (String.IsNullOrWhiteSpace(Log) || String.IsNullOrWhiteSpace(Success)) return "请填写日志地址和完成关键词";
                if (Log.StartsWith(@"\\") || String.IsNullOrEmpty(Path.GetFileName(LogPath)) || Path.GetDirectoryName(LogPath).IndexOfAny(new[]{'*','?'})>=0) return "日志仅支持本机路径，通配符只能用于文件名";
                if (onDisk && !Directory.Exists(Path.GetDirectoryName(LogPath))) return "找不到日志目录  "+Path.GetDirectoryName(LogPath);
            }
            return "";
        } catch(Exception e) { return e.Message; }
    }
}

public static class Store
{
    public static readonly string Dir = AppDomain.CurrentDomain.BaseDirectory;
    public static readonly string FilePath = Path.Combine(Dir,"queue.json");
    public static readonly string History = Path.Combine(Dir,"history.log");
    public static Plan Read(string path)
    {
        if (!File.Exists(path)) return Plan.Defaults();
        string raw=File.ReadAllText(path,Encoding.UTF8);
        Plan p=new JavaScriptSerializer().Deserialize<Plan>(raw);
        if(p==null || p.Jobs==null || p.Jobs.Any(j=>j==null)) throw new InvalidDataException("任务列表无效");
        if(!raw.Contains("\"Version\"") || p.Version<2) {
            foreach(var j in p.Jobs)j.SetBuiltInOptions();
            p.Version=2;
        }
        p.Migrated=p.Version<3 || p.Jobs.Any(j=>String.IsNullOrWhiteSpace(j.Id)) || p.Jobs.Select(j=>j.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=p.Jobs.Count;
        p.Version=3;p.AssignIds();
        return p;
    }
    public static void Save(Plan plan,string path)
    {
        plan.AssignIds();
        string temp=path+".new";
        File.WriteAllText(temp,new JavaScriptSerializer().Serialize(plan),new UTF8Encoding(false));
        if(File.Exists(path)) File.Replace(temp,path,path+".bak");
        else File.Move(temp,path);
    }
}

// Track byte offsets and a tail fingerprint so previous runs cannot satisfy a fresh task.
public class WatchLog
{
    class Cursor {
        public long Offset;
        public byte[] Last = new byte[0];
        public string Recent="";
        public Decoder Decoder=Encoding.UTF8.GetDecoder();
    }
    readonly Dictionary<string,Cursor> cursors=new Dictionary<string,Cursor>(StringComparer.OrdinalIgnoreCase);
    readonly string dir,pattern,good,bad;
    readonly bool endfield,arknights;
    public WatchLog(Job job)
    {
        dir=Path.GetDirectoryName(job.LogPath);
        pattern=Path.GetFileName(job.LogPath);
        good=job.Success;bad=job.Failure;endfield=job.Kind=="MaaEnd";arknights=job.Kind=="MAA";
        foreach(string f in Directory.GetFiles(dir,pattern)) {
            using(var stream=Open(f)) {
                var c=new Cursor { Offset=stream.Length };
                c.Last=Tail(stream,c.Offset); cursors[f]=c;
            }
        }
    }
    static FileStream Open(string f) {
        return File.Open(f,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
    }
    static byte[] Tail(Stream stream,long pos) {
        byte[] bytes=new byte[(int)Math.Min(pos,64)];
        stream.Seek(pos-bytes.Length,SeekOrigin.Begin);
        int n=stream.Read(bytes,0,bytes.Length);
        return n==bytes.Length ? bytes : bytes.Take(n).ToArray();
    }
    public long Progress,PictureLost;
    public bool Began, EndfieldConnected, EndfieldRunning;
    public int Read()
    {
        int found=0;
        foreach(string f in Directory.GetFiles(dir,pattern)) {
            try {
                using(var stream=Open(f)) {
                    Cursor c;
                    if (!cursors.TryGetValue(f,out c) || stream.Length<c.Offset || !Tail(stream,c.Offset).SequenceEqual(c.Last))
                        cursors[f]=c=new Cursor();
                    long end=stream.Length;
                    if(end<=c.Offset) continue;
                    stream.Position=c.Offset;
                    byte[] bytes=new byte[32768]; char[] chars=new char[32772];
                    while(stream.Position<end) {
                        int n=stream.Read(bytes,0,(int)Math.Min(bytes.Length,end-stream.Position));
                        if(n<=0)break;
                        int count=c.Decoder.GetChars(bytes,0,n,chars,0,false);
                        string part=c.Recent+new string(chars,0,count);
                        int lost=part.LastIndexOf("实时画面为空",StringComparison.Ordinal);
                        if(lost>=0 && lost+6>c.Recent.Length)PictureLost++;
                        int marker=part.LastIndexOf("[op=MonitorLog]",StringComparison.Ordinal);
                        if(marker>=0 && marker+15>c.Recent.Length && !part.Substring(marker).Contains("无法获取画面"))Progress++;
                        if(arknights && (Began || part.Contains("LinkStart Enter")))Progress++;
                        if (part.Contains("开始任务:") || part.Contains("LinkStart Enter") || part.Contains("BeginRun: owner=\"TaskQueue\"")) Began=true;
                        if(part.Contains("name=Endfield") && part.Contains("UnityWndClass")) EndfieldConnected=true;
                        if(part.Contains("启动任务, 实例:") || part.Contains("kind: task-progress")) EndfieldRunning=true;
                        if (part.Contains(good) && found==0) found=1;
                        if (!String.IsNullOrEmpty(bad) && part.Contains(bad)) found=-1;
                        if(endfield && (part.Contains("任务启动失败: 没有可执行的任务") || part.Contains("任务启动失败：没有可执行的任务")))found=-1;
                        int keep=Math.Max(128,Math.Max(good.Length,(bad??"").Length));
                        c.Recent=part.Substring(Math.Max(0,part.Length-keep));
                    }
                    c.Offset=stream.Position;
                    c.Last=Tail(stream,c.Offset);
                }
            } catch(IOException) { }
        }
        return found;
    }
}
