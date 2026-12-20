using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Threading.Tasks;
using System.Globalization;

public partial class Desktop {
    Window details;
    bool reading,refreshAfterRead;
    DateTime nextRead=DateTime.MinValue;
    int refreshId;
    List<Figures> lastFigures;
    string lastDate;
    void SetupReports(){
        B("Info").Click+=(s,e)=>OpenReport();
        B("AllFacts").Click+=(s,e)=>OpenReport();
        var hint=Get<Border>("AdminHint");
        if(Engine.Elevated)hint.Visibility=Visibility.Collapsed;
        B("DismissHint").Click+=(s,e)=>hint.Visibility=Visibility.Collapsed;
        B("Grant").Click+=(s,e)=>Reopen(null);
        Get<StackPanel>("Numbers").Children.Add(Label("正在读取本地助手记录…","#607793",12,false));
    }
    internal void DrawBrief(List<Figures> list){
        var root=Get<StackPanel>("Numbers");root.Children.Clear();
        foreach(var entry in list.Where(x=>x.Kind!="自定义").Take(5)){
            var row=new Grid{Margin=new Thickness(0,3,0,3),ToolTip=entry.Title+" · 最近有体力记录的一轮"};
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});
            row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1.23,GridUnitType.Star)});
            var name=Label(entry.Title,"#455B78",12,false);
            name.Margin=new Thickness(0,0,7,0);row.Children.Add(name);
            var text=Label(entry.Latest,"#255797",12,true);
            text.HorizontalAlignment=HorizontalAlignment.Right;Grid.SetColumn(text,1);row.Children.Add(text);
            root.Children.Add(row);
        }
        if(root.Children.Count==0)root.Children.Add(Label("暂无可展示的助手读数","#617691",12,false));
    }
    static List<Figures> ReadReports(List<Job> jobs,string date){
        return jobs.Select(job=>Figures.Load(job,date)).ToList();
    }
    async void RefreshReports(bool now=false){
        if(reading){if(now)refreshAfterRead=true;return;}
        if(!now && DateTime.Now<nextRead)return;
        nextRead=DateTime.Now.AddMinutes(active==null?5:1);
        reading=true;
        try{
            string date=DailyBook.Key(DateTime.Now);
            var jobs=plan.Jobs.Select(j=>j.Copy()).ToList();
            var output=await Task.Run(()=>ReadReports(jobs,date));
            if(date!=DailyBook.Key(DateTime.Now) || refreshAfterRead){refreshAfterRead=true;return;}
            lastFigures=output;lastDate=date;DrawBrief(output);
            if(details!=null && (string)((ComboBox)details.FindName("Date")).SelectedItem==date)
                DrawReport(details,output);
        }catch{ /* No effect on task operation or completion. */ }
        finally{reading=false;if(refreshAfterRead){refreshAfterRead=false;RefreshReports(true);}}
    }
    static TextBlock Wrap(string text,string ink,double size) {
        return new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Foreground=ColorOf(ink),FontSize=size,LineHeight=19,VerticalAlignment=VerticalAlignment.Center};
    }
    internal void DrawReport(Window view,List<Figures> data){
        var list=(StackPanel)view.FindName("Games");
        list.Children.Clear();
        foreach(var game in data){
            var group=new StackPanel();
            var header=new DockPanel{ToolTip=game.Source,Margin=new Thickness(14,10,14,8)};
            var extra=Label(game.Rounds.Count==0?"暂无明细":game.Rounds.Count+" 条记录","#627A97",12,false);
            DockPanel.SetDock(extra,Dock.Right);header.Children.Add(extra);
            header.Children.Add(Label(game.Title,"#1D3B62",14.5,true));
            group.Children.Add(header);
            if(game.Message!=""){
                var noData=Wrap(game.Message,"#7C8DA3",12);noData.Margin=new Thickness(14,2,14,12);group.Children.Add(noData);
            }
            foreach(var run in game.Rounds.AsEnumerable().Reverse()){
                var grid=new Grid{Margin=new Thickness(14,7,14,7)};
                grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(59)});
                grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(180)});
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                var stamp=Label(run.Stamp,"#627B95",12.5,false);stamp.FontFamily=new FontFamily("Consolas");
                grid.Children.Add(stamp);
                var metric=Wrap(run.Reading,run.Last.HasValue?"#185CB2":"#808C9C",13);
                metric.FontWeight=FontWeights.SemiBold;metric.Margin=new Thickness(0,0,9,0);
                Grid.SetColumn(metric,1);grid.Children.Add(metric);
                var detail=Wrap(run.Facts==""?"仅记录体力读数":run.Facts,"#3C536D",12.5);Grid.SetColumn(detail,2);grid.Children.Add(detail);
                group.Children.Add(new Border{Child=grid,BorderThickness=new Thickness(0,1,0,0),BorderBrush=ColorOf("#EAF0F7")});
            }
            list.Children.Add(new Border{Child=group,Margin=new Thickness(0,0,0,9),Background=Brushes.White,CornerRadius=new CornerRadius(9),BorderThickness=new Thickness(1),BorderBrush=ColorOf("#DBE5F1")});
        }
        if(data.Count==0)list.Children.Add(Wrap("先添加任务，即可查看相应日志。","#62778D",13));
    }
    internal Window CreateReport(){
        var win=Load("Figures.xaml");
        win.Width=Math.Min(win.Width,SystemParameters.WorkArea.Width-18);
        win.Height=Math.Min(win.Height,SystemParameters.WorkArea.Height-18);
        var date=(ComboBox)win.FindName("Date");
        var options=Enumerable.Range(0,14).Select(i=>DailyBook.Key(DateTime.Today.AddDays(-i)))
            .Concat(book.Records.Select(x=>x.Day)).Distinct().OrderByDescending(x=>x).ToList();
        date.ItemsSource=options;date.SelectedItem=DailyBook.Key(DateTime.Today);
        return win;
    }
    void OpenReport(){
        CancelAuto();
        if(details!=null){details.Activate();return;}
        var win=CreateReport();details=win;win.Owner=MainWindow;
        win.Closed+=(s,e)=>{details=null;refreshId++;};
        var date=(ComboBox)win.FindName("Date");
        date.SelectionChanged+=(s,e)=>ReadDay(win);
        ((Button)win.FindName("Update")).Click+=(s,e)=>ReadDay(win);
        if(lastFigures!=null && lastDate==(string)date.SelectedItem)DrawReport(win,lastFigures);
        win.Show();
        ReadDay(win);
    }
    async void ReadDay(Window win){
        int id=++refreshId;
        var date=(string)((ComboBox)win.FindName("Date")).SelectedItem;
        if(String.IsNullOrEmpty(date))return;
        var tip=(TextBlock)win.FindName("SourceNote");
        tip.Text="正在读取本地日志…";
        try{
            var jobs=plan.Jobs.Select(j=>j.Copy()).ToList();
            var output=await Task.Run(()=>ReadReports(jobs,date));
            if(id!=refreshId || details!=win)return;
            DrawReport(win,output);
            if(date==DailyBook.Key(DateTime.Now)){lastFigures=output;lastDate=date;DrawBrief(output);}
            tip.Text="仅用于展示，不影响执行与每日去重。将鼠标停在游戏标题上可查看来源。";
        }catch{tip.Text="读取暂未完成，请稍后刷新。";}
    }
}
