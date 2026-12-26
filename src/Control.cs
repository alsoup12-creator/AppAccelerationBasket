using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Net;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed partial class BasketForm {
    string checkedLine, checkedAt;
    bool handshake; Stopwatch checkedAge;
    static string LineKey(ProxyProfile p) { return p.Type+"|"+p.Host+"|"+p.Port; }
    void RecordCheck(ProxyProfile p,bool success) {
        checkedAge=Stopwatch.StartNew(); checkedLine=LineKey(p); checkedAt=DateTime.UtcNow.ToString("o"); handshake=success;
    }
    void StartTracked(BasketApp app,ProxyProfile p) {
        LaunchDedicated(app,p);
        RememberBirth(app.Id);
        launchedModes[app.Id]="Special";
    }
    bool Eligible(BasketApp a) {
        if(a==null || a.ManualOnly || !a.Enabled || !Wire.Id(a.Id) || !String.IsNullOrEmpty(a.Arguments) ||
           apps.Count(x=>x.Id==a.Id)!=1 || !String.Equals(Path.GetDirectoryName(a.Path),a.WorkingDirectory,StringComparison.OrdinalIgnoreCase)) return false;
#if FIXTURE
        return a.Adapter=="Generic" && (a.Path==Path.Combine(Application.StartupPath,"GameLauncher.exe") || a.Path==Path.Combine(Application.StartupPath,"NormalFixture.exe") || a.Path==Path.Combine(Application.StartupPath,"DirectFixture.exe"));
#else
        if(!Managed(a) || !Path.IsPathRooted(a.Path)) return false;
        string[] allow;
        if(a.Adapter=="Generic") allow=new[]{@"VideoLAN\VLC\vlc.exe",@"7-Zip\7zFM.exe",@"Notepad++\notepad++.exe",@"Mozilla Firefox\firefox.exe",@"SumatraPDF\SumatraPDF.exe"};
        else if(a.Adapter=="Browser") allow=new[]{@"Google\Chrome\Application\chrome.exe",@"Microsoft\Edge\Application\msedge.exe",@"BraveSoftware\Brave-Browser\Application\brave.exe",@"Vivaldi\Application\vivaldi.exe"};
        else return false;
        foreach(var folder in new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86})
            foreach(string file in allow)
                if(!String.IsNullOrWhiteSpace(Environment.GetFolderPath(folder)) && String.Equals(a.Path,Path.Combine(Environment.GetFolderPath(folder),file),StringComparison.OrdinalIgnoreCase)) return File.Exists(a.Path);
        return false;
#endif
    }
    string Binding(BasketApp a) { return Wire.Json.Serialize(new {a,proxy=GetProxy(true)}); }
    bool Ready(ProxyProfile p) {
        return (p.Host=="127.0.0.1" || p.Host=="::1") && p.Port>0 &&
            checkedLine==LineKey(p) && handshake && checkedAge.ElapsedMilliseconds<300000;
    }
    static bool WithinGrant(long ms) { return ms>=0 && ms<60000; }
    bool Armed(BasketApp a) {
        Prune();
        return permits.Any(x=>x.op=="launch" && x.app==a);
    }
    void Revoke() { permits.RemoveAll(x=>x.op=="launch"); }
    bool Audit(string action,string id,string key) {
        try {
            Directory.CreateDirectory(stateDirectory);
            if(action.StartsWith("denied-",StringComparison.Ordinal)) id="unverified";
            if(Wire.Id(key)) {
                using(var hash=System.Security.Cryptography.SHA256.Create())
                    key="ref-"+BitConverter.ToString(hash.ComputeHash(Wire.Utf8.GetBytes(key)),0,8).Replace("-","");
            }
            File.AppendAllText(Path.Combine(stateDirectory,"ai-audit.log"),DateTime.UtcNow.ToString("o")+" "+action+" "+id+" "+key+Environment.NewLine);
            return true;
        } catch { return false; }
    }
    void Grant(BasketApp a) { Allow(a,"launch"); }
    internal void EnableControl() {
        if(new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)) {
            RecoveryMenu(appList.ContextMenuStrip=new ContextMenuStrip()); if(!stateBlocked) feedback.Text="管理员模式下 AI 控制已禁用"; return;
        }
        var menu=appList.ContextMenuStrip=new ContextMenuStrip();
        AddManagementMenu(menu); RecoveryMenu(menu); TaskMenu(menu);
        for(int i=0;i<4;i++) new Thread(Serve){IsBackground=true}.Start();
    }
    string ExecuteControl(string[] a) {
        if(!Wire.Valid(a)) return Wire.Result("invalid_arguments");
        if(stateBlocked && a[0]!="status" && a[0]!="capabilities") return Wire.Result("load_failed"); var p=GetProxy(false);
        Prune();
        switch(a[0]) {
            case "engine-status": case "engine-select": return LaneCommand(a);
            case "session": case "batch-preview": case "batch-apply": return TaskControl(a);
            case "status": return Wire.Result("ok",new {version="0.1.25",pid=Process.GetCurrentProcess().Id,apps=stateBlocked?(int?)null:apps.Count,loadShape,loadError,retryRequired=stateBlocked,launchInProgress,networkSwitchInProgress,sessionActive=proxySession.Active,networkWrite=false});
            case "diagnose":
                bool current=checkedLine==LineKey(p);
                return Wire.Result("ok",new {protocol=p.Type,port=p.Port,local=IsLoopback(p.Host),target=probeHost,targetPort=443,httpsCheck=LatestHttps(p),proxyPortState=current?portStatus:"unknown",actualRoute="unknown",lastHandshake=current?(handshake?"passed":"failed"):"unknown",utc=current?checkedAt:null,activeProbe=false,readyForApproval=Ready(p)});
            case "apps":
                return Wire.Result("ok",apps.Select(Entry).ToArray());
            case "plan": return Plan(a[1],a[2]);
            case "evidence":
            case "tree":
                LaunchTree t;
                if(!apps.Any(x=>x.Id==a[1])) return Wire.Result("unknown_app");
                if(!trees.TryGetValue(a[1],out t)) return Wire.Result("not_tracked");
                                string authorized;
                bool reviewedOnly=!routeJobs.TryGetValue(a[1],out authorized) || authorized!=t.Id;
                if(reviewedOnly && !t.Reviewed)return Wire.Result("not_authorized");
                if(a[0]=="tree") return Wire.Result("ok",t.Snapshot(false,reviewedOnly));
                return Wire.Result("ok",new {observed=t.Snapshot(!revoked.Contains(t.Id),reviewedOnly),sampleUtc=DateTime.UtcNow.ToString("o"),
                    requested=t.Profile.Type=="DIRECT"?"direct":"proxy",revoked=revoked.Contains(t.Id),
                    inferred=new[]{"descendants_may_inherit","loaded_network_library_may_be_unused"},
                    unknown=new[]{"per_process_environment","actual_route","destinations","udp","external_helpers"}});
            default: return Management(a);
        }
    }
    readonly System.Collections.Generic.Dictionary<string,string> routeJobs=new System.Collections.Generic.Dictionary<string,string>();
    readonly System.Collections.Generic.HashSet<string> revoked=new System.Collections.Generic.HashSet<string>();
    bool RunningForPlan(BasketApp app) {
        if(HasTree(app) || IsTrackedLaunchRunning(app)) return true;
#if FIXTURE
        return false;
#else
        return IsAppRunning(app);
#endif
    }
    string Plan(string id,string mode) {
        var a=apps.FirstOrDefault(x=>x.Id==id);
        if(a==null || !Eligible(a)) return Wire.Result("not_supported");
        bool running=RunningForPlan(a);
        string op=mode=="proxy"?"launch":"direct";
        bool approved=permits.Any(x=>x.op==op && x.app==a);
        bool ready=mode=="direct" || Ready(GetProxy(false));
        LaunchTree previous; string job; object observed=null; if(routeJobs.TryGetValue(id,out job) && trees.TryGetValue(id,out previous) && previous.Id==job) observed=previous.Snapshot(!revoked.Contains(previous.Id)); return Wire.Result("ok",new {id,mode,observed,sharedBrowserProfile=SharesProfile(a),decision="launch_root_only",independentLauncher="unknown",externalServices="excluded",actualTraffic="unknown",applyCommand=op,requiresRestart=running,approved,
            state=running?"restart_required":!ready?"manual_test_required":!approved?"approval_required":"ready",
            proxy=mode=="proxy"?ProxyInfo(GetProxy(false)):null,exceptions=mode=="proxy"?a.Lan:null,
            mechanism=a.Adapter=="Browser"?"environment_and_browser_flags":"environment_only",
            scope="next_root_and_inheriting_descendants",systemChange=false,liveMutation=false});
    }
    void StartDirect(BasketApp a) {
        var tree=new LaunchTree(new ProxyProfile{Type="DIRECT",Host="",Port=0},"");
        tree.Health="请求直连，路径未验证";
        try {
            string args="";
            if(a.Adapter=="Browser") {
                string dir=BrowserFolder(a,true);
                Directory.CreateDirectory(dir);
                args="--user-data-dir="+Quote(dir)+" --no-proxy-server";
            }
            tree.Root=PackagedProxy.LaunchVerified(a.Path,args,null,null,tree.Id,true,tree.Id,"",a.WorkingDirectory);
        } catch { tree.Dispose(); throw; }
        LaunchTree previous;
        if(trees.TryGetValue(a.Id,out previous)) previous.Dispose();
        trees[a.Id]=tree; launchedProcessIds[a.Id]=tree.Root; RememberBirth(a.Id); launchedModes[a.Id]="Direct";
    }
    void Serve() {
        var acl=new PipeSecurity();
        acl.SetAccessRuleProtection(true,false);
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),PipeAccessRights.FullControl,AccessControlType.Deny));
        acl.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User,PipeAccessRights.FullControl,AccessControlType.Allow));
        while(!IsDisposed) {
            try {
                using(var pipe=new NamedPipeServerStream(Wire.Pipe,PipeDirection.InOut,4,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,4096,4096,acl)) {
                    pipe.WaitForConnection();
                    using(var deadline=new System.Threading.Timer(delegate { try { pipe.Dispose(); } catch {} },null,4500,Timeout.Infinite)) {
                        string[] a;
                        try { a=Wire.Json.Deserialize<string[]>(Wire.Receive(pipe,1024)); }
                        catch { Wire.Send(pipe,Wire.Result("invalid_frame")); continue; }
                        if(!Wire.Valid(a)) { Wire.Send(pipe,Wire.Result("invalid_arguments")); continue; }
                        int pending=1;
                        var reply=new TaskCompletionSource<string>();
                        var elapsed=Stopwatch.StartNew();
                        BeginInvoke((Action)delegate {
                            if(Interlocked.Exchange(ref pending,0)==0 || elapsed.ElapsedMilliseconds>=2000) { reply.TrySetResult(Wire.Result("timeout")); return; }
                            try { reply.TrySetResult(ExecuteControl(a)); }
                            catch { reply.TrySetResult(Wire.Result(Wire.WriteOp(a[0])?"outcome_unknown":"unavailable")); }
                        });
                        if(!reply.Task.Wait(2000)) {
                            bool queued=Interlocked.Exchange(ref pending,0)==1;
                            Wire.Send(pipe,Wire.Result(!queued && Wire.WriteOp(a[0])?"outcome_unknown":"timeout"));
                        } else Wire.Send(pipe,reply.Task.Result);
                    }
                }
            } catch { Thread.Sleep(50); }
        }
    }
}