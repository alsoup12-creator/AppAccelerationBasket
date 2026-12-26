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
    bool InScope(Process p) {
        if(AuthorizedImage==null) return true;
        string image=p.MainModule.FileName;
        if(String.Equals(image,AuthorizedImage,StringComparison.OrdinalIgnoreCase)) return true;
#if FIXTURE
        return System.IO.Path.GetDirectoryName(image)==System.IO.Path.GetDirectoryName(AuthorizedImage) &&
            new[]{"GameMain.exe","GameHelper.exe"}.Contains(System.IO.Path.GetFileName(image));
#else
        return false;
#endif
    }
    sealed class Row { public string Name; public int Parent; public long Birth; }
    Dictionary<int,Row> Rows()
    {
        var rows = new Dictionary<int,Row>();
        foreach (int pid in Members())
        {
            try {
                using (var p = Process.GetProcessById(pid))
                {
                    if(!InScope(p)) continue; var data = new IntPtr[6];
                    var row = new Row { Name=p.ProcessName, Birth=p.StartTime.ToFileTimeUtc() };
                    if (NtQueryInformationProcess(p.Handle,0,data,48,IntPtr.Zero)==0) row.Parent=data[5].ToInt32();
                    rows.Add(pid,row);
                }
            } catch { if(AuthorizedImage==null) rows[pid]=new Row { Name="详情不可读" }; }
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
    internal object Snapshot(bool dependencies=false) {
        var rows=Rows();
        var live=Members();
        return new {treeId=Id,rootPid=Root,coverage="scoped_job_only",rootLive=live.Contains(Root),health=Health,protocol=Profile.Type,port=Profile.Port,
            nodes=rows.Where(x=>live.Contains(x.Key)).Select(x=>new {
                pid=x.Key,name=x.Value.Name,role=x.Key==Root?"root":"job_member",action=x.Key==Root?"launch_as_unit":"inherit_only",networkLibraries=dependencies && rows.Count<=64?Libraries(x.Key,x.Value.Birth):null,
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
        output.AppendLine("仅查看本次 Job 成员，不读取全机连接。"); var live=Members(); if (live.Count==0) output.AppendLine("进程树已退出。已有实例或系统服务接手的任务无法追踪。");
        var visited=new HashSet<int>();
        Action<int,int> show=null;
        show=(pid,depth)=>{
            if (depth>100 || !live.Contains(pid) || !visited.Add(pid)) return;
            var row=rows[pid];
            output.Append(new string(' ',Math.Min(depth,20)*3)+(depth==0?"":"└ ")+row.Name+"  #"+pid+(pid==Root?"（根）":""));
            output.AppendLine();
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
            if (app.Adapter=="Codex")
                launchedProcessIds[app.Id]=PackagedProxy.Start(proxy.Host,proxy.Port,proxy.Type,app.Arguments,false,tree.Id,tree.Lan);
            else LaunchApp(app,proxy,tree);
            tree.Root=launchedProcessIds[app.Id];
        } catch { tree.Dispose(); throw; }
        LaunchTree previous;
        if (trees.TryGetValue(app.Id,out previous)) previous.Dispose();
        trees[app.Id]=tree;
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
            dialog.Controls.Add(view);dialog.Controls.Add(panel);
            save.Click+=delegate {
                string old=app.Lan;
                try { app.Lan=LaunchTree.Validate(lan.Text); SaveState(); lan.Text=app.Lan; save.Text="已保存"; }
                catch(Exception e) { app.Lan=old; System.Windows.Forms.MessageBox.Show(dialog,e.Message); }
            };
            lan.TextChanged+=delegate { save.Text="确认保存"; };
            Action update=delegate {
                LaunchTree tree;
                try { view.Text=trees.TryGetValue(app.Id,out tree) ? tree.Describe() : "本次会话没有专用启动记录。普通启动跟随系统，独立服务和已有实例不纳入进程树。"; }
                catch(Exception e) { view.Text="快照不可用 "+e.Message; }
            };
            refresh.Click+=delegate { update(); };
            update(); dialog.ShowDialog(this);
        }
    }
}
