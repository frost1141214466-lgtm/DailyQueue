using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

class Tests
{
    static int count;
    static void Expect(bool ok,string info) {
        if(!ok)throw new Exception("FAIL  "+info);
        Console.WriteLine("PASS  "+info);count++;
    }
    static void Render(Window window,string file,int w,int h) {
        var root=(FrameworkElement)window.Content;
        window.Width=w;window.Height=h;
        root.Measure(new Size(w,h));root.Arrange(new Rect(0,0,w,h));root.UpdateLayout();
        var dest=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
        var visual=new DrawingVisual();
        using(var c=visual.RenderOpen()) {
            c.DrawRectangle(window.Background,null,new Rect(0,0,w,h));
            c.DrawRectangle(new VisualBrush(root),null,new Rect(root.Margin.Left,root.Margin.Top,root.ActualWidth,root.ActualHeight));
        }
        dest.Render(visual);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(dest));
        using(var s=File.Create(file)){png.Save(s);}
        Expect(new FileInfo(file).Length>(file=="overlay.png"?1800:7500),"WPF render "+file);
    }
    static void Cases()
    {
        DayTests.Check(Expect);
        Plan p=Plan.Defaults();
        Expect(p.Jobs.Count==5,"five presets");
        foreach(var j in p.Jobs) {
            var issue=j.Check(true);
            Expect(issue=="",j.Kind+" paths  "+issue);
        }
        var custom=new Job{Title="本地示例",Exe=Path.Combine(Store.Dir,"QueueMock.exe"),Minutes=1,Args=""};
        p.Jobs.Add(custom);
        p.Jobs[0].Enabled=false;
        var dst=Path.Combine(Store.Dir,"roundtrip.json");
        Store.Save(p,dst);Store.Save(p,dst);
        Plan back=Store.Read(dst);
        Expect(back.Jobs.Count==6 && back.Jobs[5].Title==custom.Title && back.Jobs[2].Args.Contains("全套日常") && !back.Jobs[0].Enabled,"add, persist, reload");
        Expect(File.Exists(dst+".bak"),"backup");
        var time=new DateTime(2026,12,18,7,30,42);
        Expect(!p.Due(time),"schedule initially off");
        p.Daily=true;
        Expect(p.Due(time) && !p.Due(time.AddMinutes(1)),"scheduled minute");
        p.LastDay="2026-12-18";
        Expect(!p.Due(time) && p.Due(time.AddDays(1)),"avoid double daily run");
        var log=custom.Copy();log.Mode=1;
        log.Log="controlled.log";log.Success="模拟完成";log.Failure="模拟失败";
        string file=log.LogPath;
        File.WriteAllText(file,"模拟完成\n");
        var read=new WatchLog(log);
        Expect(read.Read()==0,"old completion ignored");
        byte[] data=Encoding.UTF8.GetBytes("模拟完成\n");
        using(var s=File.Open(file,FileMode.Append,FileAccess.Write,FileShare.ReadWrite)) {
            s.Write(data,0,5);s.Flush();Expect(read.Read()==0,"split UTF8 held");
            s.Write(data,5,data.Length-5);s.Flush();Expect(read.Read()==1,"split UTF8 completed");
        }
        File.WriteAllText(file,"模拟失败 模拟完成\n");
        Expect(read.Read()==-1,"failure wins after truncate");
        log.Log="changed-*.log";read=new WatchLog(log);
        File.WriteAllText("changed-"+Guid.NewGuid().ToString("N")+".log","模拟完成\n");
        Expect(read.Read()==1,"date rollover and wildcard");
        var mxu=p.Jobs[2].Copy();mxu.Log=file;read=new WatchLog(mxu);
        File.AppendAllText(file,"停止任务请求已发送\nkind: tasks-completed\n");
        Expect(read.Read()==-1,"MXU cancelled run is not completion");
        log.Log="controlled.log";log.Args="log";
        var fail=custom.Copy();fail.Args="fail";
        var missing=custom.Copy();missing.Exe=Path.Combine(Store.Dir,"not-found-test.exe");
        var engine=new Engine{Status=(j,s)=>{},Write=s=>Console.WriteLine("  "+s)};
        engine.Run(new List<Job>{custom,missing,fail,log},false);
        Expect(engine.Completed==2 && engine.Failed==2 && !engine.Blocked,"queue, missing executable, nonzero exit, log completion");
        var delay=custom.Copy();delay.Args="delay";
        engine=new Engine{Status=(j,s)=>{},Write=s=>{}};
        engine.Pause=true;
        var thread=Task.Run(()=>engine.Run(new List<Job>{delay,custom},false));
        Thread.Sleep(350);
        Expect(!Engine.Running(custom.Exe),"pause before start");
        engine.Pause=false;
        for(int i=0;i<40 && !Engine.Running(custom.Exe);i++)Thread.Sleep(100);
        Expect(Engine.Running(custom.Exe),"resume starts job");
        var other=new Engine{Status=(j,s)=>{},Write=s=>{}};
        other.Run(new List<Job>{custom},false);
        Expect(other.Failed==1 && Engine.Running(custom.Exe),"existing app not taken over");
        engine.Stop=true;
        Expect(thread.Wait(6000) && engine.Completed==0 && !Engine.Running(custom.Exe),"stop suppresses next job");
        var mobile1=custom.Copy();
        mobile1.Kind="MAA";mobile1.Game=Path.Combine(Store.Dir,@"MockPlayer\MuMuManager.exe");
        mobile1.Package="demo.first";mobile1.Wait=0;
        var mobile2=mobile1.Copy();
        mobile2.Kind="M9A";mobile2.Package="demo.second";
        string path=Path.Combine(Store.Dir,@"MockPlayer\state.txt");
        string calls=Path.Combine(Store.Dir,@"MockPlayer\commands.txt");
        File.WriteAllText(calls,"");File.WriteAllLines(path,new[]{"0","-"});
        var shared=new Engine{Status=(j,s)=>{},Write=s=>Console.WriteLine("  "+s)};
        shared.Run(new List<Job>{mobile1,mobile2},true);
        string[] history=File.ReadAllLines(calls);
        Expect(shared.Completed==2 && shared.Failed==0 && !shared.Blocked,"both mobile jobs completed");
        Expect(history.Count(x=>x=="control -v 0 launch")==1 && history.Count(x=>x=="control -v 0 shutdown")==1,"single shared emulator launch and shutdown");
        Expect(history.Count(x=>x.Contains("app launch"))==2 && history.Count(x=>x.Contains("app close"))==2,"both games opened and closed separately");
        Expect(File.ReadAllLines(path).SequenceEqual(new[]{"0","-"}),"simulator off after queue");
        File.WriteAllText(calls,"");File.WriteAllLines(path,new[]{"1","demo.first"});
        var foreign=new Engine{Status=(j,s)=>{},Write=s=>{}};
        foreign.Run(new List<Job>{mobile1},true);
        Expect(foreign.Failed==1 && File.ReadAllLines(calls).All(x=>x=="info -v 0"),"preexisting emulator remains untouched");
        More.Check(Expect,custom,mobile1,mobile2,log,path,calls);
        var sample=new Engine.Health(mobile2);
        Expect(sample.Sample(20,null,true)==null && sample.Sample(40,null,true)==null && sample.Sample(60,null,false)==null && sample.Sample(80,null,true)==null && sample.Sample(100,null,true)==null && sample.Sample(120,null,true)!=null,"three consecutive failures required, healthy probe resets");
        var diagnostic=new WatchLog(log);
        File.AppendAllText(file,"实时画面为空\n");
        diagnostic.Read();
        sample=new Engine.Health(mobile2);
        Expect(diagnostic.PictureLost==1 && sample.Sample(20,diagnostic,false)==null && sample.Sample(120,diagnostic,false)!=null,"today's picture lost warning triggers after grace period");
        File.AppendAllText(file,"[op=MonitorLog] 累计已刷 4 次\n");
        diagnostic.Read();
        Expect(diagnostic.Progress==1 && sample.Sample(140,diagnostic,false)==null,"progress clears warning");
        foreach(bool recovered in new[]{true,false}){
            var frozen=mobile2.Copy();frozen.Args="hold";frozen.ForceClose=true;frozen.Minutes=2;
            File.WriteAllLines(path,new[]{"0","-"});File.WriteAllText(calls,"");
            int starts=0,retries=0;
            var retry=new Engine{ProbeSpeed=40,Write=line=>Console.WriteLine(line)};
            retry.Status=(j,state)=>{
                if(j!=frozen)return;
                if(state=="重试 1/1"){retries++;if(recovered)frozen.Args="";}
                if(state=="运行中" && ++starts>0 && frozen.Args=="hold")File.WriteAllLines(path,new[]{"1","-"});
            };
            retry.Run(new List<Job>{mobile1,frozen},true);
            var steps=File.ReadAllLines(calls);
            Expect(starts==2 && retries==1 && steps.Count(x=>x=="control -v 0 launch")==2 && steps.Count(x=>x=="control -v 0 shutdown")==2 && steps.Count(x=>x.Contains("app launch") && x.Contains("demo.first"))==1 && retry.Completed==(recovered?2:1) && retry.Failed==(recovered?0:1),"retry only stalled job once, recovery="+recovered);
        }
        var app=new Application();
        var defaults=Plan.Defaults();
        var ui=new Desktop(defaults);
        var localDir=Path.Combine(Directory.GetParent(Store.Dir.TrimEnd('\\')).FullName,"outputs");
        if(File.Exists(Path.Combine(localDir,"history.log")))ui.LoadSample(localDir);
        var reports=defaults.Jobs.Select(j=>Figures.Load(j,DailyBook.Key(DateTime.Now))).ToList();
        ui.DrawBrief(reports);
        var report=ui.CreateReport();ui.DrawReport(report,reports);
        Render(report,"figures.png",865,779);
        ui.AddLine("管家已就绪。离开电脑前建议开启管理员模式。",0,false);
        ui.AddLine("已选任务将按模块并行，每个模块一次执行一项。",0,false);
        ui.AddLine("今日已完成 "+defaults.Jobs.Count(j=>ui.book.Success(j,DateTime.Now)!=null)+" 项。",0,false);
        Render(ui.MainWindow,"preview.png",1142,733);
        Expect(((StackPanel)ui.MainWindow.FindName("PhoneRows")).Children.Count==2 && ((StackPanel)ui.MainWindow.FindName("PCRows")).Children.Count==3,"two module lists");
        ui.AddLine("明日方舟  ·  助手已启动  MAA.exe  ·  PID 2048",1,false);
        ui.AddLine("明日方舟：终末地  ·  游戏已启动  Endfield.exe  ·  PID 4096",2,false);
        ((TextBlock)ui.MainWindow.FindName("StatePhone")).Text="重返未来：1999   ·   运行中";
        ((TextBlock)ui.MainWindow.FindName("StatePC")).Text="明日方舟：终末地   ·   运行中";
        ui.PrepareFloat();ui.FillFloat(1,5);
        Render(ui.floating,"overlay.png",278,94);
        Expect(!ui.floating.Focusable && !ui.floating.IsHitTestVisible && !ui.floating.ShowActivated,"non-interactive overlay layout");
        Render(ui.DailyWindow(),"calendar.png",700,556);
        Render(ui.MainWindow,"compact.png",951,560);
        ui=new Desktop(defaults);ui.DrawBrief(reports);
        ((Button)ui.MainWindow.FindName("NavSettings")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Render(ui.MainWindow,"options.png",1140,733);
        var edit=new Editor(null,defaults.Jobs[1].Copy(),false);
        Render(edit.Win,"settings.png",642,675);
        var profile=(ComboBox)edit.Win.FindName("Profile");
        Expect((string)profile.SelectedItem=="日常-长草","read local M9A profiles");
        profile.SelectedItem="日常-活动";
        Expect(((TextBox)edit.Win.FindName("Args")).Text.Contains("日常-活动"),"switch profile via UI");
        profile.SelectedItem="日常-长草";
        Expect(Job.Profiles("MaaEnd",defaults.Jobs[2].Exe).Contains("全套日常"),"read local MaaEnd profiles");
        var add=new Editor(null,new Job(),true);
        Render(add.Win,"new.png",642,675);
        Expect(((TextBox)edit.Win.FindName("Args")).Text.Contains("日常-长草"),"M9A UI preset");
        Expect(((TextBox)add.Win.FindName("Exe")).Text=="","blank new task");
        ((ComboBox)add.Win.FindName("Module")).SelectedIndex=1;
        Expect(((TextBox)add.Win.FindName("Game")).Text==Desktop.PlayerPath,"custom module choice");
        Console.WriteLine("Passed "+count);
    }
    [STAThread] public static int Main(string[] args) {
        try{if(args.Contains("--smoke"))Desktop.Smoke();else Cases();return 0;}catch(Exception e){Console.WriteLine(e);return 1;}
    }
}
public partial class Desktop {
    internal void LoadSample(string dir){book=new DailyBook(plan,dir);last.Clear();Rows();}
}
