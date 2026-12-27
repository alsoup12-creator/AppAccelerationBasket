using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class BasketForm {
    internal static string CheckUdpReply(Stream stream){
        var reply=ReadExact(stream,4);
        if(reply[0]!=5 || reply[2]!=0)return "协议响应无效";
        if(reply[1]==7)return "入口明确不支持 UDP 协商命令";
        if(reply[1]!=0)return "入口拒绝 UDP 协商，错误码 "+reply[1];
        int len=reply[3]==1?4:reply[3]==4?16:reply[3]==3?ReadExact(stream,1)[0]:0;
        if(len==0)return "返回的地址格式无效";
        ReadExact(stream,len);
        byte[] port=ReadExact(stream,2);
        if(port[0]==0 && port[1]==0)return "未返回有效中继端口";
        return "入口接受 UDP 协商。未发送 UDP 数据，实际转发和游戏加速均未验证";
    }
    internal static string CheckLocalUdp(){
        try{
            if(!LiveEngine.VeeeReady())return "无法核对 Veee 双端口归属，未发起协商";
            using(var client=new TcpClient(AddressFamily.InterNetwork)){
                if(!client.ConnectAsync(IPAddress.Loopback,15235).Wait(1500))return "连接超时";
                client.ReceiveTimeout=client.SendTimeout=1200;
                using(var s=client.GetStream()){
                    s.Write(new byte[]{5,1,0},0,3);
                    var hello=ReadExact(s,2);
                    if(hello[0]!=5 || hello[1]!=0)return "入口未接受免认证 SOCKS5 握手";
                    s.Write(new byte[]{5,3,0,1,0,0,0,0,0,0},0,10);
                    return CheckUdpReply(s);
                }
            }
        }catch{return "协商未完成，请检查本机入口。不能判断 UDP 是否受支持";}
    }
}

internal sealed class SceneTrace {
    internal static readonly string[] Labels={"MapleStory","GTA V / Online","Skydive","Dot 与已登录的 Edge"};
    internal static readonly string[][] Targets={
        new[]{"MapleStory","MapleStory.exe64","MapleStory64","MapleStoryT"},
        new[]{"GTA5","GTA5_Enhanced","GTA5_Legacy","GTA5_BE"},
        new[]{"Skydive"},new[]{"msedge"}};
    static readonly string[][] Peers={
        new[]{"NexonLauncher","Steam"},new[]{"PlayGTAV","RockstarService","Steam","EpicGamesLauncher"},
        new string[0],new[]{"Dot"}};
    internal sealed class Row {
        internal int waiting,waitingLocal,seen,localHttp,localSocks,other,udp,loop;
        internal bool unknown;
        internal void Add(string address,int port,bool connecting=false) {
            if(connecting){
                if(IPAddress.IsLoopback(IPAddress.Parse(address)))waitingLocal++;else waiting++;
                return;
            }
            if(!IPAddress.IsLoopback(IPAddress.Parse(address)))other++;
            else if(port==15236)localHttp++;
            else if(port==15235)localSocks++;
            else loop++;
        }
        internal string Summary() {
            return (seen==0?"未观察到":String.Format("出现 {0} 次｜HTTP {1} · SOCKS {2} · 其他本机 {3} · 非回环 {4} · UDP 绑定 {5}",
                seen,localHttp,localSocks,loop,other,udp)+" · 等待建立（本机 / 非回环） "+waitingLocal+" / "+waiting)+(unknown?"（部分数据不可读）":"");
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
    // Keep addresses only within this sample. Only scoped, verified PIDs participate.
    internal int sharedSamples;
    internal void CheckOverlap(Dictionary<int,Row> verified,IEnumerable<PackagedProxy.Connection> tcp){
        if(Peers[scene].Length==0)return;
        var targets=new HashSet<IPAddress>();
        var peers=new HashSet<IPAddress>();
        foreach(var c in tcp){
            Row row;
            if(c.Connecting || !verified.TryGetValue(c.Pid,out row))continue;
            var ip=IPAddress.Parse(c.Address);
            if(ip.IsIPv4MappedToIPv6)ip=ip.MapToIPv4();
            if(IPAddress.IsLoopback(ip))continue;
            if(Targets[scene].Any(n=>rows[n]==row))targets.Add(ip);
            else if(Peers[scene].Any(n=>rows[n]==row))peers.Add(ip);
        }
        if(targets.Overlaps(peers))sharedSamples++;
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
        try{tcp=PackagedProxy.Connections(scope,true);}catch{uncertain++;}
        var verified=new Dictionary<int,Row>();
        foreach(var pair in ids){
            var r=pair.Value;
            try{
                using(var p=Process.GetProcessById(pair.Key))
                    if(p.SessionId!=session || p.StartTime.ToFileTimeUtc()!=starts[pair.Key] || p.HasExited){r.unknown=true;continue;}
                verified.Add(pair.Key,r);
                if(tcp==null)r.unknown=true;
                else foreach(var c in tcp)if(c.Pid==pair.Key)r.Add(c.Address,c.Port,c.Connecting);
                var n=udp.Bound(pair.Key);
                if(n.HasValue)r.udp+=n.Value;else r.unknown=true;
            }catch{r.unknown=true;}
        }
        if(tcp!=null)CheckOverlap(verified,tcp);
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
        if(target.Any(r=>r.waiting+r.waitingLocal>0))
            b.AppendLine("发现 TCP 等待建立。若问题持续，请对照本机与非回环计数。单次等待不能认定连接超时。");
        if(sharedSamples>0)b.AppendLine("有 "+sharedSamples+" 次采样中，目标和相关程序同时连接相同的非回环 IP。仅按地址分流可能同时影响两者。");
        else if(Peers[scene].Length>0)b.AppendLine("当前范围未发现共用目标地址，不能排除其他程序也在使用同一地址。");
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
        b.AppendLine().AppendLine("TCP 连接与等待分别按快照累计，同一连接可重复计数。HTTP / SOCKS 仅按本机 15236 / 15235 归类。");
        b.AppendLine("非回环连接不等于绕过加速。UDP 仅统计绑定。未修改代理、应用或浏览器资料。");
        return b.ToString();
    }
}

internal sealed class SceneWindow:Form {
    readonly ComboBox choice=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=220};
    readonly Button start=new Button{Text="开始采样 60 秒",AutoSize=true};
    readonly Button stop=new Button{Text="停止",Enabled=false,AutoSize=true};
    readonly Button probe=new Button{Text="测 UDP 协商",AutoSize=true};
    readonly Label probeResult=new Label{Dock=DockStyle.Bottom,AutoSize=false,Height=52,Text="可选检查仅向本机 Veee 发送 SOCKS5 握手，不发送游戏数据。"};
    readonly Button copy=new Button{Text="复制摘要",Enabled=false,AutoSize=true};
    readonly TextBox report=new TextBox{Multiline=true,ReadOnly=true,Dock=DockStyle.Fill,BackColor=Color.White,ScrollBars=ScrollBars.Vertical};
    bool running;
    internal SceneWindow(){
        Text="箩筐增强版   /   场景诊断    ·    不改网络设置";
        Font=new Font("Microsoft YaHei UI",10);
        AutoScaleMode=AutoScaleMode.Font;
        StartPosition=FormStartPosition.CenterScreen;
        ClientSize=new Size(800,630);MinimumSize=new Size(720,480);
        Padding=new Padding(18);
        var bar=new FlowLayoutPanel{Dock=DockStyle.Top,AutoSize=true,Padding=new Padding(0,0,0,10)};
        choice.Items.AddRange(SceneTrace.Labels);choice.SelectedIndex=0;
        bar.Controls.AddRange(new Control[]{choice,start,stop,copy,probe});
        Controls.Add(report);Controls.Add(bar);Controls.Add(probeResult);
        choice.SelectedIndexChanged+=delegate{Intro();};
        Intro();
        probe.Click+=async delegate{
            probe.Enabled=false;start.Enabled=false;copy.Enabled=false;
            probeResult.Text="正在检查本机 SOCKS5 入口…";
            string result=await Task.Run((Func<string>)BasketForm.CheckLocalUdp);
            if(IsDisposed)return;
            probeResult.Text=DateTime.Now.ToString("HH:mm:ss")+" · "+result;
            probe.Enabled=start.Enabled=copy.Enabled=true;copy.Text="复制摘要";
        };
        stop.Click+=delegate{running=false;stop.Enabled=false;};
        copy.Click+=delegate{try{Clipboard.SetText(report.Text+Environment.NewLine+probeResult.Text);copy.Text="已复制";}catch{copy.Text="复制失败";}};
        FormClosed+=delegate{running=false;};
        start.Click+=async delegate{
            running=true;probe.Enabled=choice.Enabled=start.Enabled=copy.Enabled=false;stop.Enabled=true;copy.Text="复制摘要";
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
            finally{running=false;if(!IsDisposed){start.Text="重新采样 60 秒";probe.Enabled=choice.Enabled=start.Enabled=copy.Enabled=true;stop.Enabled=false;}}
        };
    }
    void Intro(){
        copy.Enabled=false;copy.Text="复制摘要";
        var scope=new SceneTrace(choice.SelectedIndex);
        report.Text="选择场景并开始采样，然后复现问题。可以随时停止。\r\n\r\n仅统计当前 Windows 会话下这些同名进程的网络计数和 Veee 双端口状态。\r\n\r\n"+
            String.Join("、",scope.rows.Keys)+"\r\n\r\n不启动、关闭或接管应用，不读取浏览器资料、网页或消息，不保存报告。复制摘要时才写入剪贴板。";
    }
}
