using System;
using System.IO;
using System.Windows.Forms;
using System.Threading;
using System.Net;
using System.Net.Sockets;
using System.Text;

internal sealed partial class BasketForm {
    [STAThread]
    internal static void FixtureMain(string[] args) {
        string root=Application.StartupPath;
        string stop=Path.Combine(root,"stop");
        if(args.Length==0 || args[0]=="child") {
            string image=Path.GetFileName(Application.ExecutablePath);
            if(image!="DirectFixture.exe" && image!="NormalFixture.exe") {
                string target=File.ReadAllText(Path.Combine(root,"mockproxy"));
                if(Environment.GetEnvironmentVariable("HTTP_PROXY")!="http://127.0.0.1:"+target) return;
                if(image!="GameHelper.exe") {
                    var next=Path.Combine(root,image=="GameMain.exe"?"GameHelper.exe":"GameMain.exe");
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(next){UseShellExecute=false});
                } else {
                    using(var udp=new UdpClient(new IPEndPoint(IPAddress.Loopback,0)))
                    using(var client=new TcpClient("127.0.0.1",UInt16.Parse(target))) {
                        var io=client.GetStream();
                        var request=Encoding.ASCII.GetBytes("GET http://game.invalid/asset HTTP/1.1\r\nHost: game.invalid\r\n\r\n");
                        io.Write(request,0,request.Length);
                        if(io.ReadByte()==42) File.WriteAllText(Path.Combine(root,"helper-ok"),"inherited");
                        for(int n=0;n<300 && !File.Exists(stop);n++) Thread.Sleep(100);
                    }
                }
            }
            if(Path.GetFileName(Application.ExecutablePath)=="DirectFixture.exe") {
                if(Environment.GetEnvironmentVariable("HTTP_PROXY")!=null || Environment.GetEnvironmentVariable("NO_PROXY")!="*") return;
                if(args.Length==0) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Application.ExecutablePath,"child"){UseShellExecute=false});
                else {
                    int port=UInt16.Parse(File.ReadAllText(Path.Combine(root,"port")));
                    var si=new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"curl.exe"),"-q -sS --max-time 3 http://127.0.0.1:"+port+"/direct"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
                    using(var p=System.Diagnostics.Process.Start(si)) File.WriteAllText(Path.Combine(root,"child-result"),p.StandardOutput.ReadToEnd());
                }
            }
            for(int i=0;i<950 && !File.Exists(stop);i++) Thread.Sleep(100);
            return;
        }
        string directory=Path.Combine(root,Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var session=new SystemProxySession(Path.Combine(directory,"mock.json"),()=>new ProxySnapshot{Flags=1},f=>{throw new Exception("write");},(k,v)=>{});
        using(var form=new BasketForm(directory,session,(k,v)=>{})) {
            var server=new TcpListener(IPAddress.Loopback,0);
            server.Start();
            ThreadPool.QueueUserWorkItem(delegate {
                try { using(var c=server.AcceptTcpClient()) {
                    var s=c.GetStream(); s.Read(new byte[1024],0,1024);
                    var b=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\n\r\n"); s.Write(b,0,b.Length);
                }} catch {}
            });
            form.portBox.Value=((IPEndPoint)server.LocalEndpoint).Port;
            if(!form.TestSelectedProxy(false)) throw new Exception("mock handshake");
            File.Copy(Application.ExecutablePath,Path.Combine(root,"GameMain.exe"));
            File.Copy(Application.ExecutablePath,Path.Combine(root,"GameHelper.exe"));
            File.WriteAllText(Path.Combine(root,"mockproxy"),form.portBox.Value.ToString());
            ThreadPool.QueueUserWorkItem(delegate {
                try {using(var c=server.AcceptTcpClient()) {
                    var io=c.GetStream(); io.ReadTimeout=3000;
                    using(var reader=new StreamReader(io)) {
                        if(reader.ReadLine()=="GET http://game.invalid/asset HTTP/1.1") io.WriteByte(42);
                        for(int n=0;n<300 && !File.Exists(stop);n++) Thread.Sleep(100);
                    }
                }} catch {} finally {server.Stop();}
            });
            form.refreshTimer.Stop();
            var app=new BasketApp{Id=Guid.NewGuid().ToString("N"),Name="夹具",Adapter="Generic",Path=Path.Combine(root,"GameLauncher.exe"),WorkingDirectory=root,Enabled=true,Arguments=""};
            File.Copy(Application.ExecutablePath,app.Path); form.apps.Add(app);
            var h=form.Handle; var list=form.appList.Handle;
            var normal= form.CreateApp("普通夹具",Path.Combine(root,"NormalFixture.exe"),"",root);
            File.Copy(Application.ExecutablePath,normal.Path);
            form.apps.Add(normal);
            var direct=form.CreateApp("直连夹具",Path.Combine(root,"DirectFixture.exe"),"",root);
            File.Copy(Application.ExecutablePath,direct.Path); form.apps.Add(direct);
            var local=new TcpListener(IPAddress.Loopback,0); local.Start();
            File.WriteAllText(Path.Combine(root,"port"),((IPEndPoint)local.LocalEndpoint).Port.ToString());
            ThreadPool.QueueUserWorkItem(delegate {
                try { using(var c=local.AcceptTcpClient()) {
                    var s=c.GetStream(); var buffer=new byte[1024]; int n=s.Read(buffer,0,buffer.Length);
                    if(!Encoding.ASCII.GetString(buffer,0,n).StartsWith("GET /direct ")) return;
                    var b=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 6\r\nConnection: close\r\n\r\nDIRECT"); s.Write(b,0,b.Length);
                }} catch {} finally {local.Stop();}
            });
            var candidate=form.CreateApp("登记夹具",Path.Combine(root,"CandidateFixture.exe"),"",root);
            File.Copy(Application.ExecutablePath,candidate.Path);
            form.SaveState(); form.RebuildList();
            form.EnableControl();
            if(!WithinGrant(59999) || WithinGrant(60000)) throw new Exception("grant TTL");
            using(var ms=new MemoryStream()) {
                Wire.Send(ms,new string('x',262145)); ms.Position=0;
                if(Wire.Receive(ms,1024)!=Wire.Result("too_large")) throw new Exception("output limit");
            }
            form.Grant(app);
            app.Arguments="changed";
            if(form.Armed(app)) throw new Exception("binding");
            app.Arguments="";
            form.Revoke();
            if(form.Armed(app)) throw new Exception("revoke");
            form.Grant(app);
            if(form.Allow(new BasketApp{Id=Guid.NewGuid().ToString("N"),Path="Codex.exe",Adapter="Codex"},"register")) throw new Exception("protected");
            if(!form.Allow(normal,"disable") || !form.Allow(normal,"normal") || !form.Allow(candidate,"register") || !form.Allow(null,"draft")) throw new Exception("fixture permit");
            form.Allow(app,"revoke"); form.Allow(app,"direct");
            form.Allow(direct,"direct"); form.Allow(direct,"revoke");
            form.SelectApp(direct); form.appList.ContextMenuStrip.Items[2].PerformClick(); if(form.permits.Exists(x=>x.app==direct)) throw new Exception("GUI revoke failed"); form.Allow(direct,"direct"); form.Allow(direct,"revoke");
            form.appList.ContextMenuStrip.Items[1].PerformClick();
            File.WriteAllText(Path.Combine(root,"gui"),form.feedback.Text);
            bool provisioned=false;
            var timer=new System.Windows.Forms.Timer{Interval=50};
            DateTime end=DateTime.UtcNow.AddSeconds(95);
            timer.Tick+=delegate {
                if(File.Exists(Path.Combine(root,"manual-review"))) {
                    File.Delete(Path.Combine(root,"manual-review"));
                    var tree=form.trees[app.Id];
                    var image=tree.AuthorizedImage;
                    var original=form.routeJobs[app.Id];
                    form.routeJobs.Remove(app.Id);
                    tree.AuthorizedImage=null;
                    var allowed=form.ExecuteControl(new[]{"evidence",app.Id});
                    tree.ClearReview();
                    var denied=form.ExecuteControl(new[]{"evidence",app.Id});
                    tree.AuthorizedImage=image;
                    form.routeJobs[app.Id]=original;
                    File.WriteAllText(Path.Combine(root,"manual-done"),(allowed.Contains("reviewed_members") &&
                        allowed.Contains("GameHelper") && !allowed.Contains("conhost") && denied.Contains("not_authorized") &&
                        form.ReviewGroup(app,text=>true)).ToString());
                }
                if(File.Exists(Path.Combine(root,"review-job"))) {
                    File.Delete(Path.Combine(root,"review-job"));
                    bool ok=!form.Reviewable(Path.Combine(root,"GameAntiCheat.exe")) &&
                        !form.ReviewGroup(app,text=>false) && !form.trees[app.Id].Reviewed &&
                        form.ReviewGroup(app,text=>text.Contains("GameMain.exe") && text.Contains("GameHelper.exe") && text.Contains("GameLauncher.exe"));
                    File.WriteAllText(Path.Combine(root,"review-done"),ok.ToString());
                }
                if(File.Exists(Path.Combine(root,"simulate-review"))) {
                    File.Delete(Path.Combine(root,"simulate-review"));
                    form.CommitReviewedProfile(form.GetProxy(false),form.proposal);
                    File.WriteAllText(Path.Combine(root,"simulated"),"");
                }
                if(!provisioned && form.apps.Contains(candidate)) {
                    provisioned=true;
                    foreach(string op in new[]{"select","enable","disable","remove","configure"}) form.Allow(candidate,op);
                }
                if(File.Exists(stop)||DateTime.UtcNow>end) Application.ExitThread();
                if(File.Exists(Path.Combine(root,"pause"))) {
                    File.Delete(Path.Combine(root,"pause"));
                    File.WriteAllText(Path.Combine(root,"paused"),"");
                    Thread.Sleep(3300);
                }
            };
            timer.Start();
            File.WriteAllText(Path.Combine(root,"ready"),directory+Environment.NewLine+Wire.Pipe);
            Application.Run();
        }
    }
}
internal class Fixture {
    [STAThread] static void Main(string[] args) { BasketForm.FixtureMain(args); }
}