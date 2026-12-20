using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;

public sealed class Batch {
    public readonly Engine Phone=new Engine(), PC=new Engine();
    public Action<Job,string> Status;
    public Action<bool,string> Write;
    public Action<bool,bool> Finished;
    public bool Pause { get{return Phone.Pause;} set{Phone.Pause=PC.Pause=value;} }
    public bool Stop { get{return Phone.Stop;} set{Phone.Stop=PC.Stop=value;} }
    public int Completed {get{return Phone.Completed+PC.Completed;}}
    public int Failed {get{return Phone.Failed+PC.Failed;}}
    public bool Blocked {get{return Phone.Blocked || PC.Blocked;}}
    public static bool Conflict(List<Job> jobs) {
        return jobs.Where(j=>j.Mobile).Any(a=>jobs.Where(j=>!j.Mobile).Any(b=>
            String.Equals(a.Exe,b.Exe,StringComparison.OrdinalIgnoreCase) ||
            String.Equals(a.Exe,b.Game,StringComparison.OrdinalIgnoreCase) ||
            String.Equals(a.Game,b.Exe,StringComparison.OrdinalIgnoreCase)));
    }
    Task Lane(Engine engine,bool mobile,List<Job> jobs,bool shutdown) {
        var subset=jobs.Where(j=>j.Mobile==mobile).ToList();
        if(subset.Count==0)return Task.FromResult(0);
        engine.Status=Status;
        engine.Write=text=>Write(mobile,text);
        return Task.Run(()=>{
            try {engine.Run(subset,shutdown && mobile);}
            catch(Exception ex){engine.Blocked=true;engine.Write("模块中断  "+ex.Message);}
            finally {
                engine.Write(engine.Blocked?"本模块已停止，等待处理":engine.Stop?"本模块已停止":"本模块已结束  "+engine.Completed+" / "+subset.Count);
                if(Finished!=null)Finished(mobile,engine.Blocked);
            }
        });
    }
    public Task Run(List<Job> jobs,bool shutdown) {
        if(Conflict(jobs))throw new InvalidOperationException("两个模块指向同一个程序，请调整任务路径");
        return Task.WhenAll(Lane(Phone,true,jobs,shutdown),Lane(PC,false,jobs,false));
    }
}
