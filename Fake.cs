using System;
using System.IO;
using System.Threading;
public class Fake
{
    public static int Main(string[] args)
    {
        if(args.Length==0)return 0;
        if(args[0]=="fail")return 7;
        if(args[0]=="delay"){Thread.Sleep(1800);return 0;}
        if(args[0]=="hold") {Thread.Sleep(23000);return 0;}
        if(args[0]=="gate") {
            for(int i=0;i<250 && !File.Exists(args[1]);i++)Thread.Sleep(100);
            return File.Exists(args[1])?0:11;
        }
        if(args[0]=="restart") {
            System.Diagnostics.Process.Start(System.Reflection.Assembly.GetExecutingAssembly().Location,"delayedlog");
            return 0;
        }
        if(args[0]=="delayedlog") {
            Thread.Sleep(2700);
            File.AppendAllText("controlled.log","模拟完成\n");
            return 0;
        }
        if(args[0]=="log") {
            Thread.Sleep(150);
            File.AppendAllText("controlled.log","模拟完成\n");
            Thread.Sleep(100);
        }
        return 0;
    }
}
