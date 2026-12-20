using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Collections.Generic;
using System.Management;
using System.Text.RegularExpressions;

public sealed class Session : IDisposable {
    readonly Job job;
    readonly Action<string> print;
    readonly DateTime since=DateTime.UtcNow;
    readonly int sessionId=Process.GetCurrentProcess().SessionId;
    readonly List<Tracked> seen=new List<Tracked>();
    readonly List<string> launchers=new List<string>();
    readonly Dictionary<int,DateTime> known=new Dictionary<int,DateTime>();
    public WatchLog Signal;
    public Tracked App,Game;
    public class Tracked {
        public Process Process;
        public DateTime Born;
        public string Role,Path;
        public bool Owned,Reported;
        public DialogGuard Guard;
        public bool Exited {get{return Process.HasExited;}}
        public int? Code {get{try{return Process.ExitCode;}catch{return null;}}}
    }
    public Session(Job j,Action<string> write) {
        job=j;print=write;
        if(!String.IsNullOrEmpty(j.Launcher)) {
            launchers.Add(j.Launcher);
            if(String.Equals(j.Launcher,Job.Gryph,StringComparison.OrdinalIgnoreCase)) {
                string root=Path.GetDirectoryName(j.Launcher);
                if(Directory.Exists(root))foreach(string dir in Directory.GetDirectories(root)) {
                    if(Regex.IsMatch(Path.GetFileName(dir),@"^\d+(\.\d+)+$"))launchers.Add(Path.Combine(dir,"Launcher.exe"));
                }
            }
        }
    }
    public void Say(string s){print(job.Title+"  ·  "+s);}
    static string Name(string path){return Path.GetFileName(path);}
    static bool Exact(Process p,string path) {
        return String.Equals(p.MainModule.FileName,Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase);
    }
    // Check only the candidate's parent chain. Pre-existing services do not establish ownership.
    bool Related(Process child, DateTime born) {
        int pid=child.Id;
        try {
            for(int n=0;n<7;n++){
                int parent;
                using(var proc=new ManagementObject("Win32_Process.Handle='"+pid+"'"))
                    parent=Convert.ToInt32(proc["ParentProcessId"]);
                if(parent<=0 || pid==parent)break;
                DateTime origin;
                if(known.TryGetValue(parent,out origin) && origin<=born)return true;
                using(var p=Process.GetProcessById(parent)) {
                    var t=p.StartTime.ToUniversalTime();
                    if(t<since || t>born || p.SessionId!=sessionId)return false;
                    born=t;pid=parent;
                }
            }
        }catch{}
        return false;
    }
    public Tracked Track(Process p,string role,string path,bool direct) {
        DateTime born=DateTime.MinValue;
        try {born=p.StartTime.ToUniversalTime();} catch{}
        if(!direct && role=="助手"){try{var hold=p.Handle;}catch{}}
        var item=new Tracked{Process=p,Role=role,Path=path,Born=born,Owned=direct || Related(p,born)};
        seen.Add(item);
        if(item.Owned)known[p.Id]=born;
        Say(role+"已启动  "+Name(path)+"  ·  PID "+p.Id);
        if(job.AutoConfirm && role!="游戏" && (item.Owned || role=="启动器" || (role=="助手" && job.Follow)))
            item.Guard=new DialogGuard(job.ConfirmText,job.ConfirmButton,s=>Say(Name(path)+"  "+s));
        return item;
    }
    Tracked Find(string path,string role) {
        if(String.IsNullOrEmpty(path))return null;
        Tracked result=null;
        foreach(var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path))) {
            bool keep=false;
            try {
                if(result!=null || p.HasExited || p.SessionId!=sessionId)continue;
                var born=p.StartTime.ToUniversalTime();
                if(born<since || seen.Any(old=>old.Process.Id==p.Id && old.Born==born) || !Exact(p,path))continue;
                result=Track(p,role,path,false);keep=true;
            }catch(System.ComponentModel.Win32Exception){}catch(InvalidOperationException){}
            finally{if(!keep)p.Dispose();}
        }
        return result;
    }
    void Report(Tracked it) {
        if(it==null || it.Reported || !it.Exited)return;
        it.Reported=true;
        if(it.Guard!=null)it.Guard.Dispose();
        string code="";
        try {code="  ·  退出码 "+it.Process.ExitCode;}catch{}
        Say(it.Role+"已退出  "+Name(it.Path)+"  ·  PID "+it.Process.Id+code);
    }
    public void Poll(bool dialogs) {
        foreach(var item in seen)Report(item);
        if(App!=null && App.Exited && job.Mode==1 && job.Follow) {
            var next=Find(job.Exe,"助手");
            if(next!=null) {
                App=next;
                Say("已接续重启后的助手");
            }
        }
        foreach(string path in launchers) {
            if(!seen.Any(item=>item.Path==path && !item.Reported))Find(path,"启动器");
        }
        if(!job.Mobile && (Game==null || Game.Exited) && !String.IsNullOrWhiteSpace(job.Game)) {
            var candidate=Find(job.Game,"游戏");
            if(candidate!=null)Game=candidate;
        }
        if(dialogs && (DateTime.UtcNow-since).TotalSeconds<210)foreach(var it in seen)
            if(!it.Reported && it.Guard!=null && !it.Exited)it.Guard.Poll(it.Process);
    }
    public void Disarm() {
        foreach(var item in seen)if(item.Guard!=null)item.Guard.Dispose();
    }
    bool MayForce(Tracked it) {
        if(it.Role=="启动器" || it.Born<since || it.Exited)return false;
        using(var current=Process.GetProcessById(it.Process.Id)) {
            if(current.SessionId!=sessionId || current.StartTime.ToUniversalTime()!=it.Born || !Exact(current,it.Path))return false;
            if(it.Owned)return true;
            if(job.Kind=="MaaEnd" && Signal!=null && Signal.EndfieldRunning) {
                if(it==Game && Signal.EndfieldConnected && Name(it.Path).Equals("Endfield.exe",StringComparison.OrdinalIgnoreCase))return true;
                if(it==App && job.Follow && Name(it.Path).Equals("MaaEnd.exe",StringComparison.OrdinalIgnoreCase))return true;
            }
            return false;
        }
    }
    public bool Finish(Tracked it,bool requested,bool completed) {
        if(it==null)return true;
        try {
            if(it.Exited){Report(it);return true;}
            if(!requested){Say("按设置保留"+it.Role+"  "+Name(it.Path));return false;}
            if(!it.Owned && !MayForce(it)) {
                if(it.Process.WaitForExit(3000)){Report(it);return true;}
                Say("无法核实进程归属，保留 "+Name(it.Path));return false;
            }
            var proc=it.Process;
            proc.Refresh();
            bool sent=false;
            try{sent=proc.CloseMainWindow();}catch{}
            Say((sent?"已请求关闭":"等待正常退出")+"  "+Name(it.Path));
            if(!proc.WaitForExit(sent?9000:4000)) {
                if(!completed || !job.ForceClose || !MayForce(it))return false;
                Say("正常退出超时，强制关闭本轮进程  "+Name(it.Path)+"  ·  PID "+proc.Id);
                proc.Kill();
                if(!proc.WaitForExit(6000))return false;
            }
            Report(it);return true;
        }catch(Exception ex) {
            if(it.Exited){Report(it);return true;}
            Say("关闭失败  "+Name(it.Path)+"  "+ex.Message);return false;
        }
    }
    public void Dispose() {
        Disarm();
        foreach(var it in seen) {
            try {
                Report(it);
                if(!it.Reported)Say(it.Role+"仍在运行  "+Name(it.Path)+"  ·  PID "+it.Process.Id);
            }catch{}
            it.Process.Dispose();
        }
    }
}
