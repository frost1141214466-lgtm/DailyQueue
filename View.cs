using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

public partial class Desktop {
    public const string PlayerPath=@"C:\Games\MuMu Player 12\nx_main\MuMuManager.exe";
    int page;
    internal Window floating;
    DateTime floatUntil;
    bool floatReady,floatFailed;
    string latest="";
    readonly string[] names={"NavAll","NavPhone","NavPC","NavSettings","Check","OpenHistory","Elevate"};
    readonly string[] titles={"任务队列","模拟器模块","程序模块","运行设置","检查配置","历史记录","管理员模式"};
    IEnumerable<Job> VisibleJobs(){return plan.Jobs.Where(j=>page==0 || page==1 && j.Mobile || page==2 && !j.Mobile);}
    void SetupView(){
        string[] glyphs={"\uE8FD","\uE975","\uE7F4","\uE713","\uE9D9","\uE81C","\uEA18"};
        for(int i=0;i<names.Length;i++) {
            var b=B(names[i]);
            var panel=new StackPanel{Orientation=Orientation.Horizontal,Width=102};
            panel.Children.Add(new TextBlock{Text=glyphs[i],FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=16,VerticalAlignment=VerticalAlignment.Center,Width=28,Margin=new Thickness(4,0,0,0)});
            panel.Children.Add(new TextBlock{Text=i==6 && Engine.Elevated?"已授权":titles[i],FontSize=13,VerticalAlignment=VerticalAlignment.Center});
            b.Content=panel;
            int pos=i;
            if(i<=3)b.Click+=(s,e)=>Navigate(pos);
        }
        B("Elevate").IsEnabled=!Engine.Elevated;
        B("Elevate").Click+=(s,e)=>Reopen(null);
        C("GroupConsent").IsChecked=plan.GroupConsent;
        C("GroupConsent").Click+=(s,e)=>{plan.GroupConsent=C("GroupConsent").IsChecked==true;PlanLabel();Save();};
        C("FloatEnabled").IsChecked=plan.FloatEnabled;
        C("FloatEnabled").Click+=(s,e)=>{plan.FloatEnabled=C("FloatEnabled").IsChecked==true;Save();ShowFloat();};
        Get<ComboBox>("LogFilter").SelectionChanged+=(s,e)=>FilterLines();
        MainWindow.Activated+=(s,e)=>HideFloat();
        MainWindow.Deactivated+=(s,e)=>MainWindow.Dispatcher.BeginInvoke(new Action(ShowFloat),DispatcherPriority.Background);
        MainWindow.StateChanged+=(s,e)=>ShowFloat();
        Navigate(0);PlanLabel();
    }
    void Reopen(List<Job> toReview,bool single=false) {
        if(active!=null || Engine.Elevated || !Save())return;
        string args="--reopen";
        if(single)args+=" --single";
        if(launchAt.HasValue && toReview==null)args+=" --resume";
        if(toReview!=null)args+=" --review="+String.Join(",",toReview.Select(j=>plan.Jobs.IndexOf(j).ToString()));
        try {
            var info=new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location,args){
                WorkingDirectory=Store.Dir,Verb="runas",UseShellExecute=true};
            dialog=true;
            using(var next=Process.Start(info))if(next!=null)MainWindow.Close();
        }catch(System.ComponentModel.Win32Exception){Log("管理员模式未开启。可在运行设置中取消集中授权，改为逐项申请。");}
        finally{dialog=false;}
    }
    void ReviewOnOpen(){
        if(!Engine.Elevated)return;
        var arg=Environment.GetCommandLineArgs().FirstOrDefault(x=>x.StartsWith("--review=",StringComparison.Ordinal));
        if(arg==null)return;
        var jobs=plan.Review(arg.Substring(9));
        if(jobs.Count==0)return;
        EventHandler seen=null;
        seen=(s,e)=>{
            MainWindow.ContentRendered-=seen;
            MainWindow.Dispatcher.BeginInvoke(new Action(()=>{
                if(jobs.Count==1 && Environment.GetCommandLineArgs().Contains("--single"))RunSingle(jobs[0]);
                else Run(jobs,false);
            }));
        };
        MainWindow.ContentRendered+=seen;
    }
    void Navigate(int index) {
        if(index==3)CancelAuto();
        page=index;
        for(int i=0;i<4;i++){
            var b=B(names[i]);b.Background=ColorOf(i==index?"#DCEAFF":"Transparent");
            b.Foreground=ColorOf(i==index?"#155CC3":"#3F536E");
            b.FontWeight=i==index?FontWeights.SemiBold:FontWeights.Normal;
        }
        T("Headline").Text=titles[index];
        bool config=index==3;
        Get<DockPanel>("QueuePanel").Visibility=config?Visibility.Collapsed:Visibility.Visible;
        Get<ScrollViewer>("Preferences").Visibility=config?Visibility.Visible:Visibility.Collapsed;
        B("Add").Visibility=config?Visibility.Collapsed:Visibility.Visible;
        B("Start").Visibility=config?Visibility.Collapsed:Visibility.Visible;
        Get<StackPanel>("PhoneSection").Visibility=index==2?Visibility.Collapsed:Visibility.Visible;
        Get<StackPanel>("PCSection").Visibility=index==1?Visibility.Collapsed:Visibility.Visible;
        Get<StackPanel>("PCSection").Margin=new Thickness(0,index==2?4:18,0,0);
        T("Parallel").Text=index==0?"模块间并行 · 模块内依次执行":"当前页仅运行本模块";
        Count();
    }
    void PlanLabel(){
        T("PlanHint").Text=active!=null?"正在执行":plan.Daily?"每天 "+plan.At:Engine.Elevated?"管理员模式":plan.GroupConsent?"预设集中授权":"手动执行";
    }
    readonly Dictionary<string,BitmapSource> icons=new Dictionary<string,BitmapSource>();
    FrameworkElement Icon(Job j) {
        try {
            string path=j.Exe;
            if(j.Kind=="March7th" && File.Exists(Path.Combine(j.Folder,"March7th Launcher.exe")))path=Path.Combine(j.Folder,"March7th Launcher.exe");
            BitmapSource img;
            if(!icons.TryGetValue(path,out img)){
                if(!File.Exists(path))throw new FileNotFoundException();
                using(var icon=System.Drawing.Icon.ExtractAssociatedIcon(path)){
                    if(icon==null)throw new FileNotFoundException();
                    img=Imaging.CreateBitmapSourceFromHIcon(icon.Handle,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
                    img.Freeze();icons[path]=img;
                }
            }
            var picture=new Image{Source=img,Width=31,Height=31,HorizontalAlignment=HorizontalAlignment.Left};
            RenderOptions.SetBitmapScalingMode(picture,BitmapScalingMode.HighQuality);return picture;
        }catch{
            return new TextBlock{FontFamily=new FontFamily("Segoe MDL2 Assets"),Text="\uECAA",FontSize=23,Foreground=ColorOf("#5984BF"),VerticalAlignment=VerticalAlignment.Center};
        }
    }
    void Rows(){
        checks.Clear();badges.Clear();
        C("All").IsEnabled=active==null && plan.Jobs.Count>0;
        foreach(bool mobile in new[]{true,false}) {
            var list=Get<StackPanel>(mobile?"PhoneRows":"PCRows");list.Children.Clear();
            var lane=plan.Jobs.Where(j=>j.Mobile==mobile).ToList();
            if(lane.Count==0)list.Children.Add(new TextBlock{Text="暂无任务，点右上角添加。",Margin=new Thickness(14),Foreground=ColorOf("#69809B")});
            int i=0;
            foreach(Job j in lane) {
                var grid=new Grid{Height=64,Margin=new Thickness(13,0,7,0)};
                foreach(double w in new double[]{30,43,0,79,131})grid.ColumnDefinitions.Add(new ColumnDefinition{Width=w==0?new GridLength(1,GridUnitType.Star):new GridLength(w)});
                Action<UIElement,int> add=(element,idx)=>{Grid.SetColumn(element,idx);grid.Children.Add(element);};
                var check=new CheckBox{Style=(Style)MainWindow.Resources["tick"],IsChecked=j.Enabled,IsEnabled=active==null,ToolTip="选择  "+j.Title};
                check.Click+=(s,e)=>{j.Enabled=check.IsChecked==true;SetStatus(j,Ready(j));Count();Save();};
                add(check,0);checks[j]=check;add(Icon(j),1);
                var label=new StackPanel{VerticalAlignment=VerticalAlignment.Center,ToolTip=j.Title+"\n"+j.Exe,Margin=new Thickness(0,0,7,0)};
                label.Children.Add(Label(j.Title,"#1B2C45",14,true));
                string detail=j.Kind=="ZZZ"?"ZZZ OneDragon":j.Kind=="March7th"?"March7th Assistant":j.Kind;
                if(j.Kind=="MaaEnd" || j.Kind=="M9A"){
                    var m=System.Text.RegularExpressions.Regex.Match(j.Args??"","-i\\s+\"([^\"]+)\"");
                    if(m.Success)detail+="  ·  "+m.Groups[1].Value;
                }
                var sub=Label(detail,"#687F9D",11.5,false);sub.Margin=new Thickness(0,3,0,0);label.Children.Add(sub);
                add(label,2);
                var badge=new Border{CornerRadius=new CornerRadius(5),Padding=new Thickness(7,4,7,4),VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Left};
                badges[j]=badge;add(badge,3);
                SetStatus(j,last.ContainsKey(j)?last[j]:Ready(j));
                var bar=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Right};
                Action<string,string,Action,bool> icon=(glyph,tip,act,enable)=>{
                    var b=ActionButton(glyph,tip,act,enable);b.Width=31;b.Height=33;b.Padding=new Thickness(0);
                    b.FontFamily=new FontFamily("Segoe MDL2 Assets");b.FontSize=14;
                    b.Foreground=ColorOf(tip=="单独运行"?"#2369D4":"#526D8F");bar.Children.Add(b);
                };
                icon("\uE70E","上移",()=>Move(j,-1),i>0);
                icon("\uE70D","下移",()=>Move(j,1),i<lane.Count-1);
                icon("\uE713","任务设置",()=>Edit(j),true);
                icon(FinishedToday(j)?"\uE72C":"\uE768",FinishedToday(j)?"今日已完成，单独重跑":"单独运行",()=>RunSingle(j),true);
                add(bar,4);
                list.Children.Add(new Border{Child=grid,BorderBrush=ColorOf("#E8EEF6"),BorderThickness=new Thickness(0,i==0?0:1,0,0)});
                i++;
            }
        }
        Count();
    }
    void FilterLines(){
        int choice=Get<ComboBox>("LogFilter").SelectedIndex;
        foreach(FrameworkElement row in Get<StackPanel>("History").Children)
            row.Visibility=choice<=0 || (int)row.Tag==choice?Visibility.Visible:Visibility.Collapsed;
        Get<ScrollViewer>("HistoryScroll").ScrollToEnd();
    }
    void Log(string message,int lane=0){
        AddLine(message,lane,true);
    }
    internal void AddLine(string message,int lane,bool save) {
        DateTime now=DateTime.Now;
        string when=now.ToString("HH:mm:ss");
        string group=lane==1?"模拟器":lane==2?"程序":"管家";
        var panel=Get<StackPanel>("History");
        var scroll=Get<ScrollViewer>("HistoryScroll");
        bool sticky=scroll.ScrollableHeight-scroll.VerticalOffset<12;
        int choice=Get<ComboBox>("LogFilter").SelectedIndex;
        var item=new StackPanel {Tag=lane,Margin=new Thickness(0,1,0,13),Visibility=choice==0 || choice==lane?Visibility.Visible:Visibility.Collapsed};
        var top=new StackPanel{Orientation=Orientation.Horizontal};
        var warn=new[]{"错误","失败","超时","未退出","异常","停止","未找到","无法","未完成","已在运行"}.Any(x=>message.Contains(x));
        string ink=warn?"#BC4D30":lane==1?"#156AA7":lane==2?"#7950AB":"#61778D";
        top.Children.Add(new System.Windows.Shapes.Ellipse{Width=7,Height=7,Fill=ColorOf(ink),Margin=new Thickness(1,0,7,0)});
        top.Children.Add(Label(group,ink,11.5,true));
        var time=Label(when,"#647D9B",12,false);time.FontFamily=new FontFamily("Consolas");time.Margin=new Thickness(9,0,0,0);
        top.Children.Add(time);
        item.Children.Add(top);
        item.Children.Add(new TextBlock{Text=message,TextWrapping=TextWrapping.Wrap,LineHeight=19,FontSize=12.5,Foreground=ColorOf(warn?"#A84229":"#2E445F"),Margin=new Thickness(15,3,2,0)});
        panel.Children.Add(item);
        if(panel.Children.Count>320)panel.Children.RemoveAt(0);
        if(sticky)scroll.ScrollToEnd();
        latest=when+"  "+message;
        if(!save)return;
        try {
            if(File.Exists(Store.History) && new FileInfo(Store.History).Length>2000000) {
                string old=Store.History+".old";
                if(File.Exists(old))File.Replace(Store.History,old,null);
                else File.Move(Store.History,old);
            }
            File.AppendAllText(Store.History,now.ToString("yyyy-MM-dd HH:mm:ss")+"  ["+group+"]  "+message+Environment.NewLine,Encoding.UTF8);
        } catch(IOException){}catch(UnauthorizedAccessException){}
    }
    internal void PrepareFloat() {
        floating=Load("Float.xaml");
        var area=SystemParameters.WorkArea;
        floating.Left=Math.Max(area.Left,area.Right-floating.Width-10);
        floating.Top=area.Top+10;
        floatReady=false;
        floating.Closed+=(s,e)=>{floating=null;floatReady=false;};
    }
    internal void FillFloat(int n,int total) {
        ((TextBlock)floating.FindName("Phone")).Text=T("StatePhone").Text;
        ((TextBlock)floating.FindName("PC")).Text=T("StatePC").Text;
        ((TextBlock)floating.FindName("Clock")).Text=T("Elapsed").Text;
        ((TextBlock)floating.FindName("Last")).Text=latest;
        ((TextBlock)floating.FindName("Count")).Text="日常管家    "+n+" / "+total;
        var bar=(Border)floating.FindName("Bar");
        bar.Width=(floating.Width-20)*Math.Min(1.0,Math.Max(0,n)/(double)Math.Max(1,total));
    }
    void DisableFloat() {
        if(floatFailed)return;
        floatFailed=true;
        try {if(floating!=null)floating.Hide();} catch{}
        try {if(floating!=null)floating.Close();} catch{}
        try {Log("无法验证悬浮窗穿透状态，本次已停用悬浮窗，任务继续执行。");} catch{}
    }
    void HideFloat() {
        try {if(floating!=null && floating.IsVisible)floating.Hide();}
        catch {DisableFloat();}
    }
    void ShowFloat() {
        if(floatFailed)return;
        try {
            bool show=plan.FloatEnabled && queue!=null && (active!=null || DateTime.Now<floatUntil)
                && !(plan.HideDuringPC && active!=null && !pcFinished)
                && !dialog && (!MainWindow.IsActive || MainWindow.WindowState==WindowState.Minimized)
                && (MainWindow.IsVisible || MainWindow.WindowState==WindowState.Minimized);
            if(!show){HideFloat();return;}
            if(floating==null)PrepareFloat();
            if(!floatReady)floatReady=PassiveOverlay.Attach(floating);
            if(!floatReady || !PassiveOverlay.Verified(floating)){DisableFloat();return;}
            FillFloat(queue.Count(Done),queue.Count);
            if(!floating.IsVisible)floating.Show();
            if(!PassiveOverlay.Verified(floating))DisableFloat();
        } catch {DisableFloat();}
    }
}
