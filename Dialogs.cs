using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;

// Only pass a live process whose ownership has already been verified by this job.
// No foreground input or desktop-wide button search is used.
public sealed class DialogGuard : IDisposable
{
    readonly string keyword, configuredButton;
    readonly Action<string> log;
    readonly object gate = new object();
    readonly HashSet<int> busy = new HashSet<int>();
    readonly HashSet<string> attempted = new HashSet<string>();
    readonly Dictionary<int,Stopwatch> startup = new Dictionary<int,Stopwatch>();
    volatile bool disposed;

    static readonly string[] forbidden = (
        "管理员|权限|提权|授权|允许|设备更改|更改设备|更改你的设备|控制面板|防火墙|发布者|证书|安全|风险|警告|系统设置|组策略|注册表|防护|杀毒|信任|凭据|验证码|登录|登陆|账号|帐号|账户|帐户|注册|身份|人脸|密码|密钥|绑定|换绑|解绑|扫码|访问|验证|隐私|条款|声明|许可|协议|政策|同意|知情|监护|实名|收集|共享|上传|数据传输|"+
        "安装|卸载|更新|升级|补丁|下载|修复|还原|校验|驱动|导入|覆盖|修改|保存|重置|重装|删除|清空|清除|清理|取消订阅|注销|退出|重启|关机|休眠|关闭|结束进程|终止|强制|停止|中断|放弃|丢弃|清零|不可撤销|不可逆|付款|扣费|付费|支付|购买|充值|兑换|订阅|出售|交易|消耗|耗费|花费|抽卡|抽取|转账|钱包|确认订单|"+
        "异常|错误|失败|无法|崩溃|不支持|冲突|不再运行|禁止运行|重新启动|已经运行|已在运行|命令行|脚本|插件|外挂|"+
        "uac|admin|elevat|permission|security|accesscontrol|publisher|allowthisapp|makechanges|smartscreen|firewall|defender|unsafe|warning|credential|password|signin|login|account|authenticat|verif|captcha|privacy|license|licence|consent|termsof|agree|policy|upload|"+
        "install|download|update|upgrade|repair|patch|overwrite|modify|delete|remove|reset|erase|clearall|formatdisk|shutdown|restart|reboot|sleep|logoff|logout|terminate|stop|abort|close|quit|exit|purchase|checkout|payment|paynow|charge|subscribe|spend|buy|cost|currency|billing|failed|failure|error|crash|alreadyrunning|script|powershell"
    ).Split('|');
    static readonly string[] launch = (
        "启动游戏|启动程序|启动助手|启动应用|启动任务|开启游戏|打开游戏|打开程序|打开应用|运行游戏|运行程序|运行任务|开始游戏|开始运行|开始执行|开始任务|执行任务|继续执行|继续启动|继续运行|继续游戏|立即启动|立即运行|确认启动|确定启动|确认运行|确定运行|确认开始|启动确认|运行确认|启动提示|运行提示|是否启动|是否运行|是否要启动|是否要运行|即将启动|即将运行|准备启动|准备运行|"+
        "launchgame|launchthegame|launchthisgame|launchapplication|startgame|startthegame|runthegame|starttask|runtask|continuerunning|confirmstart|confirmlaunch|confirmrun|wanttostart|wanttorun|wanttolaunch"
    ).Split('|');
    static readonly HashSet<string> yes = new HashSet<string>(
        "确定|确认|是|好|好的|继续|启动|确认启动|确定启动|启动游戏|开始游戏|进入游戏|启动程序|开始|运行|立即启动|立即运行|开始运行|开始执行|继续启动|继续运行|继续执行|启动任务|开始任务|yes|ok|start|launch|run|continue|confirm|launchgame|startgame".Split('|'));

    static string Key(string text) {
        var b = new StringBuilder();
        foreach(char c in (text ?? "").Normalize(NormalizationForm.FormKC))
            if(!Char.IsWhiteSpace(c) && c!='&' && c!='_') b.Append(Char.ToLowerInvariant(c));
        return b.ToString();
    }
    static string Label(string text) {
        string s=Key(text);
        if(s.Length>3 && s[s.Length-3]=='(' && s[s.Length-1]==')' && Char.IsLetter(s[s.Length-2]))
            s=s.Substring(0,s.Length-3);
        return s;
    }
    static bool ContainsAny(string text,string[] words) {
        foreach(string word in words) if(text.Contains(word))return true;
        return false;
    }
    public static bool Allowed(string title,string body,string button,string keyword,string configuredButton) {
        if(String.IsNullOrWhiteSpace(button) || button.Length>48 ||
            (title??"").Length>240 || (body??"").Length>700)return false;
        string t=Key(title), b=Key(body), label=Label(button);
        if(ContainsAny(t+"|"+b+"|"+label,forbidden))return false;
        string k=Key(keyword);
        bool explicitButton=!String.IsNullOrWhiteSpace(configuredButton);
        if(k.Length>0 && !t.Contains(k) && !b.Contains(k))return false;
        if(explicitButton && !String.Equals(button.Trim(),configuredButton.Trim(),StringComparison.Ordinal))return false;
        bool specific=k.Length>=2 && explicitButton && k!="提示" && k!="确认" && k!="确定" &&
                      k!="继续" && k!="对话框" && k!="message" && k!="ok";
        if(specific) return label!="" && label!="取消" && label!="否" && label!="cancel" && label!="no";
        if(!yes.Contains(label))return false;
        return ContainsAny(t+"|"+b,launch) || t=="启动" || t=="运行" || t=="启动器确认" ||
               t=="launch" || t=="run" || b=="启动" || b=="运行";
    }

    public DialogGuard(string keyword,string button,Action<string> log) {
        this.keyword=keyword; configuredButton=button; this.log=log;
    }
    public void Dispose() { lock(gate) disposed=true; }

    // Providers sometimes stall inside COM calls. Keep at most one outstanding
    // scan per PID, and discard stale results even if the provider later returns.
    public void Poll(Process verified) {
        if(disposed || verified==null)return;
        int pid;
        try {pid=verified.Id;} catch(InvalidOperationException){return;}
        lock(gate) {
            if(disposed || busy.Count>=4 || busy.Contains(pid) || attempted.Count>=6)return;
            if(!startup.ContainsKey(pid))startup.Add(pid,Stopwatch.StartNew());
            if(startup[pid].Elapsed.TotalSeconds>180)return;
            busy.Add(pid);
        }
        var elapsed=Stopwatch.StartNew();
        ThreadPool.QueueUserWorkItem(delegate {
            try {
                if(disposed || verified.HasExited)return;
                string path=verified.MainModule.FileName;
                if(String.IsNullOrEmpty(path) || path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows)+@"\",StringComparison.OrdinalIgnoreCase))return;
                string exe=Path.GetFileName(path);
                if(ContainsAny(Key(exe),new[]{"consent.exe","credentialuibroker","installer","updater","setup.exe","msiexec","rundll32","powershell","cmd.exe"}))return;
                var windows=new List<IntPtr>();
                EnumWindows(delegate(IntPtr hwnd,IntPtr data) {
                    if(Owns(hwnd,pid))windows.Add(hwnd);
                    return windows.Count<12;
                },IntPtr.Zero);
                foreach(IntPtr hwnd in windows) {
                    if(disposed || elapsed.ElapsedMilliseconds>2500 || verified.HasExited)return;
                    try {
                        if(Scan(verified,pid,exe,hwnd,elapsed))return;
                    } catch(ElementNotAvailableException) { }
                }
            } catch(Exception) { /* An inaccessible or changing UI is never a match. */ }
            finally { lock(gate)busy.Remove(pid); }
        });
    }

    static bool Owns(IntPtr hwnd,int pid) {
        int owner;
        return GetWindowThreadProcessId(hwnd,out owner)!=0 && owner==pid && IsWindowVisible(hwnd) && IsWindowEnabled(hwnd);
    }
    static bool Dialog(AutomationElement root,IntPtr hwnd) {
        var cls=new StringBuilder(128);
        GetClassName(hwnd,cls,cls.Capacity);
        if(cls.ToString()=="#32770")return true;
        IntPtr owner=GetWindow(hwnd,4);
        if(owner!=IntPtr.Zero && !IsWindowEnabled(owner))return true;
        object pattern;
        return root.TryGetCurrentPattern(WindowPattern.Pattern,out pattern) && ((WindowPattern)pattern).Current.IsModal;
    }
    bool Scan(Process process,int pid,string exe,IntPtr hwnd,Stopwatch elapsed) {
        if(!Owns(hwnd,pid))return false;
        var root=AutomationElement.FromHandle(hwnd);
        if(root==null || root.Current.ProcessId!=pid || root.Current.IsOffscreen)return false;
        if(Dialog(root,hwnd))return TryDialog(root,process,pid,exe,hwnd,elapsed);
        // Some desktop UIs implement a modal panel inside their main window.
        // Only inspect that panel. A launch button on the main page is not a dialog.
        var panels=root.FindAll(TreeScope.Descendants,new OrCondition(
            new PropertyCondition(AutomationElement.ClassNameProperty,"ContentDialog"),
            new PropertyCondition(AutomationElement.ClassNameProperty,"MessageBox"),
            new PropertyCondition(AutomationElement.ClassNameProperty,"TaskDialog"),
            new PropertyCondition(AutomationElement.ClassNameProperty,"DialogWindow")));
        foreach(AutomationElement panel in panels) {
            if(disposed || elapsed.ElapsedMilliseconds>2500)return false;
            if(panel.Current.ProcessId==pid && panel.Current.IsEnabled && !panel.Current.IsOffscreen &&
               TryDialog(panel,process,pid,exe,hwnd,elapsed))return true;
        }
        return false;
    }
    bool TryDialog(AutomationElement root,Process process,int pid,string exe,IntPtr hwnd,Stopwatch elapsed) {
        string title=root.Current.Name;
        var text=new StringBuilder();
        var choices=new List<AutomationElement>();
        var nodes=new Queue<AutomationElement>();
        nodes.Enqueue(root);
        var walker=TreeWalker.ControlViewWalker;
        int seen=0;
        while(nodes.Count>0) {
            if(disposed || elapsed.ElapsedMilliseconds>2500)return false;
            for(var node=walker.GetFirstChild(nodes.Dequeue());node!=null;node=walker.GetNextSibling(node)) {
                if(++seen>72 || disposed || elapsed.ElapsedMilliseconds>2500)return false;
                var info=node.Current;
                if(info.ProcessId!=pid)return false;
                var kind=info.ControlType;
                if(kind==ControlType.TitleBar || info.IsOffscreen)continue;
                if(info.IsPassword || kind==ControlType.Edit || kind==ControlType.Document || kind==ControlType.Hyperlink ||
                   kind==ControlType.ComboBox || kind==ControlType.RadioButton || kind==ControlType.CheckBox ||
                   kind==ControlType.List || kind==ControlType.MenuBar)return false;
                if(kind==ControlType.Button) {
                    if(info.IsEnabled)choices.Add(node);
                    continue;
                }
                if(!String.IsNullOrWhiteSpace(info.Name))text.Append(info.Name).Append(' ');
                if(text.Length>700)return false;
                nodes.Enqueue(node);
            }
        }
        if(choices.Count==0 || choices.Count>4)return false;
        string body=text.ToString(),label=null;
        AutomationElement candidate=null;
        foreach(var node in choices) {
            string name=node.Current.Name;
            if(!Allowed(title,body,name,keyword,configuredButton)) {
                string alternative=Label(name);
                if(alternative!="取消" && alternative!="否" && alternative!="关闭" && alternative!="返回" &&
                   alternative!="cancel" && alternative!="no" && alternative!="close" && alternative!="稍后")return false;
                continue;
            }
            if(candidate!=null)return false;
            candidate=node;label=name;
        }
        object invoke;
        if(candidate==null || !candidate.TryGetCurrentPattern(InvokePattern.Pattern,out invoke))return false;
        if(candidate.Current.ProcessId!=pid || candidate.Current.Name!=label || candidate.Current.IsOffscreen ||
           !candidate.Current.IsEnabled || root.Current.Name!=title || !Owns(hwnd,pid) || process.HasExited)return false;
        lock(gate) {
            if(disposed || elapsed.ElapsedMilliseconds>2500 || !attempted.Add(pid+"|"+hwnd+"|"+label))return false;
        }
        if(disposed)return false;
        ((InvokePattern)invoke).Invoke();
        if(!disposed && log!=null)log("已自动确认启动弹窗  "+exe+"  ·  "+label);
        return true;
    }

    delegate bool EnumCallback(IntPtr hwnd,IntPtr data);
    [DllImport("user32.dll")]static extern bool EnumWindows(EnumCallback callback,IntPtr data);
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
    [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")]static extern bool IsWindowEnabled(IntPtr hwnd);
    [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr hwnd,uint command);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr hwnd,StringBuilder name,int size);
}
