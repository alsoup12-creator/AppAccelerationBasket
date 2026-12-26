using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Diagnostics;
using System.Threading;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Windows.Forms;

internal sealed class LiveEngine : IDisposable {
    [DllImport("kernel32.dll")] static extern SafeFileHandle CreateJobObject(IntPtr sa,string name);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(SafeFileHandle job,int kind,byte[] info,int size);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(SafeFileHandle job,IntPtr process);
    SafeFileHandle job;
    Process child;
    readonly string secret=Guid.NewGuid().ToString("N");
    string workDir;
    int api;
    internal static bool VeeeReady(){
        string expected=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Programs\Veee\resources\libs\win\Veee.exe");
        bool found=false;
        foreach(var proc in Process.GetProcessesByName("Veee")){
            using(proc){
                try{
                    if(PackagedProxy.OwnsListener(proc.Id,15236) && PackagedProxy.OwnsListener(proc.Id,15235) &&
                       String.Equals(proc.MainModule.FileName,expected,StringComparison.OrdinalIgnoreCase) && !proc.HasExited)found=true;
                }catch{}
            }
        }
        return found;
    }
    internal int Port;
    internal bool Alive { get {return child!=null && !child.HasExited;} }
    static int FreePort(){
        var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        try{return ((IPEndPoint)listener.LocalEndpoint).Port;}finally{listener.Stop();}
    }
    bool OwnsPorts(){
        return Alive && PackagedProxy.OwnsListener(child.Id,api) && PackagedProxy.OwnsListener(child.Id,Port);
    }
    internal void Start(string image,int http,int socks){
        string exe=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"Clash Verge\verge-mihomo.exe");
        using(var file=File.OpenRead(exe))
        using(var sha=System.Security.Cryptography.SHA256.Create()){
            if(BitConverter.ToString(sha.ComputeHash(file)).Replace("-","")!="98986B574E41F92B22ED65AA42A61AD8CADF886CC7B3F76B722CD73A3A52D878")
                throw new InvalidDataException();
        }
        Port=FreePort(); do {api=FreePort();}while(api==Port);
        string dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"Basket-"+Guid.NewGuid().ToString("N"))).FullName;
        workDir=dir;
        string cfg=Path.Combine(dir,"config.yaml");
        string rule="PROCESS-PATH,"+image;
#if HOT_TEST
        rule="AND,((DOMAIN,basket.test),("+rule+"))";
#endif
        try {
            File.WriteAllText(cfg,@"mode: rule
log-level: silent
allow-lan: false
bind-address: 127.0.0.1
ipv6: false
find-process-mode: always
tun: {enable: false}
dns: {enable: false}
profile: {store-selected: false}
mixed-port: "+Port+@"
external-controller: 127.0.0.1:"+api+@"
secret: '"+secret+@"'
proxies:
  - {name: BasketHttp, type: http, server: 127.0.0.1, port: "+http+@"}
  - {name: BasketSocks, type: socks5, server: 127.0.0.1, port: "+socks+@", udp: false}
proxy-groups:
  - {name: BasketLane, type: select, proxies: [BasketHttp, BasketSocks]}
rules:
  - '"+rule.Replace("'","''")+@",BasketLane'
  - MATCH,REJECT
",Wire.Utf8);
            job=CreateJobObject(IntPtr.Zero,null);
            var info=new byte[144]; // x64 extended limits, KILL_ON_JOB_CLOSE
            info[17]=0x20;
            if(job.IsInvalid || !SetInformationJobObject(job,9,info,info.Length))throw new IOException();
            child=Process.Start(new ProcessStartInfo(exe,"-d \""+dir+"\" -f \""+cfg+"\""){
                WorkingDirectory=dir,UseShellExecute=false,CreateNoWindow=true});
            if(!AssignProcessToJobObject(job,child.Handle))throw new IOException();
            for(int i=0;i<60 && Alive;i++){
                if(OwnsPorts() && Read()=="http")return;
                Thread.Sleep(50);
            }
            throw new IOException();
        } finally {File.Delete(cfg);}
    }
    HttpWebResponse Request(string lane){
        if(!OwnsPorts())throw new IOException();
#if !HOT_TEST
        if(lane!=null && !VeeeReady())throw new IOException();
#endif
        var r=(HttpWebRequest)WebRequest.Create("http://127.0.0.1:"+api+"/proxies/BasketLane");
        r.Proxy=null;r.AllowAutoRedirect=false;r.KeepAlive=false;r.Timeout=r.ReadWriteTimeout=800;
        r.Headers["Authorization"]="Bearer "+secret;
        if(lane!=null){
            if(lane!="http" && lane!="socks")throw new ArgumentException();
            var bytes=Wire.Utf8.GetBytes(Wire.Json.Serialize(new {name=lane=="http"?"BasketHttp":"BasketSocks"}));
            r.Method="PUT";r.ContentType="application/json";r.ContentLength=bytes.Length;
            using(var stream=r.GetRequestStream())stream.Write(bytes,0,bytes.Length);
        }
        return (HttpWebResponse)r.GetResponse();
    }
    internal string Read(){
        using(var response=Request(null))
        using(var reader=new StreamReader(response.GetResponseStream())){
            string now=(string)Wire.Json.Deserialize<Dictionary<string,object>>(reader.ReadToEnd())["now"];
            if(now=="BasketHttp")return "http";
            if(now=="BasketSocks")return "socks";
            throw new InvalidDataException();
        }
    }
    internal void Select(string lane){
        using(var response=Request(lane))if(response.StatusCode!=HttpStatusCode.NoContent)throw new IOException();
        if(Read()!=lane)throw new IOException();
    }
    public void Dispose(){
        if(job!=null)job.Dispose();
        if(child!=null){
            try{if(!child.WaitForExit(500))child.Kill();}catch{}
            child.Dispose();child=null;
        }
        if(workDir!=null){
            try{
                if((File.GetAttributes(workDir)&FileAttributes.ReparsePoint)==0){
                    File.Delete(Path.Combine(workDir,"config.yaml"));
                    File.Delete(Path.Combine(workDir,"cache.db"));
                    Directory.Delete(workDir,false);
                }
            }catch{}
            workDir=null;
        }
    }
}

internal sealed partial class BasketForm {
    LiveEngine laneEngine;
    BasketApp laneApp;
    string laneTree,laneGrant;
    Stopwatch laneClock;
    bool pendingRestore;
    void StopLane(){
        if(laneEngine!=null)laneEngine.Dispose();
        laneEngine=null;laneApp=null;laneGrant=null;pendingRestore=false;
    }
    void EndLaneGrant(){
        if(laneEngine==null || (laneGrant==null && !pendingRestore))return;
        laneGrant=null;
        pendingRestore=true;
        try {
            laneEngine.Select("http");pendingRestore=false;
            feedback.Text="切换授权已结束，已回读 HTTP";
            Audit("engine-restored",laneApp.Id,"-");
        } catch {feedback.Text="已撤销授权，恢复 HTTP 未确认，请关闭专用浏览器"; }
    }
    void CheckLane(){ CheckLane(laneClock==null?0:laneClock.ElapsedMilliseconds); }
    void CheckLane(long elapsed){
        if(laneEngine==null)return;
        LaunchTree tree;
        if(!laneEngine.Alive || !trees.TryGetValue(laneApp.Id,out tree) || tree.Id!=laneTree || !HasTree(laneApp)){
            StopLane();feedback.Text="专用线路已停止";return;
        }
        #if !HOT_TEST
        if(!LiveEngine.VeeeReady()){
            StopLane();feedback.Text="Veee 端口变化，专用代理已停止，请重新启动浏览器";return;
        }
#endif
        if(pendingRestore || (laneGrant!=null && (elapsed>=600000 || !laneApp.Enabled || stateBlocked)))
            EndLaneGrant();
    }
    void OpenLane(){
        CheckLane();
        var app=GetSelectedApp();
        if(laneEngine!=null){feedback.Text="已有可切换线路的浏览器";return;}
        if(!Eligible(app) || app.Adapter!="Browser"){feedback.Text="请选择标准安装且已启用的受支持浏览器";return;}
        if(RunningForPlan(app)){feedback.Text="请先自行关闭该浏览器再启动";return;}
        if(MessageBox.Show(this,app.Name+"\n使用原有专用资料启动，默认 HTTP 15236。允许本机同一用户的 AI 在 10 分钟内切换至 SOCKS5 15235 或切回，仅影响经代理的新连接。仅适配已核对的本机 Veee 安装。\n到期尝试恢复 HTTP，退出箩筐会停止专用代理。继续吗？","线路切换授权",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        if(!Eligible(app) || RunningForPlan(app))return;
        if(!LiveEngine.VeeeReady()){feedback.Text="未确认 Veee 同时监听 15236 和 15235，未启动";return;}
        try { BeginLane(app,15236,15235); }
        catch {feedback.Text="启动失败，请检查引擎版本、端口与浏览器状态"; }
    }
    void BeginLane(BasketApp app,int http,int socks){
        if(laneEngine!=null)throw new InvalidOperationException();
        var engine=new LiveEngine();
        try {
            engine.Start(app.Path,http,socks);
            if(!Audit("engine-start",app.Id,"-"))throw new IOException();
            StartTracked(app,new ProxyProfile{Type="HTTP",Host="127.0.0.1",Port=engine.Port});
            laneTree=trees[app.Id].Id;laneApp=app;laneClock=Stopwatch.StartNew();
            laneGrant=Guid.NewGuid().ToString("N");laneEngine=engine;
            feedback.Text="HTTP · 允许切换至 "+DateTime.Now.AddMinutes(10).ToString("HH:mm:ss");
        } catch {engine.Dispose();throw;}
    }
    string LaneCommand(string[] a){
        CheckLane();
        if(laneEngine==null || laneApp.Id!=a[1])return Wire.Result("no_engine");
        bool write=a[0]=="engine-select";
        try {
            if(write){
                if(reviewing || !Enabled || launchInProgress || networkSwitchInProgress || loading)return Wire.Result("busy");
                if(laneGrant==null || laneGrant!=a[2]){
                    Audit("denied-engine",a[1],a[2]);return Wire.Result("not_authorized");
                }
                if(!Audit("engine-select-"+a[3],a[1],laneGrant))return Wire.Result("audit_failed");
                laneEngine.Select(a[3]);feedback.Text="专用浏览器 · "+a[3]+" · 仅后续连接";
            }
            string now=laneEngine.Read();
            if(write && now!=a[3])throw new IOException();
            return Wire.Result("ok",new {id=a[1],treeId=laneTree,lane=now,approval=laneGrant,
                remainingSeconds=laneGrant==null?0:Math.Max(0,600-laneClock.ElapsedMilliseconds/1000),pendingRestore});
        } catch {
            if(write)EndLaneGrant();
            return Wire.Result("engine_unconfirmed");
        }
    }
}
