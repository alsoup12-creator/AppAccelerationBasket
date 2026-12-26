using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed partial class BasketForm {
    // Only an interactive user selects the session target. No host argument over IPC.
    static readonly string[] ProbeHosts={"api.openai.com","github.com","www.microsoft.com"};
    string probeHost=ProbeHosts[0], portStatus="unknown";
    sealed class HttpsCheck {
        public string target,utc,stage;
        public bool certificateValidated;
        public int? status;
    }
    HttpsCheck httpsResult;
    string httpsLine;
    HttpsCheck LatestHttps(ProxyProfile p){
        return httpsLine==LineKey(p) && httpsResult!=null && httpsResult.target==probeHost ? httpsResult : null;
    }
    static int ReadStatus(Stream stream) {
        var buf=new byte[1024];
        int n=0;
        var timer=System.Diagnostics.Stopwatch.StartNew();
        while(n<buf.Length && timer.ElapsedMilliseconds<5000){
            int b=stream.ReadByte();
            if(b<0)break;
            if(b==10){
                string line=System.Text.Encoding.ASCII.GetString(buf,0,n).TrimEnd('\r');
                var m=System.Text.RegularExpressions.Regex.Match(line,@"^HTTP/1\.[01] ([1-5][0-9]{2})( |$)");
                if(m.Success)return Int32.Parse(m.Groups[1].Value);
                break;
            }
            buf[n++]=(byte)b;
        }
        throw new IOException("无有效的 HTTP 状态行");
    }
    static HttpsCheck CheckHttps(ProxyProfile p,string host) {
        if(!ProbeHosts.Contains(host) || (p.Type!="HTTP" && p.Type!="SOCKS5") ||
            (p.Host!="127.0.0.1" && p.Host!="::1" && p.Host!="localhost")) throw new ArgumentException("仅支持预设目标和本机代理");
        var result=new HttpsCheck{target=host,stage="port"};
        try {
            using(var client=OpenProxy(p))
            using(var stream=client.GetStream()){
                result.stage="tunnel";
                if(p.Type=="SOCKS5") TestSocks5(stream,host); else TestHttpConnect(stream,host);
                result.stage="tls";
                using(var tls=new System.Net.Security.SslStream(stream,false)){
                    tls.ReadTimeout=5000;tls.WriteTimeout=5000;
                    tls.AuthenticateAsClient(host,null,System.Security.Authentication.SslProtocols.Tls12,false);
                    result.certificateValidated=true;
                    result.stage="http";
                    string resource=host=="api.openai.com"?"/":"/favicon.ico";
                    byte[] req=System.Text.Encoding.ASCII.GetBytes("GET "+resource+" HTTP/1.1\r\nHost: "+host+"\r\nUser-Agent: BasketCheck/1\r\nConnection: close\r\n\r\n");
                    tls.Write(req,0,req.Length);
                    result.status=ReadStatus(tls);
                    result.stage="response";
                }
            }
        }catch(Exception e){
            if(!(e is IOException || e is SocketException || e is System.Security.Authentication.AuthenticationException || e is System.ComponentModel.Win32Exception))throw;
        }
        result.utc=DateTime.UtcNow.ToString("o");
        return result;
    }
    void RunHttpsCheck(string target){
        var p=GetProxy(true);
        if(target==null || !IsLoopback(p.Host)){
            MessageBox.Show(this,"完整验证仅支持本机代理。");return;
        }
        if(MessageBox.Show(this,"将通过 "+p.Type+" "+p.Host+":"+p.Port+" 访问 "+target+
            " 的公开资源。使用 TLS 1.2，不携带账号、Cookie 或令牌。仅检查响应状态，不修改代理或授予启动权限。","验证 HTTPS",MessageBoxButtons.OKCancel,MessageBoxIcon.Information)!=DialogResult.OK)return;
        Cursor=Cursors.WaitCursor;
        try{
            httpsLine=null;
            HttpsCheck completed=null;
            Exception failure=null;
            using(var progress=new Form{Text="验证 HTTPS",StartPosition=FormStartPosition.CenterParent,
                ClientSize=new System.Drawing.Size(420,108),Font=Font,MinimizeBox=false,MaximizeBox=false}){
                progress.Controls.Add(new Label{Left=14,Top=14,Width=390,Height=42,Text="正在验证 "+target+"，关闭窗口可忽略此次结果。"});
                progress.Controls.Add(new ProgressBar{Left=14,Top=65,Width=390,Style=ProgressBarStyle.Marquee});
                progress.Shown+=async delegate {
                    try {completed=await System.Threading.Tasks.Task.Run(()=>CheckHttps(p,target));}
                    catch(Exception ex){ failure=ex; }
                    if(!progress.IsDisposed && progress.Visible)progress.DialogResult=DialogResult.OK;
                };
                if(progress.ShowDialog(this)!=DialogResult.OK)return;
            }
            if(failure!=null)throw failure;
            if(completed==null || LineKey(p)!=LineKey(GetProxy(false)))return;
            httpsResult=completed;
            httpsLine=LineKey(p);
            string message=httpsResult.status.HasValue?
                "证书验证通过，服务返回 HTTP "+httpsResult.status.Value+"。"+
                (httpsResult.status.Value>=200 && httpsResult.status.Value<300?"目标请求成功。":"已收到响应，未确认资源可用。"):
                "未完成验证，失败阶段："+new Dictionary<string,string>{{"port","连接本机代理"},{"tunnel","代理连接目标"},{"tls","TLS 握手与证书校验"},{"http","读取 HTTP 响应"}}[httpsResult.stage];
            feedback.Text=message;
            MessageBox.Show(this,target+"\n"+message+"\n此结果仅适用于测试请求，不能确认其他应用的出口或登录状态。","HTTPS 验证");
        }finally{Cursor=Cursors.Default;}
    }
    void ChooseProbe() {
        if(reviewing || launchInProgress || networkSwitchInProgress || stateBlocked) return;
        reviewing=true;
        try {
            using(var d=new Form{Text="测试代理线路",StartPosition=FormStartPosition.CenterParent,Font=Font,
                ClientSize=new System.Drawing.Size(470,165),MaximizeBox=false,MinimizeBox=false}) {
                var pick=new ComboBox{Left=16,Top=53,Width=430,DropDownStyle=ComboBoxStyle.DropDownList};
                pick.Items.AddRange(ProbeHosts); pick.SelectedItem=probeHost;
                var https=new Button{Text="验证 HTTPS",Left=75,Top=112,Width=145,Height=34,DialogResult=DialogResult.Yes};
                var ok=new Button{Text="测握手",Left=234,Top=112,Width=95,Height=34,DialogResult=DialogResult.OK};
                var cancel=new Button{Text="取消",Left=350,Top=112,Width=95,Height=34,DialogResult=DialogResult.Cancel};
                d.Controls.AddRange(new Control[]{new Label{Left=16,Top=12,Width=445,Height=40,
                    Text="经当前代理请求目标的 TCP 443 端口。本次运行的后续线路测试也使用该目标。不会登录网站。"},pick,https,ok,cancel});
                d.AcceptButton=ok; d.CancelButton=cancel;
                var choice=d.ShowDialog(this);
                if(choice!=DialogResult.OK && choice!=DialogResult.Yes)return;
                if(probeHost!=(string)pick.SelectedItem) {
                    probeHost=(string)pick.SelectedItem;
                    checkedLine=null;httpsLine=null;
                    permits.RemoveAll(x=>x.op=="launch");
                }
                if(choice==DialogResult.Yes){RunHttpsCheck(probeHost);return;}
            }
            TestSelectedProxy(true);
        } catch(Exception ex){MessageBox.Show(this,ex.Message,"线路验证未完成");} finally { reviewing=false; }
    }
    string SharingFile(BasketApp app) {
        if(!Wire.Id(app.Id)) throw new InvalidDataException("浏览器登记 ID 无效");
        return Path.Combine(browserProfilesDirectory,app.Id+".shared");
    }
    bool SharesProfile(BasketApp app) {
        return app.Adapter=="Browser" && Wire.Id(app.Id) && File.Exists(SharingFile(app));
    }
    string BrowserFolder(BasketApp app,bool direct) {
        SharingFile(app);
        return Path.Combine(browserProfilesDirectory,app.Id+(direct && !SharesProfile(app)?"-direct":""));
    }
    void SetSharing(BasketApp app,bool share) {
        string path=SharingFile(app);
        Directory.CreateDirectory(browserProfilesDirectory);
        if(share) {
            using(var f=new FileStream(path,FileMode.CreateNew,FileAccess.Write)) {}
        } else File.Delete(path);
        permits.RemoveAll(x=>x.app==app && (x.op=="launch" || x.op=="direct"));
    }
    void ToggleSharing() {
        var a=GetSelectedApp();
        if(a==null || a.Adapter!="Browser" || !Managed(a) || !Wire.Id(a.Id)) {
            MessageBox.Show(this,"请先选择可管理的浏览器。");return;
        }
        if(RunningForPlan(a)){MessageBox.Show(this,"请先正常退出该浏览器，包括后台进程。");return;}
        bool next=!SharesProfile(a);
        if(!ConfirmLocal(a.Name+"\n"+(next?
           "让箩筐直连启动使用专用代理窗口的资料？已登录网站可能通过直连访问。旧直连资料保留，不合并。":
           "恢复使用独立的直连资料？原代理窗口资料保持不变。")+
           "\n普通启动仍使用浏览器默认资料。切换将撤销待用的代理和直连启动授权。")) return;
        if(RunningForPlan(a) || !apps.Contains(a) || !Managed(a)) return;
        SetSharing(a,next);
        feedback.Text=next?"直连与代理共用专用资料":"已恢复独立直连资料";
    }
}

internal sealed class NetworkSample {
    [DllImport("iphlpapi.dll")]
    static extern uint GetExtendedUdpTable(IntPtr table,ref int size,bool order,int family,int tableClass,uint reserved);
    readonly Dictionary<int,int> tcp=new Dictionary<int,int>(),proxy=new Dictionary<int,int>(),udp=new Dictionary<int,int>();
    bool tcpOk,udpOk;
    static int Count(Dictionary<int,int> d,int pid){int n;return d.TryGetValue(pid,out n)?n:0;}
    static void Add(Dictionary<int,int> d,int pid){d[pid]=Count(d,pid)+1;}
    void Udp(int family,HashSet<int> allowed) {
        int size=0;
        uint rc=GetExtendedUdpTable(IntPtr.Zero,ref size,false,family,1,0);
        if((rc!=122 && rc!=0) || size<4 || size>16777216) throw new IOException();
        int allocated=size;
        var ptr=Marshal.AllocHGlobal(size);
        try {
            if(GetExtendedUdpTable(ptr,ref size,false,family,1,0)!=0)throw new IOException();
            int stride=family==2?12:28;
            int n=Marshal.ReadInt32(ptr);
            if(n<0 || n>(allocated-4)/stride)throw new IOException();
            for(int i=0;i<n;i++){
                int pid=Marshal.ReadInt32(ptr,4+i*stride+stride-4);
                if(allowed.Contains(pid)) Add(udp,pid);
            }
        }finally{Marshal.FreeHGlobal(ptr);}
    }
    internal int? Bound(int pid){return udpOk?(int?)Count(udp,pid):null;}
    internal NetworkSample(IEnumerable<int> ids,ProxyProfile p){
        if(p==null){ // UDP-only observation. TCP is read once for both local ports.
            try{var scope=new HashSet<int>(ids);Udp(2,scope);Udp(23,scope);udpOk=true;}catch{udpOk=false;}
            return;
        }
        var allowed=new HashSet<int>(ids);
        if(allowed.Count==0)return;
        try {
            IPAddress address;
            bool numeric=IPAddress.TryParse(p.Host,out address);
            foreach(var c in PackagedProxy.Connections(allowed)){
                Add(tcp,c.Pid);
                if(p.Type!="DIRECT" && c.Port==p.Port &&
                    (numeric?address.Equals(IPAddress.Parse(c.Address)):
                    String.Equals(p.Host,"localhost",StringComparison.OrdinalIgnoreCase) && IPAddress.IsLoopback(IPAddress.Parse(c.Address))))
                    Add(proxy,c.Pid);
            }
            tcpOk=true;
        }catch(Exception){tcpOk=false;}
        try{Udp(2,allowed);Udp(23,allowed);udpOk=true;}catch(Exception){udpOk=false;}
    }
    internal object For(int pid,ProxyProfile p){
        IPAddress addr;
        bool comparable=p.Type!="DIRECT" && (IPAddress.TryParse(p.Host,out addr) || String.Equals(p.Host,"localhost",StringComparison.OrdinalIgnoreCase));
        return new {tcpEstablished=tcpOk?(int?)Count(tcp,pid):null,
            tcpToProxy=tcpOk && comparable?(int?)Count(proxy,pid):null,
            udpBound=udpOk?(int?)Count(udp,pid):null,udpTraffic="unknown",actualRoute="unknown"};
    }
    internal bool TcpAvailable {get{return tcpOk;}}
    internal string Finding(int pid) {
        if(tcpOk && Count(proxy,pid)>0) return "proxy_endpoint_seen";
        if(tcpOk && Count(tcp,pid)>0) return "other_tcp_seen";
        if(udpOk && Count(udp,pid)>0) return "udp_bound";
        return tcpOk && udpOk?"no_live_socket_seen":"incomplete";
    }
    internal string Summary(int pid,ProxyProfile p){
        IPAddress ip;
        bool compare=p.Type!="DIRECT" && (IPAddress.TryParse(p.Host,out ip) || String.Equals(p.Host,"localhost",StringComparison.OrdinalIgnoreCase));
        return (Finding(pid)=="proxy_endpoint_seen"?"    ★ 观察到代理连接":Finding(pid)=="other_tcp_seen"?"    ● 观察到其他连接":"")+"    TCP 已连接 "+(tcpOk?Count(tcp,pid).ToString():"未知")+
           "    其中代理端点 "+(tcpOk && compare?Count(proxy,pid).ToString():"未知")+
           "    UDP 已绑定 "+(udpOk?Count(udp,pid).ToString():"未知");
    }
}
