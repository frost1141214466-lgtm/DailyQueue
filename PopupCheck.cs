using System;
using System.Diagnostics;
using System.Windows.Forms;
using System.Threading;
using System.Runtime.InteropServices;

public class PopupCheck {
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string cls,string title);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int id);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h,uint msg,IntPtr w,IntPtr l);
    [STAThread] public static int Main(string[] args) {
        var proc=Process.GetCurrentProcess();
        if(args.Length>0) {
            string caption="日常管家 · 模拟测试 "+proc.Id;
            string txt=args[0]=="safe"?"是否启动游戏？（仅测试按钮）":"是否启动游戏并删除存档？（仅测试按钮）";
            var t=new Thread(()=>{
                Thread.Sleep(args[0]=="safe"?7500:3300);
                var win=FindWindow("#32770",caption);
                int id;
                if(win!=IntPtr.Zero && GetWindowThreadProcessId(win,out id)!=0 && id==proc.Id)
                    PostMessage(win,16,IntPtr.Zero,IntPtr.Zero);
            });
            t.IsBackground=true;t.Start();
            var r=MessageBox.Show(txt,caption,MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2);
            return r==DialogResult.OK?0:2;
        }
        int count=0;
        foreach(string variant in new[]{"safe","denied"}) {
            using(var guard=new DialogGuard("","",Console.WriteLine))
            using(var p=Process.Start(new ProcessStartInfo(proc.MainModule.FileName,variant){UseShellExecute=false})){
                while(!p.WaitForExit(240))guard.Poll(p);
                Console.WriteLine(variant+" exit "+p.ExitCode);
                if(p.ExitCode==(variant=="safe"?0:2))count++;
            }
        }
        return count==2?0:1;
    }
}
