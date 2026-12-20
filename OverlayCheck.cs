using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Threading;
using System.Reflection;

class OverlayCheck {
    [StructLayout(LayoutKind.Sequential)] struct Coord{public int X,Y;}
    [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(Coord p);
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [STAThread]static int Main(){
        var app=new Application();
        var host=new Window{Width=300,Height=115,Top=56,Left=50,Topmost=true,ShowActivated=false,
            ShowInTaskbar=false,ResizeMode=ResizeMode.NoResize,WindowStyle=WindowStyle.None,Background=Brushes.DarkSlateGray,
            Content=new TextBlock{Text="日常管家 · 只读悬浮窗测试",Margin=new Thickness(12),Foreground=Brushes.White}};
        Window view;
        using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("Float.xaml"))view=(Window)XamlReader.Load(s);
        view.Left=59;view.Top=64;
        host.Show();
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(350)};
        int step=0,result=1;
        IntPtr previous=IntPtr.Zero,hwnd=new WindowInteropHelper(host).Handle;
        var a=host.PointToScreen(new Point(95,36));var b=host.PointToScreen(new Point(175,65));
        var points=new[]{new Coord{X=(int)a.X,Y=(int)a.Y},new Coord{X=(int)b.X,Y=(int)b.Y}};
        timer.Tick+=(o,e)=>{
            try{
                if(step++==0){
                    foreach(var pt in points)if(WindowFromPoint(pt)!=hwnd)throw new Exception("test target invisible");
                    previous=GetForegroundWindow();
                    if(!PassiveOverlay.Attach(view))throw new Exception("styles not set");
                    view.Show();return;
                }
                if(!PassiveOverlay.Verified(view))throw new Exception("styles lost");
                if(GetForegroundWindow()!=previous)throw new Exception("lost foreground");
                foreach(var pt in points)if(WindowFromPoint(pt)!=hwnd)throw new Exception("does not pass through");
                if(step==2) {view.Hide();view.Show();return;}
                Console.WriteLine("PASS  no activation, underlying window receives hit tests, styles survive hide/show");
                result=0;
            }catch(Exception ex){Console.WriteLine(ex.Message);}
            timer.Stop();view.Close();host.Close();
        };
        timer.Start();app.Run();return result;
    }
}
