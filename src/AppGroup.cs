using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

// GUI-only. Never expand the job, AI permissions, launch list or saved browser profiles.
internal sealed class AppGroup {
    readonly LaunchTree tree;
    readonly string[] names;
    readonly long created;
    readonly int session;
    readonly Stopwatch age=Stopwatch.StartNew();
    readonly object gate=new object();
    readonly List<LaunchTree.Candidate> extras=new List<LaunchTree.Candidate>();
    readonly HashSet<string> dismissed=new HashSet<string>();
    readonly HashSet<string> observed=new HashSet<string>();
    volatile bool sampling,finished;
    internal sealed class View {
        internal string Status="",Details="";
        internal LaunchTree.Candidate Candidate;
        internal int Count,Hits;
    }
    internal volatile View Current=new View();
    internal static string[] GameNames(string label,string file){
        string key=((label??"")+" "+Path.GetFileNameWithoutExtension(file)).ToLowerInvariant().Replace(" ","");
        bool maple=key.Contains("maplestory") || key.Contains("冒险岛") || key.Contains("楓之谷");
        bool gta=key.Contains("gta") || key.Contains("grandtheftauto") || key.Contains("侠盗猎车");
        string launcher=Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
        if(!maple && !gta){
            maple=launcher=="steam" || launcher=="nexonlauncher";
            gta=launcher=="steam" || launcher=="epicgameslauncher" || launcher=="playgtav" || launcher=="rockstarlauncher";
        }
        return SceneTrace.Targets.Take(2).Where((t,i)=>i==0?maple:gta).SelectMany(t=>t).Where(n=>!n.EndsWith("_BE",StringComparison.OrdinalIgnoreCase)).ToArray();
    }
    internal AppGroup(LaunchTree job,BasketApp app){
        tree=job;created=DateTime.UtcNow.ToFileTimeUtc();
        using(var p=Process.GetCurrentProcess())session=p.SessionId;
        names=app.Adapter=="Generic"?GameNames(app.Name,app.Path):new string[0];
#if GROUP_TEST
        if(app.Name=="TreeFixture")names=new[]{Path.GetFileName(Path.GetDirectoryName(app.Path))};
#endif
    }
    static string Key(LaunchTree.Candidate c){return c.Pid+"-"+c.Birth;}
    LaunchTree.Candidate Identify(int id,bool external){
        try{
            using(var p=Process.GetProcessById(id)){
                if(p.SessionId!=session || p.HasExited)return null;
                long birth=p.StartTime.ToFileTimeUtc();
                string image=external?p.MainModule.FileName:p.ProcessName;
                if(external && (birth<created || !names.Contains(Path.GetFileNameWithoutExtension(image),StringComparer.OrdinalIgnoreCase)))return null;
                return new LaunchTree.Candidate{Pid=id,Birth=birth,Image=image};
            }
        }catch{return null;}
    }
    static bool ConsoleHost(LaunchTree.Candidate c){
        if(!String.Equals(c.Image,"conhost",StringComparison.OrdinalIgnoreCase))return false;
        try{
            using(var p=Process.GetProcessById(c.Pid))
                return p.StartTime.ToFileTimeUtc()==c.Birth && String.Equals(p.MainModule.FileName,
                    Path.Combine(Environment.SystemDirectory,"conhost.exe"),StringComparison.OrdinalIgnoreCase);
        }catch{return false;}
    }
    bool Same(LaunchTree.Candidate c,bool external){
        var now=Identify(c.Pid,external);
        return now!=null && c.Birth==now.Birth && String.Equals(c.Image,now.Image,StringComparison.OrdinalIgnoreCase);
    }
    internal bool Include(LaunchTree.Candidate c){
        lock(gate){
            if(c==null || age.Elapsed.TotalMinutes>=5 || Current.Candidate==null || Key(c)!=Key(Current.Candidate) || !Same(c,true) || tree.Members().Contains(c.Pid))return false;
            extras.Add(c);Refresh();return true;
        }
    }
    internal void Dismiss(LaunchTree.Candidate c){
        lock(gate){dismissed.Add(Key(c));Current=new View();}
    }
    LaunchTree.Candidate Find(HashSet<int> ids){
        if(age.Elapsed.TotalMinutes>=5)return null;
        foreach(string name in names){
            LaunchTree.Candidate found=null;
            foreach(var p in Process.GetProcessesByName(name)){
                using(p)if(found==null && !ids.Contains(p.Id)){
                    var possible=Identify(p.Id,true);
                    if(possible!=null && !dismissed.Contains(Key(possible)))found=possible;
                }
            }
            if(found!=null)return found;
        }
        return null;
    }
    internal void Refresh(){
        lock(gate){
            var ids=tree.Members();
            var group=ids.Select(id=>Identify(id,false)).Where(c=>c!=null).ToList();
            var hosts=new HashSet<int>(group.Where(ConsoleHost).Select(c=>c.Pid));
            group.RemoveAll(c=>hosts.Contains(c.Pid));
            extras.RemoveAll(c=>!Same(c,true) || ids.Contains(c.Pid));
            group.AddRange(extras);
            foreach(var e in extras)ids.Add(e.Pid);
            var candidate=Find(ids);
            var sample=new NetworkSample(group.Select(c=>c.Pid),tree.Profile);
            var live=tree.Members();
            var lines=new List<string>();
            var active=new HashSet<string>();
            int hits=0;
            foreach(var c in group){
                bool extra=extras.Contains(c);
                if((!extra && !live.Contains(c.Pid)) || !Same(c,extra))continue;
                string k=Key(c);
                active.Add(k);
                string finding=sample.Finding(c.Pid);
                bool hit=finding=="proxy_endpoint_seen";
                if(hit)observed.Add(k);
                if(observed.Contains(k))hits++;
                string state=hit?"已连代理":observed.Contains(k)?"曾连代理":!sample.TcpAvailable?"连接未知":
                    finding=="other_tcp_seen"?"有其他连接，未见代理":finding=="udp_bound"?"仅见 UDP 绑定":"暂无连接";
                string label=extra?Path.GetFileName(c.Image)+"（手动关联）":c.Image+(c.Pid==tree.Root?"（主程序）":"");
                lines.Add(label+"  #"+c.Pid+"    "+state);
            }
            observed.IntersectWith(active);
            int total=live.Count(pid=>!hosts.Contains(pid))+extras.Count;
            int missing=Math.Max(0,total-lines.Count);
            string status=total==0?"":total+" 个进程 · "+hits+" 个连过代理";
            if(missing>0)lines.Add(missing+" 个进程未能核对");
            if(candidate!=null)status=(total>0?total+" 个进程 · ":"")+"有待确认的游戏";
            string details=String.Join(Environment.NewLine,lines.ToArray());
            if(candidate!=null)details+="\r\n待确认："+Path.GetFileName(candidate.Image)+"（待核对）";
            if(live.Count==0 && total==0 && candidate==null && (names.Length==0 || age.Elapsed.TotalMinutes>=5))finished=true;
            Current=new View{Status=status,Details=details.Trim(),Candidate=candidate,Count=total,Hits=hits};
        }
    }
    internal void Schedule(){
        if(sampling || finished)return;
        sampling=true;
        Task.Run(delegate{
            try{Refresh();}
            catch{Current=new View{Status="进程组暂不可读"};}
            finally{sampling=false;}
        });
    }
}
