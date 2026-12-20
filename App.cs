using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using System.Globalization;
using System.Windows.Input;
using System.Windows.Shapes;
using Path=System.IO.Path;

[assembly: AssemblyTitle("日常管家")]
[assembly: AssemblyDescription("本地游戏日常队列")]
[assembly: AssemblyVersion("2.2.0.0")]

public partial class Desktop
{
    public Window MainWindow;
    Plan plan;
    Batch active;
    bool dialog,clockReady;
    readonly Dictionary<Job,Border> badges=new Dictionary<Job,Border>();
    readonly Dictionary<Job,CheckBox> checks=new Dictionary<Job,CheckBox>();
    readonly Dictionary<Job,string> last=new Dictionary<Job,string>();
    readonly DispatcherTimer timer=new DispatcherTimer();
    List<Job> queue;
    DateTime started;
    T Get<T>(string id) where T:FrameworkElement {return (T)MainWindow.FindName(id);}
    CheckBox C(string id){return Get<CheckBox>(id);}
    Button B(string id){return Get<Button>(id);}
    TextBlock T(string id){return Get<TextBlock>(id);}
    public static Window Load(string file) {
        using(Stream x=Assembly.GetExecutingAssembly().GetManifestResourceStream(file))
            return (Window)XamlReader.Load(x);
    }
    public static SolidColorBrush ColorOf(string hex) {
        return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    }
    public Desktop(Plan p)
    {
        plan=p;
        MainWindow=Load("Main.xaml");
        Application.Current.Resources=MainWindow.Resources;
        MainWindow.Height=Math.Min(MainWindow.Height,SystemParameters.WorkArea.Height-14);
        MainWindow.Width=Math.Min(MainWindow.Width,SystemParameters.WorkArea.Width-14);
        PrepareDay();SetupView();SetupReports();
        C("Shutdown").IsChecked=plan.ShutdownPlayer;
        C("Daily").IsChecked=plan.Daily;
        Get<TextBox>("Clock").Text=plan.At;
        Get<TextBox>("Clock").LostFocus+=(s,e)=>SaveClock(false);
        Get<TextBox>("Clock").KeyDown+=(s,e)=>{if(e.Key==Key.Enter) SaveClock(true);};
        C("Shutdown").Click+=(s,e)=>{plan.ShutdownPlayer=C("Shutdown").IsChecked==true;Save();};
        C("Daily").Click+=(s,e)=>{
            if(C("Daily").IsChecked==true) {
                if(!ValidTime()) {C("Daily").IsChecked=false;Note("请用 24 小时制填写时间，例如 07:30");return;}
            }
            plan.Daily=C("Daily").IsChecked==true;
            if(!plan.Daily)Save(); else SaveClock(true);
            Log(plan.Daily?"每日计划已启用，离开前请保持管家打开，并预先确认所需管理员权限。":"每日计划已关闭");
            if(plan.Daily && !Engine.Elevated && plan.GroupFor(plan.Jobs.Where(j=>j.Enabled).ToList()))Reopen(null);
        };
        C("All").Click+=(s,e)=>{
            foreach(var job in VisibleJobs()){job.Enabled=C("All").IsChecked==true;checks[job].IsChecked=job.Enabled;SetStatus(job,Ready(job));}
            Count();Save();
        };
        B("Add").Click+=(s,e)=>Edit(null);
        B("Check").Click+=(s,e)=>Check();
        B("Start").Click+=(s,e)=>Run(VisibleJobs().Where(j=>j.Enabled).ToList(),false);
        B("Stop").Click+=(s,e)=>{
            if(launchAt.HasValue){CancelAuto();Log("已取消自动启动");return;}
            if(active!=null && Confirm("停止队列并请求正常关闭当前任务？\n\n没有响应的程序将保留，需手动处理。") && active!=null) {
                if(deferredDay!=""){plan.LastDay=deferredDay;deferredDay="";Save();}
                active.Stop=true;B("Stop").IsEnabled=B("Pause").IsEnabled=false;Log("正在等待当前操作结束…");
            }
        };
        B("Pause").Click+=(s,e)=>{
            if(active==null)return;
            active.Pause=!active.Pause;
            B("Pause").Content=active.Pause?"继续队列":"暂停队列";
            Log(active.Pause?"当前任务继续，下一项开始前暂停":"队列已继续");
        };
        B("OpenHistory").Click+=(s,e)=>{
            try {
                if(!File.Exists(Store.History))Log("暂无已保存记录");
                Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"notepad.exe"),"\""+Store.History+"\""){UseShellExecute=false});
            } catch(Exception ex){Note(ex.Message);}
        };
        MainWindow.Closing+=(s,e)=>{
            if(active!=null){e.Cancel=true;Note("还有任务正在执行，请先点击“停止”并等待收尾。");return;}
            SaveClock(false);timer.Stop();if(floating!=null)floating.Close();
        };
        Rows();
        timer.Interval=TimeSpan.FromSeconds(1);
        timer.Tick+=(s,e)=>Tick();
        clockReady=true;
    }
    public void Begin()
    {
        if((plan.Migrated || !File.Exists(Store.FilePath)) && !Save())book.Problem="任务编号无法保存，已暂停执行。";
        Log("管家已就绪。"+(Engine.Elevated?"当前为管理员模式。":"离开电脑前建议开启管理员模式。"));
        Log("已选任务将按模块并行，每个模块一次执行一项。");
        if(plan.Daily)Log("每天 "+plan.At+" 运行勾选的任务");
        CheckStartup();ReviewOnOpen();timer.Start();
        MainWindow.Dispatcher.BeginInvoke(new Action(()=>RefreshReports(true)),DispatcherPriority.Loaded);
    }
    bool ValidTime() {
        DateTime time;
        return DateTime.TryParseExact(Get<TextBox>("Clock").Text,"HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out time);
    }
    void SaveClock(bool always) {
        if(!clockReady) return;
        if(!ValidTime()) {
            Get<TextBox>("Clock").Text=plan.At;
            Log("时间格式应为 HH:mm，已保留 "+plan.At);return;
        }
        if(plan.At==Get<TextBox>("Clock").Text && !always)return;
        plan.At=Get<TextBox>("Clock").Text;Save();
    }
    string deferredDay="",deferredTime="";
    void Tick() {
        CheckDay();CheckAuto();RetryBook();ShowFloat();RefreshReports();
        PlanLabel();
        if(active!=null) {
            int n=queue.Count(j=>Done(j));
            var elapsed=DateTime.Now-started;
            T("Elapsed").Text=elapsed.ToString(@"hh\:mm\:ss");
            T("ProgressText").Text=(active.Stop?"正在停止":active.Pause?"暂停排队":"执行中")+"    "+n+" / "+queue.Count;
            Get<ProgressBar>("Progress").Value=n;
        }
        var now=DateTime.Now;
        string today=DailyBook.Key(now);
        if(!plan.Daily || deferredDay!=today || deferredTime!=plan.At)deferredDay="";
        if((plan.Due(now) || deferredDay==today) && plan.LastDay!=today) {
            if(active!=null || dialog || !MainWindow.IsEnabled || (Get<TextBox>("Clock").IsKeyboardFocused && Get<TextBox>("Clock").Text!=plan.At) || book.Problem!="") {
                if(deferredDay=="")Log("每日计划已到，等待空闲后再检查未完成项");
                deferredDay=today;deferredTime=plan.At;
                return;
            }
            deferredDay="";
            plan.LastDay=today;
            if(!Save())return;
            Log("每日计划到时");
            Run(plan.Jobs.Where(j=>j.Enabled).ToList(),true);
        }
    }
    bool Done(Job j) {
        string s;
        return last.TryGetValue(j,out s) && (s=="已完成" || s=="未完成" || s=="已停止" || s=="需处理");
    }
    bool Confirm(string question) {
        dialog=true;
        try{return MessageBox.Show(MainWindow,question,"日常管家",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;}
        finally{dialog=false;}
    }
    void Note(string text) {
        dialog=true;
        try {MessageBox.Show(MainWindow,text,"日常管家",MessageBoxButton.OK,MessageBoxImage.Information);}
        finally{dialog=false;}
    }
    bool Save() {
        try {Store.Save(plan,Store.FilePath);return true;}
        catch(Exception ex){Log("配置未保存，请检查目录写入权限  "+ex.Message);return false;}
    }
    void Check() {
        var lines=new List<string>();
        foreach(var j in plan.Jobs) {
            string problem=j.Check(true);
            if(problem=="") {
                if(Engine.Running(j.Exe) || (!j.Mobile && Engine.Running(j.Game)))problem="助手或游戏已打开，运行时会跳过";
                else if(j.Mobile) {
                    try { if(Engine.IsPlayerOn(j.Game))problem="MuMu 已开，请先关闭以便由管家接管"; }
                    catch(Exception err){problem=err.Message;}
                }
            }
            if(problem=="" && j.EndfieldPlan()==3)problem="当前方案没有可执行的任务";
            if(FileHasNotice(j.Exe))Log(j.Title+"  Windows 可能在启动前显示安全提示。");
            string info=problem==""?"路径正常":problem;
            lines.Add(j.Title+"    "+info);Log(j.Title+"    "+info);
            SetStatus(j,problem==""?FinishedToday(j)?"今日完成":"路径正常":"请检查");
        }
        if(lines.Count>0 && lines.Count<12)
            Note(String.Join("\n\n",lines)+"\n\n仅检查路径及运行状态。未启动助手、模拟器或游戏。");
    }
    void Count() {
        int chosen=VisibleJobs().Count(j=>j.Enabled);
        if(page==3)chosen=0;
        C("All").IsChecked=chosen==0 ? (bool?)false : chosen==VisibleJobs().Count() ? true : (bool?)null;
        T("Count").Text="已选 "+chosen+" / "+VisibleJobs().Count()+" 项";
        T("PhoneCount").Text="已选 "+plan.Jobs.Count(j=>j.Mobile && j.Enabled)+" / "+plan.Jobs.Count(j=>j.Mobile);
        T("PCCount").Text="已选 "+plan.Jobs.Count(j=>!j.Mobile && j.Enabled)+" / "+plan.Jobs.Count(j=>!j.Mobile);
        int pending=PendingCount();
        B("Start").IsEnabled=active==null && pending>0 && book.Problem=="";
        B("Start").Content=chosen==0?"开始执行":pending==0?"今日已完成":"▶   开始执行  ("+pending+")";
    }
    static TextBlock Label(string title,string color,double size,bool bold) {
        return new TextBlock {Text=title,Foreground=ColorOf(color),FontSize=size,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
    }
    void SetStatus(Job j,string value) {
        last[j]=value;
        if(active!=null && queue.Contains(j) && !Done(j) && value!="排队中")
            T(j.Mobile?"StatePhone":"StatePC").Text=j.Title+"   ·   "+value;
        Border box=badges[j];
        bool ok=value=="今日完成" || value=="已完成" || value=="路径正常";
        bool fail=value=="未完成" || value=="请检查" || value=="需处理";
        bool idle=value=="待执行" || value=="未选择" || value=="已停止" || value=="未执行" || value=="排队中";
        box.Background=ColorOf(fail?"#FFF0EA":ok?"#E0F6EF":idle?"#EDF2F6":"#E4EEFF");
        box.Child=Label(value,fail?"#AC4A19":ok?"#006C56":idle?"#546A7D":"#265DAB",12,true);
    }
    Button ActionButton(string text,string tip,Action action,bool enabled) {
        var b=new Button {Content=text,ToolTip=tip,Style=(Style)MainWindow.Resources["quiet"],IsEnabled=enabled && active==null,VerticalAlignment=VerticalAlignment.Center};
        b.Click+=(s,e)=>action();
        return b;
    }
    void Move(Job j,int offset) {
        var lane=plan.Jobs.Where(x=>x.Mobile==j.Mobile).ToList();
        int pos=lane.IndexOf(j)+offset;if(pos<0 || pos>=lane.Count)return;
        int a=plan.Jobs.IndexOf(j),b=plan.Jobs.IndexOf(lane[pos]);
        plan.Jobs[a]=lane[pos];plan.Jobs[b]=j;Rows();Save();checks[j].BringIntoView();
    }
    void Edit(Job original)
    {
        CancelAuto();
        var item=original==null?new Job():original.Copy();
        if(original==null && page==1){item.Android=true;item.Game=PlayerPath;}
        var edit=new Editor(MainWindow,item,original==null);
        dialog=true;
        bool result;
        try{result=edit.Win.ShowDialog()==true;}
        finally{dialog=false;}
        if(!result)return;
        if(original==null)plan.Jobs.Add(item);
        else {
            last.Remove(original);
            if(edit.Delete)plan.Jobs.Remove(original);
            else plan.Jobs[plan.Jobs.IndexOf(original)]=item;
        }
        if(Save())Log(edit.Delete?"已删除任务  "+item.Title:"已保存  "+item.Title);
        if(!edit.Delete && page!=0 && (page==1)!=item.Mobile)Navigate(item.Mobile?1:2);
        Rows();RefreshReports(true);if(!edit.Delete)checks[item].BringIntoView();
    }
    void RefreshBusy() {
        B("Start").IsEnabled=B("Check").IsEnabled=B("Add").IsEnabled=Get<StackPanel>("Options").IsEnabled=active==null;
        B("Stop").IsEnabled=B("Pause").IsEnabled=active!=null;
        B("Grant").IsEnabled=B("Elevate").IsEnabled=active==null && !Engine.Elevated;
        B("Pause").Content="暂停队列";Rows();
    }
    async void Run(List<Job> jobs,bool scheduled,bool repeat=false,string reason="手动队列")
    {
        if(active!=null || jobs.Count==0)return;
        CancelAuto();CheckDay();
        if(book.Problem!=""){Log(book.Problem);return;}
        var now=DateTime.Now;
        if(!repeat){
            var needed=book.Pending(jobs,now);
            foreach(var j in jobs.Except(needed)){
                Log(j.Title+" 今日已经完成，自动跳过",j.Mobile?1:2);
                SetStatus(j,"今日完成");
            }
            jobs=needed;
        }
        if(jobs.Count==0){Log("已选任务今天均已完成，不重复执行。");return;}
        if(Batch.Conflict(jobs)){Log("模块配置冲突，请勿让两个模块共用一个助手程序。");return;}
        if(!scheduled && !Engine.Elevated && plan.GroupFor(jobs)){Reopen(jobs,repeat);return;}
        cause=scheduled?"定时计划":reason;
        var worker=new Batch();
        worker.Phone.RetryPlayer=plan.RetryPlayer;
        worker.PC.SameLane=plan.Jobs.Where(j=>!j.Mobile).ToList();
        worker.Phone.SameLane=plan.Jobs.Where(j=>j.Mobile).ToList();
        pcFinished=!jobs.Any(j=>!j.Mobile);
        active=worker;queue=jobs;started=DateTime.Now;
        worker.Status=(job,state)=>MainWindow.Dispatcher.Invoke(new Action(()=>OnStatus(job,state)));
        worker.Write=(mobile,line)=>MainWindow.Dispatcher.Invoke(new Action(()=>Log(line,mobile?1:2)));
        worker.Finished=(mobile,blocked)=>MainWindow.Dispatcher.Invoke(new Action(()=>{
            foreach(var j in queue.Where(j=>j.Mobile==mobile && !Done(j)))SetStatus(j,"未执行");
            if(!mobile){pcFinished=true;ShowFloat();}
            T(mobile?"StatePhone":"StatePC").Text=blocked?"需处理":worker.Stop?"已停止":"已结束";
        }));
        T("StatePhone").Text=jobs.Any(j=>j.Mobile)?"准备中":"空闲";
        T("StatePC").Text=jobs.Any(j=>!j.Mobile)?"准备中":"空闲";
        T("Elapsed").Text="00:00:00";
        foreach(var j in plan.Jobs) last[j]=jobs.Contains(j)?"排队中":FinishedToday(j)?"今日完成":"未选择";
        Get<ProgressBar>("Progress").Maximum=jobs.Count;
        Get<ProgressBar>("Progress").Value=0;
        T("ProgressText").Text="开始执行";
        nextRead=DateTime.Now.AddSeconds(15);
        RefreshBusy();ShowFloat();Log("本轮已启动   模拟器 "+jobs.Count(j=>j.Mobile)+" 项，程序 "+jobs.Count(j=>!j.Mobile)+" 项");
        try {await worker.Run(jobs,plan.ShutdownPlayer);}
        catch(Exception ex){worker.PC.Blocked=true;Log("执行中断  "+ex.Message);}
        finally {
            active=null;floatUntil=DateTime.Now.AddSeconds(12);
            foreach(var j in jobs)if(!Done(j))last[j]="未执行";
            RefreshBusy();RefreshReports(true);
            string summary=(worker.Blocked?"需要处理":worker.Stop?"已停止":"本轮结束")+"   完成 "+worker.Completed+" / "+jobs.Count+" 项";
            T("ProgressText").Text=summary;
            Get<ProgressBar>("Progress").Value=jobs.Count(j=>Done(j));
            Log(summary+(worker.Failed>0?"，请查看未完成项的记录":""));
        }
    }
    [STAThread]
    public static void Main()
    {
        bool created;
        using(var mutex=new Mutex(true,@"Local\DailyQueue_8337F0F9",out created)) {
            if(!created && Environment.GetCommandLineArgs().Contains("--reopen")) {
                try{created=mutex.WaitOne(5000);}catch(AbandonedMutexException){created=true;}
            }
            if(!created){MessageBox.Show("日常管家已经打开，请切换到现有窗口。","日常管家");return;}
            try {
                var app=new Application();
                var ui=new Desktop(Store.Read(Store.FilePath));ui.Begin();app.Run(ui.MainWindow);
            } catch(Exception ex) {MessageBox.Show("启动失败，请检查队列文件和运行环境。\n"+ex.GetBaseException().Message,"日常管家");}
        }
    }
}

public class Editor
{
    public Window Win;
    public bool Delete;
    readonly Job job;
    TextBox Box(string id){return (TextBox)Win.FindName(id);}
    Button Btn(string id){return (Button)Win.FindName(id);}
    CheckBox Check(string id){return (CheckBox)Win.FindName(id);}
    TextBlock Label(string id){return (TextBlock)Win.FindName(id);}
    ComboBox Mode { get {return (ComboBox)Win.FindName("Mode");} }
    void ReadProfiles() {
        var picker=(ComboBox)Win.FindName("Profile");
        var options=Job.Profiles(job.Kind,Value("Exe").Trim('"'));
        Show("ProfileBar",options.Count>0);
        if(options.Count==0)return;
        picker.ItemsSource=options;
        picker.SelectedItem=options.FirstOrDefault(name=>Value("Args").Contains("\""+name+"\""));
    }
    string Value(string field){return Box(field).Text.Trim();}
    void Show(string id,bool on){((FrameworkElement)Win.FindName(id)).Visibility=on?Visibility.Visible:Visibility.Collapsed;}
    void Panels(){
        bool start=Check("StartGame").IsChecked==true;
        Show("DialogOptions",Check("AutoConfirm").IsChecked==true);
        Label("GameLabel").Text=job.Mobile?"MuMuManager.exe 地址  ·  0 号实例":"游戏程序地址（可选）";
        Show("Match",Mode.SelectedIndex==1);Show("PC",!job.Mobile);Show("Android",job.Mobile);
        Show("ParamPanel",!job.Mobile && start);Show("WaitPanel",job.Mobile || start);
    }
    public Editor(Window owner,Job j,bool isNew)
    {
        job=j;Win=Desktop.Load("Edit.xaml");Win.Owner=owner;
        Win.Height=Math.Min(Win.Height,SystemParameters.WorkArea.Height-16);
        Label("TitleLabel").Text=isNew?"添加任务":"任务设置   ·   "+j.Kind;
        Show("Remove",!isNew);
        var module=(ComboBox)Win.FindName("Module");
        module.SelectedIndex=j.Mobile?1:0;module.IsEnabled=j.Kind=="自定义";
        Box("JobName").Text=j.Title;
        Box("Exe").Text=j.Exe;Box("Args").Text=j.Args;
        Box("Game").Text=j.Game;Box("GameArgs").Text=j.GameArgs;
        Box("Package").Text=j.Package;Box("Log").Text=j.Log;
        Box("Success").Text=j.Success;Box("Failure").Text=j.Failure;
        Box("Minutes").Text=j.Minutes.ToString();Box("Wait").Text=j.Wait.ToString();
        Check("Admin").IsChecked=j.Admin;Check("StartGame").IsChecked=j.StartGame;
        Check("CloseApp").IsChecked=j.CloseApp;Check("CloseGame").IsChecked=j.CloseGame;
        Box("Launcher").Text=j.Launcher;Box("ConfirmText").Text=j.ConfirmText;Box("ConfirmButton").Text=j.ConfirmButton;
        Check("AutoConfirm").IsChecked=j.AutoConfirm;Check("Follow").IsChecked=j.Follow;
        Check("ForceClose").IsChecked=j.ForceClose;
        Check("AutoConfirm").Click+=(s,e)=>Panels();
        string pc=j.Mobile?"":j.Game,android=j.Mobile?j.Game:Desktop.PlayerPath;
        module.SelectionChanged+=(s,e)=>{
            if(j.Mobile)android=Value("Game");else pc=Value("Game");
            j.Android=module.SelectedIndex==1;
            Box("Game").Text=j.Mobile?android:pc;Panels();
        };
        Mode.SelectedIndex=j.Mode;Panels();
        Mode.SelectionChanged+=(s,e)=>Panels();Check("StartGame").Click+=(s,e)=>Panels();
        switch(j.Kind){
            case "MAA":Label("Tip").Text="管家先打开明日方舟，然后尝试点击 MAA 窗口的 Link Start 按钮。请保持 MAA 主界面可见。";break;
            case "M9A":Label("Tip").Text="从本机 M9A 读取实例名称。选择方案后会填入自动开始和完成退出参数，任务内容沿用 M9A 的勾选。";break;
            case "MaaEnd":Label("Tip").Text="全套日常已包含启动游戏。若选择快速日常，请勾选下方“先由管家启动游戏”并留出启动时间。运行时保持游戏在前台。";break;
            case "ZZZ":Label("Tip").Text="一条龙会自行启动游戏。若想保留游戏，请同时移除 --close-game 并取消下方关闭游戏选项。";break;
            case "March7th":Label("Tip").Text="main 使用已配置的完整运行，可能包含已启用的周常。仅每日实训可改成 daily。保留游戏请将 Exit 改成 None 并取消下方关闭选项。";break;
            default:Label("Tip").Text="可直接粘贴 EXE 路径。助手需要支持启动后自动执行，或在参数中填写其启动命令。会常驻后台的助手请选择日志结束条件。";break;
        }
        ReadProfiles();
        ((ComboBox)Win.FindName("Profile")).SelectionChanged+=(s,e)=>{
            string profile=((ComboBox)s).SelectedItem as string;
            if(profile!=null && !Value("Args").Contains("\""+profile+"\""))
                Box("Args").Text="--autostart -i \""+profile+"\" --quit-after-run";
        };
        Box("Exe").LostKeyboardFocus+=(s,e)=>ReadProfiles();
        foreach(string id in new[]{"Exe","Game","Log","Launcher"}) {
            Btn("Pick"+id).Click+=(s,e)=>{
                var dialog=new OpenFileDialog{Filter=id=="Log"?"日志文件|*.log;*.txt|所有文件|*.*":"可执行程序|*.exe",CheckFileExists=true};
                if(dialog.ShowDialog(Win)==true) {
                    Box(id).Text=dialog.FileName;
                    if(id=="Exe")ReadProfiles();
                    if(id=="Exe" && Value("JobName")=="")Box("JobName").Text=Path.GetFileNameWithoutExtension(dialog.FileName);
                }
            };
        }
        Btn("Remove").Click+=(s,e)=>{
            if(MessageBox.Show(Win,"从列表移除“"+j.Title+"”？游戏和助手文件均会保留。","删除任务",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes){
                Delete=true;Win.DialogResult=true;
            }
        };
        Btn("Save").Click+=(s,e)=>{
            j.Title=Value("JobName");j.Exe=Value("Exe").Trim('"');j.Args=Value("Args");
            j.Game=Value("Game").Trim('"');j.GameArgs=Value("GameArgs");
            j.Launcher=Value("Launcher").Trim('"');j.ConfirmText=Value("ConfirmText");j.ConfirmButton=Value("ConfirmButton");
            j.AutoConfirm=Check("AutoConfirm").IsChecked==true;j.ForceClose=Check("ForceClose").IsChecked==true;
            j.Follow=Check("Follow").IsChecked==true;
            j.Package=Value("Package");j.Log=Value("Log").Trim('"');
            j.Success=Value("Success");j.Failure=Value("Failure");
            j.Mode=Mode.SelectedIndex;j.StartGame=!j.Mobile && Check("StartGame").IsChecked==true;
            j.Admin=Check("Admin").IsChecked==true;j.CloseApp=Check("CloseApp").IsChecked==true;
            j.CloseGame=Check("CloseGame").IsChecked==true;
            if(!Int32.TryParse(Value("Minutes"),out j.Minutes) || !Int32.TryParse(Value("Wait"),out j.Wait)){
                Label("Error").Text="请用整数填写时间";return;
            }
            string err=j.Check(false);
            if(err!=""){Label("Error").Text=err;return;}
            Win.DialogResult=true;
        };
    }
}
