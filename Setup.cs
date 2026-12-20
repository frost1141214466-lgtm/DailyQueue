using System;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using System.Drawing;

[assembly:AssemblyTitle("日常管家安装程序")]
[assembly:AssemblyVersion("2.2.0.0")]
class Setup {
    static string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","DailyQueue");
    static string Target=Path.Combine(Folder,"DailyQueue.exe");
    static string Shortcut=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),"日常管家 2.2.lnk");
    static void Install(string dir) {
        Directory.CreateDirectory(dir);
        var target=Path.Combine(dir,"DailyQueue.exe");
        var temp=Path.Combine(dir,Guid.NewGuid().ToString("N")+".tmp");
        try {
            using(var src=Assembly.GetExecutingAssembly().GetManifestResourceStream("DailyQueue.exe"))
            using(var dest=new FileStream(temp,FileMode.CreateNew,FileAccess.Write))src.CopyTo(dest);
            if(AssemblyName.GetAssemblyName(temp).Name!="DailyQueue")throw new InvalidDataException();
            if(File.Exists(target)){
                if(AssemblyName.GetAssemblyName(target).Name!="DailyQueue")throw new IOException("安装位置已有同名文件。");
                File.Replace(temp,target,null);
            }else File.Move(temp,target);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    static void Link() {
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        dynamic link=shell.CreateShortcut(Shortcut);
        if(File.Exists(Shortcut) && !String.Equals((string)link.TargetPath,Target,StringComparison.OrdinalIgnoreCase))
            throw new IOException("桌面已有同名快捷方式，已保留原文件。");
        link.TargetPath=Target;link.Arguments="";link.WorkingDirectory=Folder;link.IconLocation=Target+",0";link.Save();
    }
    [STAThread] static void Main(){
        Application.EnableVisualStyles();
        var f=new Form{Text="日常管家  ·  安装",Font=new Font("Microsoft YaHei UI",10),BackColor=Color.White,ClientSize=new Size(520,304),StartPosition=FormStartPosition.CenterScreen,FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath)};
        var title=new Label{Text="日常管家  2.2",Font=new Font("Microsoft YaHei UI",19,FontStyle.Bold),ForeColor=Color.FromArgb(32,78,161),Left=26,Top=22,Width=465,Height=44};
        var info=new Label{Text="为当前用户安装，更新时保留配置与历史记录。\n请先退出正在运行的日常管家。",Left=28,Top=79,Width=465,Height=52};
        var dest=new TextBox{Text=Folder,ReadOnly=true,Left=30,Top=141,Width=460};
        var shortcut=new CheckBox{Text="创建桌面快捷方式",Checked=true,Left=30,Top=183,Width=430,Height=32};
        var install=new Button{Text=File.Exists(Target)?"更新安装":"安装",Left=361,Top=238,Width=129,Height=40,FlatStyle=FlatStyle.Flat,BackColor=Color.FromArgb(34,94,200),ForeColor=Color.White};
        var cancel=new Button{Text="取消",Left=252,Top=238,Width=98,Height=40};
        cancel.Click+=(s,e)=>f.Close();
        install.Click+=(s,e)=>{
            if(install.Text=="完成"){f.Close();return;}
            try{
                Install(Folder);
                title.Text="安装完成";info.Text="打开 DailyQueue.exe，先配置助手和游戏路径。\n本安装包不包含游戏或第三方助手。";
                install.Text="完成";cancel.Visible=false;shortcut.Visible=false;
                if(shortcut.Checked)try{Link();}catch(Exception ex){MessageBox.Show(f,ex.Message,"已安装，但快捷方式未创建");}
            }catch(Exception ex){MessageBox.Show(f,ex.Message,"安装失败");}
        };
        f.Controls.AddRange(new Control[]{title,info,dest,shortcut,install,cancel});f.CancelButton=cancel;
        Application.Run(f);
    }
}
