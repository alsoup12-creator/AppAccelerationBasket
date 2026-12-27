using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

// One observation-only job per dedicated launch. No limits or kill-on-close.
internal sealed class LaunchTree : IDisposable
{
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern SafeFileHandle CreateJobObject(IntPtr security, string name);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern SafeFileHandle OpenJobObject(uint access, bool inherit, string name);
    [DllImport("kernel32.dll", SetLastError=true)]
    static extern bool AssignProcessToJobObject(SafeFileHandle job, IntPtr process);
    [DllImport("kernel32.dll", SetLastError=true)]
    static extern bool QueryInformationJobObject(SafeFileHandle job, int kind, [Out] long[] data, int size, IntPtr length);
    [DllImport("ntdll.dll")]
    static extern int NtQueryInformationProcess(IntPtr process, int kind, [Out] IntPtr[] data, int size, IntPtr length);

    readonly SafeFileHandle handle;
    internal readonly string Id = Guid.NewGuid().ToString("N");
    internal readonly ProxyProfile Profile;
    internal readonly string Lan;
    internal int Root;
    internal AppGroup Group;
    internal volatile string Health = "启动握手通过";
    internal DateTime NextCheck;
    internal volatile bool Checking;

    static string Name(string id) { return @"Local\BasketTree-" + Guid.ParseExact(id,"N").ToString("N"); }
    internal LaunchTree(ProxyProfile profile, string lan)
    {
        Profile = profile;
        Lan = Validate(lan);
        handle = CreateJobObject(IntPtr.Zero, Name(Id));
        if (handle.IsInvalid || Marshal.GetLastWin32Error() == 183) throw new Win32Exception();
    }
    internal static void Join(string id, IntPtr process)
    {
        using (var h = OpenJobObject(1, false, Name(id)))
            if (h.IsInvalid || !AssignProcessToJobObject(h, process))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "无法登记进程树，已取消本次启动。");
    }
    internal static string Validate(string value)
    {
        var result = new List<string>();
        foreach (var raw in (value ?? "").Split(','))
        {
            string s = raw.Trim();
            if (s.Length == 0) continue;
            IPAddress ip;
            if (!IPAddress.TryParse(s, out ip) || ip.ToString()!=s || ip.GetAddressBytes().Length!=4)
                throw new ArgumentException("请逐项输入完整的私有 IPv4 地址，用英文逗号分隔。");
            byte[] b = ip.GetAddressBytes();
            if (!(b[0]==10 || (b[0]==172 && b[1]>=16 && b[1]<=31) || (b[0]==192 && b[1]==168)))
                throw new ArgumentException("只允许 10、172.16–31、192.168 私网地址。");
            if (!result.Contains(s)) result.Add(s);
            if (result.Count>32) throw new ArgumentException("最多允许 32 个地址。");
        }
        return String.Join(",",result);
    }
    internal static string Bypass(string lan, bool chromium)
    {
        string list = (chromium ? "localhost,127.0.0.1,[::1]" : "localhost,127.0.0.1,::1");
        string extra = Validate(lan);
        if (extra.Length>0) list += "," + extra;
        return chromium ? list.Replace(',',';') : list;
    }
    internal HashSet<int> Members() { return Members(handle); }
    internal static HashSet<int> ReadJob(string id)
    {
        using(var job=OpenJobObject(4,false,Name(id))) {
            if(job.IsInvalid) throw new Win32Exception();
            return Members(job);
        }
    }
    static HashSet<int> Members(SafeFileHandle handle)
    {
        // JOBOBJECT_BASIC_PROCESS_ID_LIST on x64 starts with two DWORD counts.
        for (int count=64; count<=65536; count*=2)
        {
            long[] buffer = new long[count+1];
            if (QueryInformationJobObject(handle,3,buffer,buffer.Length*8,IntPtr.Zero))
                return new HashSet<int>(buffer.Skip(1).Take((int)(buffer[0]>>32)).Select(x=>(int)x));
            if (Marshal.GetLastWin32Error()!=234) break;
        }
        throw new Win32Exception();
    }
    internal string AuthorizedImage;
    internal sealed class Candidate {
        internal int Pid;
        internal long Birth;
        internal string Image;
    }
    readonly Dictionary<int,Candidate> approved=new Dictionary<int,Candidate>();
    Stopwatch reviewClock;
    internal bool Reviewed {
        get {
            if(reviewClock!=null && reviewClock.ElapsedMilliseconds>=600000) ClearReview();
            return reviewClock!=null;
        }
    }
    internal void ClearReview() {reviewClock=null;approved.Clear();trial.Reset();}
    internal sealed class TrialWindow {
        internal sealed class Decision {
            public string state, reason;
            public int? pid;
            public int samples;
            public int? reviewedSameImage;
            public string ruleScope;
            public bool changesApplied=false,routeVerified=false;
        }
        int lastPid,streak;
        long lastMs;
        internal void Reset(){lastPid=0;streak=0;lastMs=0;}
        internal Decision Check(long ms,int[] active,bool complete) {
            if(!complete || active.Length!=1){
                Reset();
                return new Decision{state="hold",reason=!complete?"incomplete":active.Length==0?"no_endpoint":"ambiguous"};
            }
            if(lastPid!=active[0] || ms-lastMs>5000 || ms<lastMs) Reset();
            if(streak==0 || ms-lastMs>=400){
                lastMs=ms;
                lastPid=active[0];
                streak=Math.Min(3,streak+1);
            }
            return new Decision{state=streak==3?"candidate":"sampling",samples=streak,
                pid=streak==3?(int?)lastPid:null,reason="single_proxy_endpoint"};
        }
    }
    readonly TrialWindow trial=new TrialWindow();
    TrialWindow.Decision Observe(Dictionary<int,Row> rows,NetworkSample sample,HashSet<int> live){
        if(sample==null || !Reviewed)return null;
        var current=approved.Values.Where(c=>live.Contains(c.Pid) && rows.ContainsKey(c.Pid) &&
            rows[c.Pid].Birth==c.Birth).ToArray();
        var candidates=current.Where(c=>sample.Finding(c.Pid)=="proxy_endpoint_seen").Select(c=>c.Pid).ToArray();
        bool complete=Profile.Type!="DIRECT" && sample.TcpAvailable && current.Length==approved.Count;
        var decision=trial.Check(reviewClock.ElapsedMilliseconds,candidates,complete);
        if(decision.pid.HasValue) {
            var image=approved[decision.pid.Value].Image;
            decision.reviewedSameImage=current.Count(c=>String.Equals(c.Image,image,StringComparison.OrdinalIgnoreCase));
            decision.ruleScope="image_path_not_window";
        }
        return decision;
    }
    internal void Review(IEnumerable<Candidate> candidates) {
        ClearReview();
        foreach(var item in candidates) approved.Add(item.Pid,item);
        if(approved.Count>0) reviewClock=Stopwatch.StartNew();
    }
    internal List<Candidate> Candidates(string root,Func<string,bool> allowed) {
        var list=new List<Candidate>();
        string folder=System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(root)).TrimEnd('\\')+"\\";
        if(folder.Length<=3 || folder.StartsWith(@"\\") ||
           folder.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows)+"\\",StringComparison.OrdinalIgnoreCase)) return list;
        foreach(int pid in Members()) {
            try {
                using(var p=Process.GetProcessById(pid)){
                    string path=p.MainModule.FileName;
                    if(!path.StartsWith(folder,StringComparison.OrdinalIgnoreCase) ||
                       !path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase) || !allowed(path))continue;
                    list.Add(new Candidate{Pid=pid,Birth=p.StartTime.ToFileTimeUtc(),Image=path});
                }
            }catch(Win32Exception){}catch(InvalidOperationException){}catch(ArgumentException){}
        }
        return list;
    }
    bool InScope(Process p,bool reviewedOnly) {
        if(AuthorizedImage==null && !reviewedOnly) return true;
        var image=p.MainModule.FileName;
        if(!reviewedOnly && String.Equals(image,AuthorizedImage,StringComparison.OrdinalIgnoreCase)) return true;
        Candidate item;
        return Reviewed && approved.TryGetValue(p.Id,out item) && item.Birth==p.StartTime.ToFileTimeUtc() &&
               String.Equals(image,item.Image,StringComparison.OrdinalIgnoreCase);
    }
    sealed class Row { public string Name; public int Parent; public long Birth; }
    Dictionary<int,Row> Rows(bool reviewedOnly=false)
    {
        var rows = new Dictionary<int,Row>();
        foreach (int pid in Members())
        {
            try {
                using (var p = Process.GetProcessById(pid))
                {
                    if(!InScope(p,reviewedOnly)) continue; var data = new IntPtr[6];
                    var row = new Row { Name=p.ProcessName, Birth=p.StartTime.ToFileTimeUtc() };
                    if (NtQueryInformationProcess(p.Handle,0,data,48,IntPtr.Zero)==0) row.Parent=data[5].ToInt32();
                    rows.Add(pid,row);
                }
            } catch { if(AuthorizedImage==null && !reviewedOnly) rows[pid]=new Row { Name="详情不可读" }; }
        }
        return rows;
    }
        string[] Libraries(int pid,long birth) {
        if(birth==0) return null;
        try {
            using(var p=Process.GetProcessById(pid)) {
                if(p.StartTime.ToFileTimeUtc()!=birth || !Members().Contains(pid)) return null;
                var known=new[]{"winhttp.dll","wininet.dll","ws2_32.dll","libcurl.dll","msquic.dll"};
                return p.Modules.Cast<ProcessModule>().Select(x=>x.ModuleName.ToLowerInvariant()).Where(known.Contains).Distinct().ToArray();
            }
        } catch { return null; }
    }
    NetworkSample Sample(Dictionary<int,Row> rows,bool reviewedOnly=false) {
        var sample=new NetworkSample(rows.Where(x=>x.Value.Birth>0).Select(x=>x.Key),Profile);
        var after=Rows(reviewedOnly);
        foreach(var pid in rows.Keys.ToArray())
            if(!after.ContainsKey(pid) || after[pid].Birth!=rows[pid].Birth || rows[pid].Birth==0) rows.Remove(pid);
        return sample;
    }
    internal object Snapshot(bool dependencies=false,bool reviewedOnly=false) {
        var rows=Rows(reviewedOnly);
        var sample=dependencies?Sample(rows,reviewedOnly):null;
        var live=Members();
        return new {trialPlan=Observe(rows,sample,live),treeId=Id,rootPid=reviewedOnly && !rows.ContainsKey(Root)?(int?)null:Root,coverage=reviewedOnly?"reviewed_members":"scoped_job_only",rootLive=rows.ContainsKey(Root) && live.Contains(Root),reviewActive=Reviewed,health=Health,protocol=Profile.Type,port=Profile.Port,
            nodes=rows.Where(x=>live.Contains(x.Key)).Select(x=>new {
                finding=sample==null?null:sample.Finding(x.Key),network=sample==null?null:sample.For(x.Key,Profile),pid=x.Key,name=x.Value.Name,role=x.Key==Root?"root":"job_member",action=x.Key==Root?"launch_as_unit":"inherit_only",networkLibraries=dependencies && rows.Count<=64?Libraries(x.Key,x.Value.Birth):null,
                parentPid=live.Contains(x.Value.Parent) && rows.ContainsKey(x.Value.Parent) &&
                    rows[x.Value.Parent].Birth>0 && rows[x.Value.Parent].Birth<=x.Value.Birth?(int?)x.Value.Parent:null
            }).ToArray()};
    }
    internal string Describe() {
        var rows=Rows();
        var output = new StringBuilder();
        output.AppendLine(Profile.Type+"  "+Profile.Host+":"+Profile.Port+"    "+Health);
        output.AppendLine("启动时请求直连  "+Bypass(Lan,false));
        output.AppendLine(Profile.Type=="DIRECT"?"已请求直连，未验证实际路径。":"根进程已传入代理。后代默认继承环境，可自行覆盖。");
        var sample=Sample(rows); output.AppendLine("仅显示本次进程组的瞬时计数。UDP 绑定不代表收发，连接代理端口不证明转发。"); var live=Members(); if (live.Count==0) output.AppendLine("进程树已退出。已有实例或系统服务接手的任务无法追踪。");
        var connected=rows.Where(x=>live.Contains(x.Key) && sample.Finding(x.Key)=="proxy_endpoint_seen")
            .Select(x=>x.Value.Name).Distinct().Take(8).ToArray();
        output.Insert(0,(connected.Length>0?"连到指定代理端点："+String.Join("、",connected):"当前快照未观察到与指定代理端点匹配的连接。")+
            Environment.NewLine+"仅供排查。是否登录成功、是否需要改线路仍待验证。"+Environment.NewLine+Environment.NewLine);
        var decision=Observe(rows,sample,live);
        if(decision!=null) {
            string advice=decision.state=="candidate"?
                "优先核对 "+rows[decision.pid.Value].Name+"（连续三次连到代理端点）。暂未改变线路。":
                decision.state=="sampling"?"正在观察 "+decision.samples+"/3，至少间隔 0.4 秒。":
                decision.reason=="ambiguous"?"多个进程连到代理端点，不能确定是哪一个。请单独重试出错操作。":
                decision.reason=="no_endpoint"?"尚未看到连接代理端点的进程，请重试出错操作。":
                "进程范围、线路或连接数据不完整，请重新核对关联程序。";
            if(decision.reviewedSameImage.HasValue) {
                advice+=Environment.NewLine+"本次核对中有 "+decision.reviewedSameImage.Value+
                    " 个进程使用该程序文件。按路径分流可能同时影响其他窗口或账号。";
            }
            output.Insert(0,advice+Environment.NewLine);
        }
        var visited=new HashSet<int>();
        Action<int,int> show=null;
        show=(pid,depth)=>{
            if (depth>100 || !live.Contains(pid) || !visited.Add(pid)) return;
            var row=rows[pid];
            output.Append(new string(' ',Math.Min(depth,20)*3)+(depth==0?"":"└ ")+row.Name+"  #"+pid+(pid==Root?"（根）":""));
            output.AppendLine(sample.Summary(pid,Profile));
            foreach(var child in rows.Where(x=>x.Value.Parent==pid && x.Value.Birth>=row.Birth)) show(child.Key,depth+1);
        };
        foreach(var pid in rows.Keys.OrderBy(x=>rows[x].Birth)) show(pid,0);
        return output.ToString();
    }
    public void Dispose() { handle.Dispose(); }
}
internal sealed partial class BasketForm
{
    readonly Dictionary<string,LaunchTree> trees = new Dictionary<string,LaunchTree>();
    readonly Dictionary<string,long> births = new Dictionary<string,long>();
    void LaunchDedicated(BasketApp app, ProxyProfile proxy)
    {
        var tree=new LaunchTree(proxy,app.Lan);
        try {
            tree.Group=new AppGroup(tree,app);
            if (app.Adapter=="Codex")
                launchedProcessIds[app.Id]=PackagedProxy.Start(proxy.Host,proxy.Port,proxy.Type,app.Arguments,false,tree.Id,tree.Lan);
            else LaunchApp(app,proxy,tree);
            tree.Root=launchedProcessIds[app.Id];
        } catch { tree.Dispose(); throw; }
        LaunchTree previous;
        if (trees.TryGetValue(app.Id,out previous)) previous.Dispose();
        trees[app.Id]=tree;
        tree.Group.Schedule();
    }
    void RememberBirth(string id)
    {
        births.Remove(id);
        try { using(var p=Process.GetProcessById(launchedProcessIds[id])) births[id]=p.StartTime.ToFileTimeUtc(); }
        catch { }
    }
    bool SameLaunch(BasketApp app,Process p)
    {
        long birth;
        LaunchTree tree;
        return births.TryGetValue(app.Id,out birth) && p.StartTime.ToFileTimeUtc()==birth && !p.HasExited &&
            (GetTrackedMode(app)!="Special" || (trees.TryGetValue(app.Id,out tree) && tree.Members().Contains(p.Id)));
    }
    bool HasTree(BasketApp app)
    {
        LaunchTree tree;
        try { return trees.TryGetValue(app.Id,out tree) && tree.Members().Count>0; }
        catch { return true; }
    }
    void CheckTrees()
    {
        foreach (var item in trees.ToArray())
        {
            LaunchTree tree=item.Value;
            if (!apps.Any(a=>a.Id==item.Key)) { trees.Remove(item.Key); tree.Dispose(); continue; }
            if(tree.Group!=null)tree.Group.Schedule();
            if (tree.Profile.Type=="DIRECT" || tree.Checking || tree.NextCheck>DateTime.UtcNow) continue;
            tree.NextCheck=DateTime.UtcNow.AddSeconds(15);
            try { if(tree.Members().Count==0) continue; }
            catch { tree.Health="进程树不可读"; continue; }
            tree.Checking=true;
            System.Threading.Tasks.Task.Run(delegate {
                try {
                    using(OpenProxy(tree.Profile)) tree.Health="代理端口可达（未验证转发）";
                } catch { tree.Health="代理端口不可达，请检查线路"; }
                finally { tree.Checking=false; }
            });
        }
    }
    void ShowTree()
    {
        var app=GetSelectedApp();
        if(app==null) { System.Windows.Forms.MessageBox.Show(this,"请先选择应用。"); return; }
        using(var dialog=new System.Windows.Forms.Form())
        {
            dialog.Text=app.Name+"  ·  最近一次专用启动";
            dialog.StartPosition=System.Windows.Forms.FormStartPosition.CenterParent;
            dialog.ClientSize=new System.Drawing.Size(740,440);
            dialog.Font=Font;
            var view=new System.Windows.Forms.TextBox { Multiline=true,ReadOnly=true,ScrollBars=System.Windows.Forms.ScrollBars.Both,WordWrap=false,Dock=System.Windows.Forms.DockStyle.Fill };
            var panel=new System.Windows.Forms.FlowLayoutPanel { Dock=System.Windows.Forms.DockStyle.Bottom, Height=94 };
            panel.Controls.Add(new System.Windows.Forms.Label { AutoSize=true,Text="下次专用启动允许直连的私网 IPv4（所有端口，英文逗号分隔，留空仅本机）" });
            var lan=new System.Windows.Forms.TextBox { Width=420,Text=app.Lan??"" };
            var save=new System.Windows.Forms.Button { Text="确认保存",AutoSize=true };
            var refresh=new System.Windows.Forms.Button { Text="刷新快照",AutoSize=true };
            panel.SetFlowBreak(panel.Controls[0],true);
            panel.Controls.Add(lan);panel.Controls.Add(save);panel.Controls.Add(refresh);
            var join=new System.Windows.Forms.Button{Text="核对游戏",AutoSize=true,Visible=false};
            panel.Controls.Add(join);
            dialog.Controls.Add(view);dialog.Controls.Add(panel);
            LaunchTree.Candidate displayed=null;
            LaunchTree displayedTree=null;
            save.Click+=delegate {
                string old=app.Lan;
                try { app.Lan=LaunchTree.Validate(lan.Text); SaveState(); lan.Text=app.Lan; save.Text="已保存"; }
                catch(Exception e) { app.Lan=old; System.Windows.Forms.MessageBox.Show(dialog,e.Message); }
            };
            lan.TextChanged+=delegate { save.Text="确认保存"; };
            Action update=delegate {
                LaunchTree tree;
                try {
                    join.Visible=false;
                    if(!trees.TryGetValue(app.Id,out tree)){
                        view.Text="本次会话没有专用启动记录。普通启动跟随系统。";return;
                    }
                    string text=tree.Describe();
                    if(tree.Group!=null){
                        var state=tree.Group.Current;
                        displayed=state.Candidate;displayedTree=tree;
                        join.Visible=displayed!=null;
                        if(state.Details.Length>0)text="本次应用组 · 仅统计仍运行的进程，连接代理不等于已转发。\r\n"+
                            state.Details+"\r\n\r\n专用启动详情\r\n"+text;
                    }
                    if(view.Text!=text && view.SelectionLength==0)view.Text=text;
                }
                catch(Exception e) { view.Text="快照不可用 "+e.Message; }
            };
            join.Click+=delegate {
                var chosen=displayed;var owner=displayedTree;
                if(chosen==null || owner==null)return;
                if(System.Windows.Forms.MessageBox.Show(dialog,"将这个游戏加入本次应用组？\n\n"+chosen.Image+
                    "\n进程号 "+chosen.Pid+"\n\n仅在本机观察它是否连接指定代理。不会重启或更改它的网络设置。","确认相关进程",
                    System.Windows.Forms.MessageBoxButtons.YesNo,System.Windows.Forms.MessageBoxIcon.Question,
                    System.Windows.Forms.MessageBoxDefaultButton.Button2)!=System.Windows.Forms.DialogResult.Yes){
                    owner.Group.Dismiss(chosen);view.SelectionLength=0;update();return;
                }
                LaunchTree active;
                try{
                    if(!trees.TryGetValue(app.Id,out active) || active!=owner || !owner.Group.Include(chosen))
                        System.Windows.Forms.MessageBox.Show(dialog,"候选已变化或已退出，请重新核对。");
                }catch{System.Windows.Forms.MessageBox.Show(dialog,"暂时无法核对该进程。");}
                view.SelectionLength=0;update();
            };
            refresh.Click+=delegate { view.SelectionLength=0;update(); };
            using(var timer=new System.Windows.Forms.Timer{Interval=700}) {
                int remaining=2;
                timer.Tick+=delegate {update();if(--remaining<=0)timer.Interval=2500;};
                refresh.Click+=delegate {remaining=2;timer.Stop();timer.Interval=700;timer.Start();};
                LaunchTree current;
                update();
                if(trees.TryGetValue(app.Id,out current)){if(!current.Reviewed)timer.Interval=2500;timer.Start();}
                dialog.ShowDialog(this);
            }
        }
    }
}
