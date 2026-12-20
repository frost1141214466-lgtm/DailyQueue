using System;
using System.IO;
public class FakePlayer
{
    public static int Main(string[] args) {
        string text=String.Join(" ",args);
        File.AppendAllText("commands.txt",text+"\n");
        var states=File.ReadAllLines("state.txt");
        if(text=="info -v 0") {
            string live=states[0]=="1"?"true":"false";
            Console.WriteLine("{\"error_code\":0,\"is_process_started\":"+live+",\"is_android_started\":"+live+"}");
            return 0;
        }
        if(text=="control -v 0 launch")states[0]="1";
        else if(text=="control -v 0 shutdown"){states[0]="0";states[1]="-";}
        else if(text.StartsWith("control -v 0 app info -pkg ")) {
            Console.WriteLine(states[1]==args[args.Length-1]?"{\"state\":\"running\"}":"{\"state\":\"stopped\"}");
            return 0;
        }
        else if(text.StartsWith("control -v 0 app launch -pkg ")) {
            if(states[0]!="1" || states[1]!="-")return 12;
            states[1]=args[args.Length-1];
        } else if(text.StartsWith("control -v 0 app close -pkg ")) {
            if(states[1]!=args[args.Length-1])return 13;
            states[1]="-";
        } else return 9;
        File.WriteAllLines("state.txt",states);
        Console.WriteLine("{\"error_code\":0}");return 0;
    }
}
