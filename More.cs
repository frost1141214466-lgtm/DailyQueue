using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Collections.Generic;
using System.Diagnostics;

public static class More {
    public static void Check(Action<bool,string> expect,Job custom,Job m1,Job m2,Job log,string path,string calls) {
        expect(DialogGuard.Allowed("启动确认","是否继续运行游戏？","确定","",""),"normal start dialog");
        expect(!DialogGuard.Allowed("提示","尚未选择","确定","",""),"generic confirmation ignored");
        expect(DialogGuard.Allowed("提示","准备进入大厅","进入","进入大厅","进入"),"matched custom rule");
        expect(!DialogGuard.Allowed("提示","准备进入大厅","确定","进入大厅","进入"),"wrong button refused");
        foreach(string denied in new[]{"管理员权限","支付","删除","更新","安装","账号","隐私","用户协议","Windows 安全"})
            expect(!DialogGuard.Allowed("启动确认","准备进入大厅 "+denied,"进入","进入大厅","进入"),"excluded "+denied);
        var folder=Directory.GetParent(Store.Dir.TrimEnd('\\')).FullName;
        var cfg=Path.Combine(folder,"outputs","queue.json");
        if(File.Exists(cfg)){
            var old=Store.Read(cfg);
            var end=old.Jobs.FirstOrDefault(x=>x.Kind=="MaaEnd");
            if(end!=null && !File.ReadAllText(cfg).Contains("\"Version\""))
                expect(end.Follow && end.AutoConfirm && end.ForceClose && end.Launcher==Job.Gryph,"old profile migrated in memory");
        }
        var defaults=Plan.Defaults();
        expect(defaults.GroupFor(defaults.Jobs) && !defaults.GroupFor(new List<Job>{defaults.Jobs[0]}),"group authorization limited to relevant presets");
        expect(defaults.Review("1,2").SequenceEqual(defaults.Jobs.Skip(1).Take(2)) && defaults.Review("4,4").Count==0 && defaults.Review("-1").Count==0,"review only saved selections");
        defaults.Jobs.Add(custom);
        expect(!defaults.GroupFor(defaults.Jobs) && defaults.Review("1,5").Count==0,"custom programs excluded from grouped authorization");
        defaults.GroupConsent=false;
        expect(defaults.Review("1,2").Count==0,"authorization preference");
        var gate=Guid.NewGuid().ToString("N")+".gate";
        var pc=custom.Copy();pc.Exe=Path.Combine(Store.Dir,"SecondMock.exe");pc.Args="gate "+gate;
        var pc2=pc.Copy();pc2.Args="";
        var set=new List<Job>{m1,pc,m2,pc2};
        expect(Batch.Conflict(new List<Job>{m1,custom}) && !Batch.Conflict(set),"same executable collision prevented");
        File.WriteAllLines(path,new[]{"0","-"});File.WriteAllText(calls,"");
        bool parallel=false,closedFirst=false,next=false;
        var batch=new Batch();
        batch.Status=(j,status)=>{
            if(j==m1 && status=="运行中")parallel=Engine.Running(pc.Exe);
            if(j==pc2 && status=="检查中")next=File.Exists(gate) && !Engine.Running(pc.Exe);
        };
        batch.Write=(m,text)=>{};
        batch.Finished=(m,blocked)=>{
            if(m) {
                closedFirst=File.ReadAllLines(path)[0]=="0" && Engine.Running(pc.Exe);
                File.WriteAllText(gate,"ok");
            }
        };
        batch.Run(set,true).Wait();
        expect(parallel && batch.Completed==4 && !batch.Blocked,"independent simultaneous execution");
        expect(closedFirst && next,"MuMu closed before PC completion, sequential PC handoff");
        var renewed=log.Copy();renewed.Args="restart";renewed.Follow=true;
        bool saw=false;
        var e=new Engine{Status=(j,s)=>{},Write=s=>{if(s.Contains("已接续"))saw=true;}};
        e.Run(new List<Job>{renewed},false);
        expect(saw && e.Completed==1,"replacement process and delayed log");
        var force=custom.Copy();force.StartGame=true;force.Game=pc.Exe;force.GameArgs="hold";force.Wait=0;force.ForceClose=true;
        bool killed=false,clear=false;
        e=new Engine{Status=(j,s)=>{if(j==pc2 && s=="检查中")clear=!Engine.Running(pc.Exe);},Write=s=>{if(s.Contains("强制关闭"))killed=true;}};
        e.Run(new List<Job>{force,pc2},false);
        expect(killed && clear && e.Completed==2 && !e.Blocked,"owned stuck mock closed before next task");
        using(var own=Process.Start(pc.Exe,"delay")) {
            Thread.Sleep(100);
            e=new Engine{Status=(j,s)=>{},Write=s=>{}};
            e.Run(new List<Job>{force},false);
            expect(!own.HasExited && e.Failed==1,"preexisting game left alone");
            own.WaitForExit();
        }
    }
}
