using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class SceneTrace {
    internal static readonly string[] Labels={"MapleStory","GTA V / Online","Skydive","Dot 与已登录的 Edge"};
    static readonly string[][] Targets={
        new[]{"MapleStory","MapleStory.exe64","MapleStory64","MapleStoryT"},
        new[]{"GTA5","GTA5_Enhanced","GTA5_Legacy","GTA5_BE"},
        new[]{"Skydive"},new[]{"msedge"}};
    static readonly string[][] Peers={
        new[]{"NexonLauncher","Steam"},new[]{"PlayGTAV","RockstarService","Steam","EpicGamesLauncher"},
        new string[0],new[]{"Dot"}};
    internal sealed class Row {
        internal int seen,localHttp,localSocks,other,udp,loop;
        internal bool unknown;
        internal void Add(string address,int port) {
            if(!IPAddress.IsLoopback(IPAddress.Parse(address)))other++;
            else if(port==15236)localHttp++;
            else if(port==15235)localSocks++;
            else loop++;
        }
        internal string Summary() {
            return (seen==0?"未观察到":String.Format("出现 {0} 次｜HTTP {1} · SOCKS {2} · 其他本机 {3} · 非回环 {4} · UDP 绑定 {5}",
                seen,localHttp,localSocks,loop,other,udp))+(unknown?"（部分数据不可读）":"");
        }
    }
    internal readonly int scene;
    internal readonly Dictionary<string,Row> rows=new Dictionary<string,Row>();
    internal int samples,ready,uncertain;
    readonly int session;
    internal SceneTrace(int index) {
        scene=index;
        using(var self=Process.GetCurrentProcess())session=self.SessionId;
        foreach(string n in Targets[index].Concat(Peers[index]))rows[n]=new Row();
    }
    internal void Capture(){
        samples++;
        if(LiveEngine.VeeeReady())ready++;
        var ids=new Dictionary<int,Row>();
        var starts=new Dictionary<int,long>();
        foreach(var pair in rows){
            try{
                bool seen=false;
                foreach(var p in Process.GetProcessesByName(pair.Key)){
                    using(p)try {
                        if(p.SessionId!=session)continue;
                        seen=true;
                        long start=p.StartTime.ToFileTimeUtc();
                        if(ids.ContainsKey(p.Id)){uncertain++;continue;}
                        ids.Add(p.Id,pair.Value);starts.Add(p.Id,start);
                    }catch{pair.Value.unknown=true;}
                }
                if(seen)pair.Value.seen++;
            }catch{pair.Value.unknown=true;}
        }
        if(ids.Count==0)return;
        var scope=new HashSet<int>(ids.Keys);
        var udp=new NetworkSample(scope,null);
        List<PackagedProxy.Connection> tcp=null;
        try{tcp=PackagedProxy.Connections(scope);}catch{uncertain++;}
        foreach(var pair in ids){
            var r=pair.Value;
            try{
                using(var p=Process.GetProcessById(pair.Key))
                    if(p.SessionId!=session || p.StartTime.ToFileTimeUtc()!=starts[pair.Key] || p.HasExited){r.unknown=true;continue;}
                if(tcp==null)r.unknown=true;
                else foreach(var c in tcp)if(c.Pid==pair.Key)r.Add(c.Address,c.Port);
                var n=udp.Bound(pair.Key);
                if(n.HasValue)r.udp+=n.Value;else r.unknown=true;
            }catch{r.unknown=true;}
        }
    }
    internal string Report(){
        var b=new StringBuilder();
        var target=Targets[scene].Select(n=>rows[n]).ToArray();
        bool hit=target.Any(r=>r.localHttp+r.localSocks>0);
        b.AppendLine(Labels[scene]+"    ·    "+samples+" 次采样    ·    Veee 双端口核对通过 "+ready+" 次");
        if(ready!=samples)b.AppendLine("有采样未确认 Veee 程序路径和两个端口归属，请先核对客户端与端口。");
        if(uncertain>0 || rows.Values.Any(r=>r.unknown))b.AppendLine("部分数据缺失，零值不能用于排除连接。");
        b.AppendLine();
        if(!target.Any(r=>r.seen>0))b.AppendLine("未观察到目标进程。请在目标运行时重测，或核对实际进程名。");
        else if(hit)b.AppendLine("目标有 TCP 连接指向本机预设代理端口。转发结果及公网出口未知。");
        else b.AppendLine("采样期间未看到目标连接这两个端口。其他代理、专用引擎和短连接仍有可能。");
        if(scene<2){
            if(!hit && Peers[scene].Any(n=>rows[n].localHttp+rows[n].localSocks>0))
                b.AppendLine("仅相关程序命中代理端口，不能据此认定游戏本体已加速。");
            b.AppendLine("分别在启动、登录和进入游戏后采样。启动器可能服务于其他游戏，UDP 绑定不能证明游戏流量已转发。");
        } else if(scene==2){
            b.AppendLine("采样时发送一条普通指令。以实际收到回复判断是否可用。窗口打开和端口命中都不能证明指令成功。");
        } else {
            b.AppendLine("保持原 Edge 窗口不变。先手动访问目标页，再让 Dot 尝试读取当前页。若仅后者超时，优先核对控制端连接、浏览器选择和授权。");
            b.AppendLine("未见 Dot 同名进程也可能是内嵌运行。无法从这些计数识别具体标签、登录状态或控制通道。");
        }
        b.AppendLine().AppendLine("目标程序");
        foreach(var n in Targets[scene])b.AppendLine(n+"    "+rows[n].Summary());
        if(Peers[scene].Length>0)b.AppendLine().AppendLine("相关程序（未确认父子关系）");
        foreach(var n in Peers[scene])b.AppendLine(n+"    "+rows[n].Summary());
        b.AppendLine().AppendLine("TCP 为已建立连接的快照累计，同一连接可重复计数。HTTP / SOCKS 仅按本机 15236 / 15235 归类。");
        b.AppendLine("非回环连接不等于绕过加速。UDP 仅统计绑定。未修改代理、应用或浏览器资料。");
        return b.ToString();
    }
}

internal sealed class SceneWindow:Form {
    readonly ComboBox choice=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=220};
    readonly Button start=new Button{Text="开始采样 60 秒",AutoSize=true};
    readonly Button stop=new Button{Text="停止",Enabled=false,AutoSize=true};
    readonly Button copy=new Button{Text="复制摘要",Enabled=false,AutoSize=true};
    readonly TextBox report=new TextBox{Multiline=true,ReadOnly=true,Dock=DockStyle.Fill,BackColor=Color.White,ScrollBars=ScrollBars.Vertical};
    bool running;
    internal SceneWindow(){
        Text="箩筐增强版   /   场景诊断    ·    只读";
        Font=new Font("Microsoft YaHei UI",10);
        AutoScaleMode=AutoScaleMode.Font;
        StartPosition=FormStartPosition.CenterScreen;
        ClientSize=new Size(800,630);MinimumSize=new Size(720,480);
        Padding=new Padding(18);
        var bar=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,Padding=new Padding(0,0,0,10)};
        choice.Items.AddRange(SceneTrace.Labels);choice.SelectedIndex=0;
        bar.Controls.AddRange(new Control[]{choice,start,stop,copy});
        Controls.Add(report);Controls.Add(bar);
        choice.SelectedIndexChanged+=delegate{Intro();};
        Intro();
        stop.Click+=delegate{running=false;stop.Enabled=false;};
        copy.Click+=delegate{try{Clipboard.SetText(report.Text);copy.Text="已复制";}catch{copy.Text="复制失败";}};
        FormClosed+=delegate{running=false;};
        start.Click+=async delegate{
            running=true;choice.Enabled=start.Enabled=copy.Enabled=false;stop.Enabled=true;copy.Text="复制摘要";
            var trace=new SceneTrace(choice.SelectedIndex);
            var watch=Stopwatch.StartNew();
            try{
                while(running && watch.Elapsed.TotalSeconds<60){
                    await Task.Run((Action)trace.Capture);
                    if(IsDisposed)return;
                    report.Text=trace.Report();
                    start.Text="采样中 "+watch.Elapsed.Seconds+" 秒";
                    if(running)await Task.Delay(950);
                }
            }catch{if(!IsDisposed)report.Text="采样中断，请核对本机进程访问权限。";}
            finally{running=false;if(!IsDisposed){start.Text="重新采样 60 秒";choice.Enabled=start.Enabled=copy.Enabled=true;stop.Enabled=false;}}
        };
    }
    void Intro(){
        copy.Enabled=false;copy.Text="复制摘要";
        var scope=new SceneTrace(choice.SelectedIndex);
        report.Text="选择场景并开始采样，然后复现问题。可以随时停止。\r\n\r\n仅统计当前 Windows 会话下这些同名进程的网络计数和 Veee 双端口状态。\r\n\r\n"+
            String.Join("、",scope.rows.Keys)+"\r\n\r\n不启动、关闭或接管应用，不读取浏览器资料、网页或消息，不保存报告。复制摘要时才写入剪贴板。";
    }
}
