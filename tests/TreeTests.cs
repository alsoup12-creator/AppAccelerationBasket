using System;
using System.IO;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;

internal static class TreeTests {
    static void Check(bool value,string text) { if(!value) throw new Exception(text); Console.WriteLine("PASS "+text); }
    static T Field<T>(object form,string name) { return (T)typeof(BasketForm).GetField(name,BindingFlags.NonPublic|BindingFlags.Instance).GetValue(form); }
    static void Click(Button b) { typeof(Button).GetMethod("OnClick",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(b,new object[]{EventArgs.Empty}); }
    static int Port(TcpListener listener) { return ((IPEndPoint)listener.LocalEndpoint).Port; }
    static TcpListener Server(string role) {
        var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        new Thread(delegate() {
            try { while(true) { var accepted=listener.AcceptTcpClient(); new Thread(delegate() { try { using(var client=accepted) using(var stream=client.GetStream()) {
                stream.ReadTimeout=4000;
                string line=new StreamReader(stream).ReadLine();
                if(line==null) return;
                if(line=="") { var hold=client.Client; while(!hold.Poll(100000,SelectMode.SelectRead)) Thread.Sleep(50); return; }
                Console.WriteLine(role+" "+line);
                var data=Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: "+role.Length+"\r\nConnection: close\r\n\r\n"+role);
                stream.Write(data,0,data.Length);
            }} catch {} }){IsBackground=true}.Start(); }} catch {}
        }){IsBackground=true}.Start();
        return listener;
    }
    static string Curl(string address,string port) {
        var si=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"curl.exe"),"-q -sS -m 4 --resolve "+address+":"+port+":127.0.0.1 http://"+address+":"+port+"/tree"){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true
        };
        using(var p=Process.Start(si)) return p.StandardOutput.ReadToEnd();
    }
    static int Fixture(string[] args) {
        int generation=int.Parse(args[0]);
        if(generation==-2) {
            File.WriteAllText("normal.txt",Environment.GetEnvironmentVariable("HTTP_PROXY")??"none");
            return 0;
        }
        if(generation<2 && generation>=0)
            Process.Start(new ProcessStartInfo(Application.ExecutablePath,(generation+1)+" "+args[1]+" "+args[2]){UseShellExecute=false,CreateNoWindow=true});
        string proxy=Environment.GetEnvironmentVariable("HTTP_PROXY");
        string result=generation<0 ? (proxy??"none") :
            proxy+" "+Environment.GetEnvironmentVariable("NODE_USE_ENV_PROXY")+" "+Curl("192.168.91.23",args[2])+" "+Curl("192.168.91.24",args[2])+" "+Curl("127.0.0.1",args[2]);
        using(var socket=new TcpClient("127.0.0.1",int.Parse(args[1]))) {
            socket.GetStream().WriteByte(10);
            File.WriteAllText(args[0]+".txt",result);
            for(int i=0;i<150 && !(generation==0 && File.Exists("exit-root")) && !File.Exists(generation<0?"unrelated-done":"done");i++) Thread.Sleep(100);
        }
        return 0;
    }
    [STAThread] static int Main(string[] args) {
        if(args.Length>0) return Fixture(args);
        string directory=Path.Combine(Path.GetTempPath(),"BasketTree-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        foreach(string name in new[]{"HTTP_PROXY","HTTPS_PROXY","ALL_PROXY","NO_PROXY"}) Environment.SetEnvironmentVariable(name,null); var proxy=Server("PROXY"); var direct=Server("DIRECT");
        try {

            var session=new SystemProxySession(Path.Combine(directory,"lease.json"),()=>new ProxySnapshot {Flags=1},f=>{throw new Exception("unexpected write");},(k,v)=>{});
            var exe=Path.Combine(directory,"TreeFixture.exe");
            File.Copy(Application.ExecutablePath,exe);
            string ports=Port(proxy)+" "+Port(direct);
            var app=new BasketApp {Id="fixture",Name="TreeFixture",Path=exe,WorkingDirectory=directory,Arguments="0 "+ports,Adapter="Generic",Enabled=true,Lan="192.168.91.24"};
            using(var form=new BasketForm(directory,session,(k,v)=>Console.WriteLine(k))) {
                form.Opacity=0; form.ShowInTaskbar=false; form.Show();
                Field<NumericUpDown>(form,"portBox").Value=Port(proxy);
                Field<List<BasketApp>>(form,"apps").Add(app);
                Action<string,object[]> call=(method,values)=>typeof(BasketForm).GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(form,values);
                call("RebuildList",null); call("SelectApp",new object[]{app}); call("RefreshEverything",null);
                var start=Field<Button>(form,"launchButton");
                Check(start.Enabled,"dedicated button enabled");
                Click(start);
                var tree=Field<Dictionary<string,LaunchTree>>(form,"trees")[app.Id];
                var independent=Process.Start(new ProcessStartInfo(exe,"-1 "+ports){UseShellExecute=false,WorkingDirectory=directory,CreateNoWindow=true});
                for(int i=0;i<100 && Directory.GetFiles(directory,"*.txt").Length<4;i++)Thread.Sleep(100);
                foreach(int i in new[]{0,1,2,-1}) {
                    string result=File.ReadAllText(Path.Combine(directory,i+".txt"));
                    if(i>=0) Console.WriteLine(result); Check(result==(i<0 ? Environment.GetEnvironmentVariable("HTTP_PROXY")??"none" : "http://127.0.0.1:"+Port(proxy)+" 1 PROXY DIRECT DIRECT"),"generation "+i+" routing");
                }
                var ids=tree.Members();
                Check(ids.Count(pid=>Process.GetProcessById(pid).ProcessName=="TreeFixture")==3 && !ids.Contains(independent.Id),"job isolation");
                Check(AppGroup.GameNames("GTA V","Launcher.exe").Contains("GTA5_Enhanced") &&
                    !AppGroup.GameNames("GTA V","Launcher.exe").Contains("GTA5_BE") &&
                    AppGroup.GameNames("MapleStory","Steam.exe").Contains("MapleStory") &&
                    AppGroup.GameNames("Steam","Steam.exe").Contains("GTA5") && AppGroup.GameNames("Other","Other.exe").Length==0,"game and platform candidate filters");
                call("CheckTrees",null);
                for(int i=0;i<60 && tree.Group.Current.Hits<3;i++){Thread.Sleep(50);if(i%10==9)call("CheckTrees",null);}
                var auto=tree.Group.Current;
                Console.WriteLine(auto.Status+" "+auto.Details);
                Check(auto.Count==3 && auto.Hits==3 && auto.Candidate==null && auto.Details.Contains("已连代理"),"automatic root and two generations, independent process excluded");
                call("RefreshEverything",null);
                var item=Field<ListView>(form,"appList").Items.Cast<ListViewItem>().First(x=>x.Tag==app);
                Check(item.SubItems[2].Text.Contains("3 个进程") && item.ToolTipText.Contains("已连代理"),"group count and tooltip on main list");
                var externalFile=Path.Combine(directory,Path.GetFileName(directory)+".exe");
                File.Copy(Application.ExecutablePath,externalFile);
                using(var external=Process.Start(new ProcessStartInfo(externalFile,"-3 "+ports){UseShellExecute=false,WorkingDirectory=directory,CreateNoWindow=true})){
                    for(int i=0;i<60 && !File.Exists(Path.Combine(directory,"-3.txt"));i++)Thread.Sleep(50);
                    tree.Group.Refresh();
                    var pending=tree.Group.Current.Candidate;
                    Check(pending!=null && pending.Pid==external.Id && tree.Group.Current.Count==3,"external game stays pending");
                    var stale=new LaunchTree.Candidate{Pid=pending.Pid,Birth=pending.Birth-1,Image=pending.Image};
                    Check(!tree.Group.Include(stale),"stale identity rejected");
                    tree.Group.Refresh();
                    Check(tree.Group.Include(pending) && tree.Group.Current.Count==4 && tree.Group.Current.Details.Contains("手动关联"),"confirmation joins observation group");
                    Check(!tree.Members().Contains(external.Id) && !tree.Reviewed && !tree.Group.Include(pending),"no job or AI scope expansion");
                }
                var snapshot=tree.Describe(); Console.WriteLine(snapshot);
                Check(snapshot.Contains("仅显示本次进程组") && snapshot.Contains("其中代理端点 1") && tree.Members().Count>=3,"job-only diagnostics");
                Field<Dictionary<string,long>>(form,"births")[app.Id]=0;
                Check(!(bool)typeof(BasketForm).GetMethod("IsTrackedLaunchRunning",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(form,new object[]{app}),"PID reuse rejected");
                File.WriteAllText(Path.Combine(directory,"unrelated-done"),""); independent.WaitForExit(2000);
                for(int i=0;i<30;i++){tree.Group.Refresh();if(tree.Group.Current.Count==3)break;Thread.Sleep(100);}
                Check(tree.Group.Current.Count==3,"external game removed on exit");
                proxy.Stop(); Thread.Sleep(500);tree.NextCheck=DateTime.MinValue;call("CheckTrees",null);
                for(int i=0;i<60 && tree.Checking;i++) Thread.Sleep(100);
                Console.WriteLine(tree.Health+" "+tree.Checking);Check(tree.Health.Contains("不可达"),"failed proxy warning");
                foreach(string invalid in new[]{"*","8.8.8.8","192.168.0.0/16","10.1.2.3;*"}) {
                    try { LaunchTree.Validate(invalid);throw new Exception("invalid exception accepted"); } catch(ArgumentException) {}
                }
                File.WriteAllText(Path.Combine(directory,"exit-root"),"");
                for(int i=0;i<40 && tree.Members().Contains(tree.Root);i++) Thread.Sleep(50);
                Check(!tree.Members().Contains(tree.Root) && LaunchTree.ReadJob(tree.Id).Count>=2,"surviving descendants after root exit");
                tree.Group.Refresh();
                Check(tree.Group.Current.Count==2 && !tree.Group.Current.Details.Contains("（主程序）"),"children remain grouped after root exit");
                string normal=Path.Combine(directory,"NormalFixture.exe");
                File.Copy(Application.ExecutablePath,normal);
                var second=new BasketApp {Id="normal",Name="NormalFixture",Path=normal,WorkingDirectory=directory,Arguments="-2",Adapter="Generic",Enabled=true};
                Field<List<BasketApp>>(form,"apps").Add(second);
                call("RebuildList",null); call("SelectApp",new object[]{second}); call("RefreshEverything",null);
                Click(Field<Button>(form,"normalLaunchButton"));
                string normalFile=Path.Combine(directory,"normal.txt");
                for(int i=0;i<300 && !File.Exists(normalFile);i++) { Application.DoEvents();Thread.Sleep(50); }
                Check(File.ReadAllText(normalFile)==(Environment.GetEnvironmentVariable("HTTP_PROXY")??"none"),"normal launch unchanged");

                form.Close();
            }
            return 0;
        } catch(Exception e) { Console.Error.WriteLine(e); return 1; }
        finally { File.WriteAllText(Path.Combine(directory,"unrelated-done"),"");File.WriteAllText(Path.Combine(directory,"done"),"");direct.Stop();proxy.Stop(); }
    }
}
