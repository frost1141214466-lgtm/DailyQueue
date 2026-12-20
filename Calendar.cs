using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Globalization;
using System.Windows.Threading;

public partial class Desktop {
    internal DailyBook book;
    string observedDay;
    bool pcFinished=true;
    DateTime? launchAt;
    string cause;
    static bool FileHasNotice(string path) {
        if(String.IsNullOrWhiteSpace(path))return false;
        try{
            using(var handle=ReadStream(path+":Zone.Identifier",0x80000000,7,IntPtr.Zero,3,0,IntPtr.Zero)){
                if(handle.IsInvalid)return false;
                using(var fs=new FileStream(handle,FileAccess.Read))
                using(var sr=new StreamReader(fs)){
                    for(int i=0;i<16 && !sr.EndOfStream;i++){
                        var line=sr.ReadLine().Trim();
                        if(line=="ZoneId=3" || line=="ZoneId=4")return true;
                    }
                }
            }
        }catch{}
        return false;
    }
    [DllImport("kernel32.dll",EntryPoint="CreateFileW",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle ReadStream(string name,uint access,uint share,IntPtr security,uint create,uint flags,IntPtr template);
    void PrepareDay() {
        observedDay=DailyBook.Key(DateTime.Now);
        book=new DailyBook(plan,Store.Dir);
        C("RetryPlayer").IsChecked=plan.RetryPlayer;
        C("RetryPlayer").Click+=(s,e)=>{plan.RetryPlayer=C("RetryPlayer").IsChecked==true;Save();};
        C("StartOnOpen").IsChecked=plan.StartOnOpen;
        C("StartOnOpen").Click+=(s,e)=>{
            plan.StartOnOpen=C("StartOnOpen").IsChecked==true;
            if(!plan.StartOnOpen)CancelAuto();
            Save();
            Log(plan.StartOnOpen?"下次打开管家，8 秒后执行今日未完成的勾选项":"已取消打开管家时自动执行");
        };
        C("HideDuringPC").IsChecked=plan.HideDuringPC;
        C("HideDuringPC").Click+=(s,e)=>{plan.HideDuringPC=C("HideDuringPC").IsChecked==true;Save();ShowFloat();};
        B("DayLog").Click+=(s,e)=>ShowDaily();
        B("ShowDay").Click+=(s,e)=>ShowDaily();
    }
    DateTime? retryAt;
    void SaveBook() {
        bool retry=retryAt.HasValue;
        if(retry)book.Problem="";
        try {
            book.Save();
            retryAt=null;
            if(retry){Count();Log("每日记录已重新保存");}
        } catch(Exception ex){
            book.Problem="无法保存每日记录，暂缓启动，稍后重试  "+ex.Message;
            retryAt=DateTime.Now.AddSeconds(15);
            if(!retry)Log(book.Problem);
            Count();
        }
    }
    void RetryBook(){if(retryAt.HasValue && DateTime.Now>=retryAt.Value)SaveBook();}
    void CheckDay() {
        string day=DailyBook.Key(DateTime.Now);
        if(day==observedDay)return;
        observedDay=day;RefreshReports(true);
        if(active==null){last.Clear();Rows();}
        Count();
        Log("已进入新的一天，重新按今日记录筛选");
    }
    int PendingCount() {
        var selected=VisibleJobs().Where(j=>j.Enabled).ToList();
        int n=book.Pending(selected,DateTime.Now).Count;
        T("DayHint").Text=book.Problem!=""?"记录异常，暂缓执行":
            "今日已完成 "+(selected.Count-n)+" 项    ·    待执行 "+n+" 项";
        return n;
    }
    bool FinishedToday(Job job) {return book.Success(job,DateTime.Now)!=null;}
    string Ready(Job j) {return FinishedToday(j)?"今日完成":j.Enabled?"待执行":"未选择";}
    void OnStatus(Job job,string value){
        if(book.Mark(job,value,cause,DateTime.Now)) {
            SaveBook();
            Count();
            if(value=="检查中" && book.Problem!="")throw new IOException(book.Problem);
        }
        SetStatus(job,value);
    }
    void CheckStartup(){
        if(book.Problem!=""){Log(book.Problem);return;}
        SaveBook();
        if(book.Problem!="")return;
        var jobs=plan.Jobs.Where(j=>j.Enabled).ToList();
        var pending=book.Pending(jobs,DateTime.Now);
        Log("今日已完成 "+(jobs.Count-pending.Count)+" 项，待执行 "+pending.Count+" 项。");
        foreach(var j in jobs) {
            if(FileHasNotice(j.Exe))Log(j.Title+" 的助手带有网络下载标记。Windows 可能要求你确认启动。");
            int mode=j.EndfieldPlan();
            if(mode==2)Log(j.Title+" 的当前方案未勾选启动游戏。需要执行时由管家先启动。");
            if(mode==3)Log(j.Title+" 当前没有勾选可执行的日常任务。");
        }
        if(Environment.GetCommandLineArgs().Contains("--reopen") && !Environment.GetCommandLineArgs().Contains("--resume"))return;
        if(plan.StartOnOpen && pending.Count>0){
            launchAt=DateTime.Now.AddSeconds(8);
            B("Stop").Content="取消启动";B("Stop").IsEnabled=true;
            Log("8 秒后将自动开始，可点击“取消启动”。");
        }
    }
    void CancelAuto(){
        if(!launchAt.HasValue)return;
        launchAt=null;B("Stop").Content="停止";B("Stop").IsEnabled=false;
        T("ProgressText").Text="等待执行";
    }
    void CheckAuto() {
        if(!launchAt.HasValue)return;
        int left=(int)Math.Ceiling((launchAt.Value-DateTime.Now).TotalSeconds);
        if(left>0) {T("ProgressText").Text=left+" 秒后自动开始";return;}
        if(dialog || active!=null || !MainWindow.IsEnabled)return;
        CancelAuto();
        Run(plan.Jobs.Where(j=>j.Enabled).ToList(),false,false,"打开管家");
    }
    void RunSingle(Job j){
        CancelAuto();
        if(FinishedToday(j)) {
            if(!Engine.Elevated && plan.GroupFor(new List<Job>{j})){Reopen(new List<Job>{j},true);return;}
            if(!Confirm("“"+j.Title+"”今天已经完成。确定要单独再运行一次吗？\n\n这可能重复消耗游戏资源。"))return;
            Run(new List<Job>{j},false,true,"手动重跑");
        }else Run(new List<Job>{j},false,false,"手动单项");
    }
    void ShowDaily(){
        CancelAuto();
        var win=DailyWindow();
        win.Owner=MainWindow;
        dialog=true;
        try{win.ShowDialog();}finally{dialog=false;}
    }
    internal Window DailyWindow(){
        var win=Load("Calendar.xaml");
        win.Height=Math.Min(win.Height,SystemParameters.WorkArea.Height-16);
        var days=(ComboBox)win.FindName("Days");
        var list=(StackPanel)win.FindName("Records");
        var summary=(TextBlock)win.FindName("Summary");
        string today=DailyBook.Key(DateTime.Now);
        var options=book.Records.Select(r=>r.Day).Concat(new[]{today}).Distinct().OrderByDescending(x=>x).ToList();
        days.ItemsSource=options;
        Action rebuild=()=>{
            string day=days.SelectedItem as string;
            list.Children.Clear();
            var all=book.Records.Where(x=>x.Day==day).ToList();
            var completed=all.Where(r=>r.Completed).Select(r=>r.Id).Distinct().Count();
            var pending=day==today?plan.Jobs.Where(j=>all.All(x=>x.Id!=j.Id)).ToList():new List<Job>();
            summary.Text="已完成 "+completed+" 个任务    ·    共 "+all.Count+" 次记录";
            Action<string,string,string,string,string,bool> row=(name,module,start,end,result,ok)=>{
                var item=new Grid{Height=49,Margin=new Thickness(14,0,14,0)};
                foreach(double w in new double[]{0,72,85,85,130})item.ColumnDefinitions.Add(new ColumnDefinition{Width=w==0?new GridLength(1,GridUnitType.Star):new GridLength(w)});
                int n=0;
                foreach(string field in new[]{name,module,start,end,result}){
                    var label=Label(String.IsNullOrWhiteSpace(field)?"—":field,n==4?ok?"#06715C":"#86612D":"#344A64",12.5,n==0 || n==4);
                    label.ToolTip=field;Grid.SetColumn(label,n++);item.Children.Add(label);
                }
                list.Children.Add(new Border{Child=item,BorderBrush=ColorOf("#E7EDF5"),BorderThickness=new Thickness(0,0,0,1)});
            };
            foreach(var record in all.AsEnumerable().Reverse())row(record.Title,record.Mobile?"模拟器":"程序",record.Start,record.End,record.Result,record.Completed);
            foreach(var j in pending)row(j.Title,j.Mobile?"模拟器":"程序","","",j.Enabled?"待执行":"未选择",false);
        };
        days.SelectionChanged+=(s,e)=>rebuild();
        days.SelectedItem=today;
        ((Button)win.FindName("Refresh")).Click+=(s,e)=>rebuild();
        return win;
    }
}
