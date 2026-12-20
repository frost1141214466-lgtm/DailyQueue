using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Diagnostics;

static class DayTests {
    public static void Check(Action<bool,string> expect) {
        var p=Plan.Defaults();
        var date=new DateTime(2026,12,19,18,20,0);
        var dir=Directory.CreateDirectory(Path.Combine(Store.Dir,"test-"+Guid.NewGuid().ToString("N"))).FullName;
        File.WriteAllText(Path.Combine(dir,"history.log"),"2026-12-19 13:13:03   明日方舟：终末地  收到本轮完成信号\n"+
            "2026-12-19 14:39:57  [模拟器]  明日方舟  ·  收到本轮完成信号\n"+
            "2026-12-19 14:40:01  [模拟器]  结束   明日方舟\n"+
            "2026-12-19 14:51:27  [模拟器]  结束   重返未来：1999\n"+
            "2026-12-19 14:53:20  [程序]  开始   绝区零\n"+
            "2026-12-19 14:58:01  [程序]  结束   崩坏：星穹铁道\n",Encoding.UTF8);
        var book=new DailyBook(p,dir);
        expect(book.Pending(p.Jobs,date).Single().Kind=="ZZZ","legacy V1/V2 completion and interrupted attempt parsed");
        expect(book.Records.Count(x=>x.Id==p.Jobs[0].Id)==1,"signal and finish merged");
        expect(book.Pending(p.Jobs,date.AddDays(1)).Count==5,"date rollover releases all five");
        var j=p.Jobs[3];
        book.Mark(j,"检查中","test",date);book.Mark(j,"未完成","test",date.AddMinutes(1));
        expect(book.Success(j,date)==null,"failed tasks still eligible");
        book.Mark(j,"检查中","test",date);book.Mark(j,"已停止","test",date.AddMinutes(1));
        expect(book.Success(j,date)==null,"stopped tasks eligible");
        book.Mark(j,"检查中","test",date);book.Mark(j,"任务完成","test",date.AddMinutes(5));book.Save();
        var restore=new DailyBook(p,dir);
        expect(restore.Pending(p.Jobs,date).Count==0,"success persists before cleanup or restart");
        book.Mark(j,"需处理","test",date.AddMinutes(6));book.Save();
        j.Title="renamed";p.Jobs.Reverse();
        expect(new DailyBook(p,dir).Success(j,date).Result.Contains("待收尾"),"renaming and failed cleanup cannot repeat a successful job");
        var custom=new Job{Title="renamed"};p.Jobs.Add(custom);p.AssignIds();
        expect(book.Pending(p.Jobs,date).Single()==custom,"same title different task IDs");
        book.Mark(custom,"检查中","test",date);book.Mark(custom,"任务完成","test",date.AddDays(1));
        expect(book.Success(custom,date)==null && book.Success(custom,date.AddDays(1))!=null,"overnight completion uses finish date");
        File.WriteAllText(Path.Combine(dir,"daily.json"),"/malformed");
        expect(new DailyBook(p,dir).Problem!="","damaged ledger blocks automatic start");
        var ms=new Figures();
        ms.Arknights(new[]{"[2026-12-18 12:00:00]","理智：300/300","[2026-12-19 15:30:10] LinkStart Enter","理智：123/180","开始行动 1~2 次，-42 理智","UR-7 掉落统计：","糖：7 (+2)","当前次数：2"},"2026-12-19");
        ms.Finish();
        expect(ms.Rounds.Single().First==123 && ms.Rounds[0].RecordedCost==42 && ms.Rounds[0].Drops["糖"]==2,"MAA dated readings, explicit costs and incremental drops");
        var rev=new Figures();
        rev.Reverse(new[]{"2026-12-19 12:33:55 [op=MonitorLog] 任务结束，总共刷了 18 次","2026-12-19 12:33:55 [op=MonitorMarkdown] 任务结束，总共刷了 18 次","2026-12-19 12:33:56 [op=MonitorMarkdown] 材料掉落总结 <span>银矿 ×3</span>"},
            new[]{"2026-12-19 12:31:32 当前体力：240","2026-12-19 12:31:40 当前体力：10","2026-12-19 12:32:55 当前体力：120","2026-12-19 12:33:20 剩余体力：2"},"2026-12-19");
        rev.Finish();var m9=rev.Rounds.Single();
        expect(m9.Actions==18 && m9.Drops["银矿"]==3 && m9.Rising && !m9.Facts.Contains("净减少") && m9.Last==2,"M9A merged logs, no double counting or cost inferred across refill");
        var z=new Figures();
        z.Zenless(new[]{"[10:02:02] 剩余电量 315 储蓄电量 23 以太电池 4","[10:02:03] 指令[ 体力刷本 ] 节点 A -> 挑战完成 返回状态 成功","[10:02:04] 指令[ 体力刷本 ] 节点 挑战完成 -> 退出 返回状态 成功","[10:04:00] 剩余电量 15 储蓄电量 23 以太电池 4"});
        z.Finish();
        expect(z.Rounds.Single().ChallengeCount==1 && z.Rounds[0].Facts.Contains("净减少 300"),"ZZZ challenge transition counted once");
        var rail=new Figures();
        rail.Rail(new[]{"2026-12-19 12:00:01,001 | INFO | 开拓力：222/300","2026-12-19 12:00:03,001 | INFO | 已结算 22 次","2026-12-19 12:00:04,001 | INFO | 开拓力剩余 2/300","2026-12-19 12:01:02,001 | INFO | 每日实训活跃度 500/500","2026-12-20 10:00:00 | INFO | 开拓力：166/300"},"2026-12-19");
        rail.Finish();
        expect(rail.Rounds.Count==2 && rail.Rounds[0].Settled==22 && rail.Latest.Contains("2/300") && rail.Rounds[1].Facts.Contains("500/500"),"March7th round and activity dates");
        var end=new Figures();
        var temp=Directory.CreateDirectory(Path.Combine(dir,"history")).FullName;
        File.WriteAllText(Path.Combine(temp,"1.json"),"[{\"startedAt\":\""+date.ToUniversalTime().ToString("o")+"\",\"tasks\":[{\"status\":\"succeeded\"},{\"status\":\"failed\"}],\"logs\":[{\"message\":\"当前理智：32/240\"}]}]");
        end.Endfield(temp,"2026-12-19");end.Finish();
        expect(end.Rounds.Single().Last==32 && end.Rounds[0].Facts.Contains("失败 1 项"),"Endfield history local day and partial completion");
        expect(Figures.Load(custom,"2026-12-19").Message!="","unavailable data does not report zero");
        var isolated=Directory.CreateDirectory(Path.Combine(dir,"smoke")).FullName;
        var executable=Path.Combine(isolated,"MockQueueTest.exe");
        File.Copy(System.Reflection.Assembly.GetExecutingAssembly().Location,executable);
        File.Copy(Path.Combine(Store.Dir,"QueueMock.exe"),Path.Combine(isolated,"QueueMock.exe"));
        using(var t=Process.Start(new ProcessStartInfo(executable,"--smoke"){WorkingDirectory=isolated,UseShellExecute=false,CreateNoWindow=true})){
            expect(t.WaitForExit(26000) && t.ExitCode==0,"isolated WPF startup countdown, restart and deferred schedule");
        }
        var root=Path.Combine(Directory.GetParent(Store.Dir.TrimEnd('\\')).FullName,"outputs");
        if(File.Exists(Path.Combine(root,"queue.json")) && File.Exists(Path.Combine(root,"history.log"))) {
            var local=Store.Read(Path.Combine(root,"queue.json"));
            var sample=new DailyBook(local,root);
            Console.WriteLine("Local history loaded, completed today: "+local.Jobs.Count(x=>sample.Success(x,DateTime.Now)!=null));
            expect(sample.Problem=="" && local.Jobs.Select(x=>x.Id).Distinct().Count()==local.Jobs.Count,"real queue and historical data readable");
        }
    }
}
public partial class Desktop {
    internal static void Smoke(){
        if(Path.GetFileName(System.Reflection.Assembly.GetExecutingAssembly().Location)!="MockQueueTest.exe" || File.Exists(Store.FilePath))throw new Exception("Smoke requires fresh isolated directory");
        var app=new Application();
        var p=new Plan{StartOnOpen=true,FloatEnabled=false};
        var j=new Job{Exe=Path.Combine(Store.Dir,"QueueMock.exe"),Title="Mock",Args="delay",Minutes=1};
        p.Jobs.Add(j);
        var d=new Desktop(p);
        d.Begin();
        if(!d.launchAt.HasValue)throw new Exception("Missing countdown");
        var frame=new DispatcherFrame();
        var t=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(150)};
        DateTime timeout=DateTime.Now.AddSeconds(21);
        t.Tick+=(s,e)=>{if((d.active==null && d.FinishedToday(j)) || DateTime.Now>timeout)frame.Continue=false;};
        t.Start();Dispatcher.PushFrame(frame);t.Stop();d.timer.Stop();
        if(d.lastFigures==null || d.lastFigures.Count!=1 || ((TextBlock)d.Get<StackPanel>("Numbers").Children[0]).Text.Contains("正在读取"))throw new Exception("Startup figures were not drawn");
        if(d.active!=null || !d.FinishedToday(j))throw new Exception("Startup job did not complete");
        var p2=Store.Read(Store.FilePath);
        var d2=new Desktop(p2);d2.Begin();d2.timer.Stop();
        if(d2.launchAt.HasValue || !d2.FinishedToday(p2.Jobs[0]) || d2.B("Start").IsEnabled)throw new Exception("Duplicate startup");
        p2.Daily=true;p2.At=DateTime.Now.ToString("HH':'mm");
        d2.dialog=true;d2.Tick();
        if(d2.deferredDay=="" || p2.LastDay!="")throw new Exception("Missed deferred schedule");
        d2.dialog=false;d2.Tick();
        if(d2.deferredDay!="" || p2.LastDay=="" || d2.active!=null || d2.book.Records.Count!=1)throw new Exception("Duplicate scheduled execution");
        var recordPath=Path.Combine(Store.Dir,"daily.json");
        using(var locked=File.Open(recordPath,FileMode.Open,FileAccess.Read,FileShare.None))d2.SaveBook();
        if(!d2.retryAt.HasValue || d2.book.Problem=="")throw new Exception("Not waiting for storage");
        d2.retryAt=DateTime.Now;d2.RetryBook();
        if(d2.book.Problem!="" || d2.retryAt.HasValue)throw new Exception("Storage recovery error");
    }
}
