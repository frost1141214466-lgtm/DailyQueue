using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Web.Script.Serialization;
using System.Security.Principal;
using System.Threading.Tasks;

public class Engine
{
    public volatile bool Stop, Pause;
    public Action<Job,string> Status;
    public Action<string> Write;
    public int Completed, Failed;
    public bool Blocked;
    public List<Job> SameLane;
    public static bool Elevated {
        get { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
    }
#if TEST
    internal double ProbeSpeed=1;
#endif
    public bool RetryPlayer=true;
    sealed class Stalled : Exception {public Stalled(string why):base(why){}}
    internal sealed class Health {
        double next=20,lastProgress,lossAt=-1;
        long progress,lost;
        int bad,frames;
        readonly string framework;
        long offset;
        public Health(Job job){
            if(job.Kind=="M9A"){
                framework=Path.Combine(job.Folder,@"debug\maafw.log");
                try{if(File.Exists(framework))offset=new FileInfo(framework).Length;}catch{}
            }
        }
        bool CaptureErrors(){
            if(framework==null)return false;
            try{
                using(var f=File.Open(framework,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                    long end=f.Length;
                    if(end<offset)offset=0;
                    if(end==offset)return false;
                    f.Position=Math.Max(offset,end-131072);
                    var bytes=new byte[(int)(end-f.Position)];
                    int n=f.Read(bytes,0,bytes.Length);offset=f.Position;
                    return Encoding.UTF8.GetString(bytes,0,n).Contains("Failed to capture display");
                }
            }catch{return false;}
        }
        public bool Due(double sec){return sec>=next;}
        public string Sample(double sec,WatchLog log,bool unhealthy){
            next=sec+20;
            if(log!=null && log.Progress!=progress){
                progress=log.Progress;lastProgress=sec;lossAt=-1;frames=0;
            }
            if(log!=null && log.PictureLost!=lost){
                lost=log.PictureLost;if(lossAt<0)lossAt=sec;
            }
            frames=CaptureErrors()?frames+1:0;
            bad=unhealthy?bad+1:0;
            if(bad>=3)return "连续 3 次检查发现模拟器或游戏不可用";
            if(frames>=4 && sec-lastProgress>=80)return "MuMu 持续截图失败，助手无新进度";
            if(lossAt>=0 && sec-lossAt>=90)return "M9A 无法获取画面，90 秒未恢复任务进度";
            if(log!=null && progress>0 && sec-lastProgress>=600)return "助手 10 分钟没有任务进度";
            return null;
        }
    }
    string instance;
    static string Identity(Dictionary<string,object> state){
        foreach(string key in new[]{"pid","process_id","vm_pid"}){
            object value;long pid;
            if(state.TryGetValue(key,out value) && long.TryParse(Convert.ToString(value),out pid) && pid>0)return key+"="+value;
        }
        return null;
    }
    void VerifyInstance(Dictionary<string,object> state){
        if(instance!=null && Flag(state,"is_process_started") && Identity(state)!=instance){
            ownedPlayer=null;Blocked=true;
            throw new Exception("MuMu 实例已更换，停止接管");
        }
    }
    void ShutdownPlayer(){
        var state=Control(ownedPlayer,"info -v 0");
        VerifyInstance(state);
        if(Flag(state,"is_process_started")){
            Write("请求关闭 MuMu 0 号实例");
            Control(ownedPlayer,"control -v 0 shutdown");
            var wait=Stopwatch.StartNew();
            while(IsPlayerOn(ownedPlayer)){
                if(wait.Elapsed.TotalSeconds>45)throw new Exception("MuMu 退出超时");
                Thread.Sleep(1500);
            }
        }
        ownedPlayer=null;instance=null;
        Write("MuMu 0 号实例已关闭");
    }
    void WithRecovery(Job job){
        try{Single(job);}
        catch(Stalled err){
            CheckStop();
            if(Blocked || ownedPlayer==null)throw;
            Write(job.Title+"  ·  "+err.Message+"，重启 MuMu 后重试 1/1");
            Status(job,"重启模拟器");
            try{ShutdownPlayer();}
            catch{Blocked=true;throw;}
            Delay(2);
            while(Pause && !Stop)Thread.Sleep(200);
            CheckStop();
            Status(job,"重试 1/1");
            Write(job.Title+"  ·  重新执行当前任务 1/1");
            try{Single(job);}
            catch(Stalled again){
                CheckStop();
                if(!Blocked && ownedPlayer!=null){
                    try{ShutdownPlayer();}catch{Blocked=true;throw;}
                }
                throw new Exception(again.Message+"，已重试 1 次，不再重试");
            }
        }
    }
    string ownedPlayer;
    public static bool Running(string path)
    {
        if(String.IsNullOrWhiteSpace(path)) return false;
        Process[] matches=Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path));
        foreach(var p in matches)p.Dispose();
        return matches.Length>0;
    }
    static Process Start(string exe,string args,bool admin)
    {
        var info=new ProcessStartInfo(exe,args??""){ WorkingDirectory=Path.GetDirectoryName(exe), UseShellExecute=true };
        if(admin && !Elevated)info.Verb="runas";
        var process=Process.Start(info);
        if(process==null)throw new Exception("没有获得助手的进程，请检查启动方式");
        return process;
    }
    static Dictionary<string,object> Control(string path,string args)
    {
        var si=new ProcessStartInfo(path,args) { UseShellExecute=false, WorkingDirectory=Path.GetDirectoryName(path),
            CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8 };
        using(Process p=Process.Start(si)) {
            var output=p.StandardOutput.ReadToEndAsync();
            var err=p.StandardError.ReadToEndAsync();
            if(!p.WaitForExit(18000))throw new TimeoutException("MuMu 管理命令超时");
            if(p.ExitCode!=0 || !Task.WaitAll(new Task[]{output,err},2000)) throw new Exception("MuMu 命令未成功  "+args);
            var raw=output.Result.Trim().TrimStart('\uFEFF');
            if(raw.Length==0 && args.StartsWith("control ") && !args.Contains(" info "))
                return new Dictionary<string,object>();
            if(!raw.StartsWith("{"))throw new Exception("MuMu 未返回预期的 JSON 状态");
            var value=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(raw);
            object code;
            if((value.TryGetValue("error_code",out code) || value.TryGetValue("errcode",out code)) && Convert.ToInt32(code)!=0)
                throw new Exception("MuMu 返回错误 "+code+"  "+args);
            return value;
        }
    }
    static bool Flag(Dictionary<string,object> state,string key)
    {
        if (!state.ContainsKey(key)) throw new Exception("无法读取 MuMu 实例状态");
        return Convert.ToBoolean(state[key]);
    }
    public static bool IsPlayerOn(string path) { return Flag(Control(path,"info -v 0"),"is_process_started"); }
    static string AppState(Job job) {
        var result=Control(job.Game,"control -v 0 app info -pkg "+job.Package);
        object state;
        if(!result.TryGetValue("state",out state))throw new Exception("无法确认模拟器内的游戏状态，请检查包名");
        return Convert.ToString(state);
    }
    void CloseMobile(Job job) {
        if(!IsPlayerOn(ownedPlayer) || AppState(job)=="stopped"){Write(job.Title+"  ·  模拟器内游戏已退出");return;}
        Control(ownedPlayer,"control -v 0 app close -pkg "+job.Package);
        for(int i=0;i<10;i++) {
            Thread.Sleep(1000);
            if(!IsPlayerOn(ownedPlayer) || AppState(job)=="stopped") {
                Write(job.Title+"  ·  模拟器内游戏已关闭");return;
            }
        }
        throw new Exception("模拟器内的游戏未退出，已停止队列");
    }
    void CheckStop() { if(Stop)throw new OperationCanceledException(); }
    void Delay(int seconds) {
        for(int i=0;i<seconds*5;i++){CheckStop();Thread.Sleep(200);}
        CheckStop();
    }
    void PreparePlayer(Job job)
    {
        Status(job,"准备模拟器");
        var path=job.Game;
        bool on=IsPlayerOn(path);
        if(on && !String.Equals(path,ownedPlayer,StringComparison.OrdinalIgnoreCase))
            throw new Exception("MuMu 0 已经在运行。为保护当前会话，请先关闭它再试");
        if(!on) {
            CheckStop();
            Write("启动 MuMu 0 号实例");
            Control(path,"control -v 0 launch");
            ownedPlayer=path;instance=null;
        }
        var sw=Stopwatch.StartNew();
        while(!Flag(Control(path,"info -v 0"),"is_android_started")) {
            if(sw.Elapsed.TotalSeconds>150){
                if(RetryPlayer)throw new Stalled("MuMu 启动超时");
                throw new TimeoutException("MuMu 启动超时");
            }
            Delay(2);
        }
        var ready=Control(path,"info -v 0");
        VerifyInstance(ready);
        instance=Identity(ready);
        Delay(on?1:4);
        if(AppState(job)!="running")Control(path,"control -v 0 app launch -pkg "+job.Package);
        var gameWait=Stopwatch.StartNew();
        while(AppState(job)!="running") {
            if(gameWait.Elapsed.TotalSeconds>45)throw new Exception("MuMu 中的游戏未启动，请检查安装状态及包名");
            Delay(2);
        }
        Write(job.Title+"  ·  模拟器内游戏已启动");
        Delay(job.Wait);
    }
    static bool TryMAA(Process p)
    {
        p.Refresh();
        if(p.MainWindowHandle==IntPtr.Zero)return false;
        AutomationElement win=AutomationElement.FromHandle(p.MainWindowHandle);
        if(win==null || win.Current.ProcessId!=p.Id) return false;
        var buttons=win.FindAll(TreeScope.Descendants,new PropertyCondition(AutomationElement.ControlTypeProperty,ControlType.Button));
        foreach(AutomationElement button in buttons) {
            if(button.Current.ProcessId!=p.Id || !button.Current.IsEnabled || button.Current.IsOffscreen)continue;
            string name=(button.Current.Name??"").Trim().Replace(" ","").TrimEnd('!','！');
            string id=button.Current.AutomationId??"";
            if(!name.Equals("LinkStart",StringComparison.OrdinalIgnoreCase) && id!="LinkStart")continue;
            object pattern;
            if(button.TryGetCurrentPattern(InvokePattern.Pattern,out pattern)) {
                ((InvokePattern)pattern).Invoke();return true;
            }
        }
        return false;
    }
    void Monitor(Job job, Session run, Stopwatch sw)
    {
        bool sent=false,asked=false,maa=job.Kind=="MAA";
        var log=run.Signal;
        var health=job.Mobile && RetryPlayer?new Health(job):null;
        double lastTry=-3,exited=-1;
        int previous=-1;
        while(true) {
            CheckStop();
            double sec=sw.Elapsed.TotalSeconds;

            run.Poll(true);
            var p=run.App.Process;
            if(previous!=p.Id){
                if(previous!=-1)Status(job,"运行中");
                previous=p.Id;exited=-1;
            }
            bool done=p.HasExited;
            if(done && exited<0)exited=sec;
            if(log==null) {
                if(done && p.ExitCode!=0)
                    throw new Exception(job.Kind=="March7th" && p.ExitCode==3 ? "请先在三月七助手完成首次使用确认" : "助手返回错误码 "+p.ExitCode);
                if(done)return;
            } else {
                int result=log.Read();
                if(result==-1)throw new Exception("日志报告失败或停止，请检查助手记录");
                if(result==1) {
                    run.Say("收到本轮完成信号");
                    if(!done)p.WaitForExit(maa?2000:12000);
                    if(p.HasExited && run.App.Code.HasValue && run.App.Code.Value!=0 && !(job.Follow && run.App.Code.Value==Int32.MaxValue))
                        throw new Exception("助手返回错误码 "+run.App.Code.Value);
                    return;
                }
                if(done && !job.Follow && p.ExitCode!=0)throw new Exception("助手返回错误码 "+p.ExitCode);
                if(done && job.Follow && sec==exited) {
                    Status(job,"等待重启");run.Say("原进程退出，继续检查更新重启与任务日志");
                }
                if(done && sec-exited>=(job.Follow?90:6)) {
                    if(!job.Follow || (run.Game==null || run.Game.Exited) && !log.EndfieldRunning)
                        throw new Exception("助手已退出，未找到本轮完成记录");
                }
                if(maa && !done && !log.Began) {
                    if(!sent && sec>=3 && sec-lastTry>=3) {
                        lastTry=sec;
                        try {
                            if(TryMAA(p)){
                                sent=true;
                                Write("已调用 MAA 的 Link Start 按钮");
                            }
                        } catch(ElementNotAvailableException) { }
                        catch(InvalidOperationException) { }
                        catch(System.Runtime.InteropServices.COMException) { }
                    }
                    if(!asked && sec>40) {
                        asked=true;
                        Status(job,"等待启动");
                        Write("MAA 尚未开始。请检查弹窗，必要时在 MAA 内点击 Link Start");
                    }
                    if(sec>180)throw new TimeoutException("未检测到 MAA 开始运行，已停止等待");
                } else if(maa && log.Began && !sent) {
                    sent=true;Status(job,"运行中");
                } else if(maa && log.Began && asked) {
                    asked=false;Status(job,"运行中");
                }
            }
            double probeTime=sec;
#if TEST
            probeTime*=ProbeSpeed;
#endif
            if(!done && health!=null && health.Due(probeTime)){
                bool unhealthy;
                try{
                    var state=Control(job.Game,"info -v 0");
                    VerifyInstance(state);
                    unhealthy=!Flag(state,"is_process_started") || !Flag(state,"is_android_started") || AppState(job)=="stopped";
                }catch{if(Blocked)throw;unhealthy=true;}
                CheckStop();
                var why=health.Sample(probeTime,log,unhealthy);
                if(why!=null){
                    if(p.HasExited)continue;
                    if(log!=null){
                        int late=log.Read();
                        if(late==1){run.Say("收到本轮完成信号");return;}
                        if(late<0)throw new Exception("助手已报告停止或失败");
                    }
                    throw new Stalled(why);
                }
            }
            if(sec>job.Minutes*60){
                if(health!=null && !done)throw new Stalled("达到任务超时上限");
                throw new TimeoutException("达到 "+job.Minutes+" 分钟上限");
            }
            Thread.Sleep(750);
        }
    }
    void Single(Job job)
    {
        string problem=job.Check(true);
        if(problem!="")throw new Exception(problem);
        if(SameLane!=null) {
            foreach(var other in SameLane.Where(x=>x.Mobile==job.Mobile)) {
                if(Running(other.Exe) || (!other.Mobile && Running(other.Game))) {
                    Blocked=true;
                    throw new Exception(other.Title+" 正在运行，已停止本模块以免任务重叠");
                }
            }
        }
        if(Running(job.Exe))throw new Exception("助手已在运行，未接管");
        if(!job.Mobile && Running(job.Game))throw new Exception("游戏已在运行，未接管");
        if(job.Kind=="March7th" && (Running("March7th Assistant.exe") || Running("March7th Launcher.exe")))
            throw new Exception("三月七助手已打开，未接管");
        int preflight=job.EndfieldPlan();
        if(preflight==3)throw new Exception("MaaEnd 当前方案没有可执行的日常任务，请先在助手中勾选");
        bool playerTask=false,success=false,stalled=false;
        Stalled failure=null;
        using(var run=new Session(job,Write)) {
            try {
                CheckStop();
                if(job.Mobile) {
                    playerTask=true;
                    try{PreparePlayer(job);}catch(Stalled){stalled=true;throw;}
                } else if(job.StartGame || preflight==2) {
                    if(!job.StartGame)run.Say("MaaEnd 方案未启用启动游戏，本轮先打开终末地");
                    Status(job,"启动游戏");
                    run.Game=run.Track(Start(job.Game,job.GameArgs,job.Admin),"游戏",job.Game,true);
                    for(int i=0;i<job.Wait;i++){run.Poll(true);Delay(1);}
                }
                CheckStop();
                Status(job,"启动助手");
                if(job.Mode==1)run.Signal=new WatchLog(job);
                if(job.Admin && !Elevated)run.Say("等待 Windows 管理员授权");
                run.Say("正在请求启动 "+Path.GetFileName(job.Exe));
                var pending=new Stopwatch();pending.Start();
                var request=Task.Run(()=>Start(job.Exe,job.Args,job.Admin));
                while(!request.IsCompleted && pending.Elapsed.TotalSeconds<12)Thread.Sleep(150);
                if(!request.IsCompleted){
                    Status(job,"等待启动");
                    run.Say("Windows 尚未返回进程。请检查系统启动提示，管家不会代替你授权");
                }
                var process=request.GetAwaiter().GetResult();
                run.App=run.Track(process,"助手",job.Exe,true);
                if(pending.Elapsed.TotalSeconds>4)run.Say("已获得助手进程，启动等待 "+(int)pending.Elapsed.TotalSeconds+" 秒");
                Status(job,"运行中");
                try{Monitor(job,run,Stopwatch.StartNew());}
                catch(Stalled err){
                    CheckStop();
                    stalled=true;
                    run.Say("检测到卡死  "+err.Message);
                    failure=err;
                }
                if(!stalled){
                    success=true;
                    Status(job,"任务完成");
                }
            } finally {
                Status(job,"收尾中");
                try {
                    if(run.App!=null || run.Game!=null)run.Poll(false);
                    run.Disarm();
                    if(!run.Finish(run.App,job.CloseApp,(success || stalled) && !Stop)) {
                        Blocked=true;run.Say("助手未退出，已停止本模块");
                    }
                    if(stalled && failure!=null && !Blocked && !Stop && run.Signal!=null && run.Signal.Read()==1){
                        failure=null;stalled=false;success=true;
                        run.Say("退出时收到完成信号，取消重试");
                        Status(job,"任务完成");
                    }
                    if(!Blocked && !stalled && job.Mobile && job.CloseGame && playerTask && String.Equals(job.Game,ownedPlayer,StringComparison.OrdinalIgnoreCase))
                        CloseMobile(job);
                    if(!Blocked && !job.Mobile && !String.IsNullOrWhiteSpace(job.Game) && (run.App!=null || run.Game!=null)) {
                        if(!run.Finish(run.Game,job.CloseGame,success && !Stop) || Running(job.Game)) {
                            Blocked=true;run.Say("游戏尚未退出，本模块不会启动下一项");
                        } else if(run.Game==null)run.Say("未检测到仍在运行的游戏");
                    }
                    if(run.App!=null && Running(job.Exe)) {
                        Blocked=true;run.Say("检测到助手仍在运行，暂停本模块交接");
                    }
                    if(Blocked && success)throw new Exception("收尾需要手动确认");
                } catch {Blocked=true;throw;}
            }
        }
        if(failure!=null)throw failure;
    }
    public void Run(List<Job> jobs,bool shutdown)
    {
        try {
            foreach(var job in jobs) {
                while(Pause && !Stop)Thread.Sleep(200);
                if(Stop || Blocked)break;
                Status(job,"检查中");Write("开始   "+job.Title);
                try {
                    WithRecovery(job);
                    Completed++;Status(job,"已完成");Write("结束   "+job.Title);
                } catch(OperationCanceledException) {
                    Status(job,"已停止");Write("已收到停止请求");break;
                } catch(Exception err) {
                    Failed++;Status(job,Blocked?"需处理":"未完成");Write(job.Title+"  "+err.Message);
                }
                if(Stop || Blocked)break;
            }
        } finally {
            if(ownedPlayer!=null && shutdown && !Blocked) {
                try {ShutdownPlayer();} catch(Exception ex) {Blocked=true;Write("请检查 MuMu 退出状态  "+ex.Message);}
            }
        }
    }
}
