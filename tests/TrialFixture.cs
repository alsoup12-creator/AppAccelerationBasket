// Isolated test entry point. This file is never compiled into the application.
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Windows.Forms;

internal sealed partial class BasketForm {
    static readonly string testRoot=Application.StartupPath;
    static string FileAt(string name){return Path.Combine(testRoot,name);}
    static int Port(string name){return UInt16.Parse(File.ReadAllText(FileAt(name)));}
    static void TrialSignal(string name,string value){
        File.WriteAllText(FileAt(name+".new"),value);
        File.Move(FileAt(name+".new"),FileAt(name));
    }
    static TcpClient Request(string key) {
        int port=Port("entry");
        if(Environment.GetEnvironmentVariable("HTTP_PROXY")!="http://127.0.0.1:"+port)
            throw new Exception("proxy not inherited");
        var client=new TcpClient("127.0.0.1",port);
        client.ReceiveTimeout=4000;
        string host="127.0.0.1:"+Port("origin");
        var bytes=Encoding.ASCII.GetBytes("GET http://"+host+"/check/"+key+" HTTP/1.1\r\nHost: "+host+"\r\nConnection: close\r\n\r\n");
        client.GetStream().Write(bytes,0,bytes.Length);
        return client;
    }
    static void Worker(string name) {
        using(var held=File.Exists(FileAt(name+".observe"))?Request("observe-"+name):null){
            TrialSignal(name+".pid",Process.GetCurrentProcess().Id.ToString());
            var timeout=Stopwatch.StartNew();
            while(!File.Exists(FileAt("stop")) && timeout.Elapsed.TotalSeconds<90){
                string cmd=FileAt(name+".ask");
                if(!File.Exists(cmd)){Thread.Sleep(40);continue;}
                string key=File.ReadAllText(cmd);
                File.Delete(cmd);
                Guid parsed;
                if(!Guid.TryParseExact(key,"N",out parsed))throw new Exception("bad probe id");
                using(var c=Request(key))
                using(var reader=new StreamReader(c.GetStream())){
                    string response=reader.ReadToEnd();
                    TrialSignal(key+".result",response.Substring(response.IndexOf("\r\n\r\n")+4));
                }
            }
        }
    }
    [STAThread] static int Main(){
        string name=Path.GetFileNameWithoutExtension(Application.ExecutablePath);
        try{
            if(name=="ClientA" || name=="ClientB"){Worker(name);return 0;}
            if(name=="GameLauncher"){
                foreach(var child in new[]{"ClientA.exe","ClientB.exe"})
                    Process.Start(new ProcessStartInfo(FileAt(child)){UseShellExecute=false,CreateNoWindow=true});
                for(int i=0;i<1800&&!File.Exists(FileAt("stop"));i++)Thread.Sleep(50);
                return 0;
            }
            foreach(string exe in new[]{"GameLauncher.exe","ClientA.exe","ClientB.exe"})
                File.Copy(Application.ExecutablePath,FileAt(exe));
            string data=Directory.CreateDirectory(FileAt("mock")).FullName;
            var session=new SystemProxySession(FileAt("session.json"),()=>new ProxySnapshot{Flags=1},
                flags=>{throw new Exception("network write");},(a,b)=>{});
            using(var f=new BasketForm(data,session,(a,b)=>{})){
                f.refreshTimer.Stop();
                var app=f.CreateApp("Demo",FileAt("GameLauncher.exe"),"",testRoot);
                f.apps.Add(app);var handle=f.Handle;var list=f.appList.Handle;
                f.RebuildList(); f.SelectApp(app); f.EnableControl();
                f.StartTracked(app,new ProxyProfile{Host="127.0.0.1",Port=Port("entry"),Type="HTTP"});
                var timer=new System.Windows.Forms.Timer{Interval=50};
                var timeout=Stopwatch.StartNew();
                timer.Tick+=delegate{
                    if(File.Exists(FileAt("stop")) || timeout.Elapsed.TotalSeconds>85){Application.ExitThread();return;}
                    if(File.Exists(FileAt("withdraw"))){f.trees[app.Id].ClearReview();return;}
                    if(!File.Exists(FileAt("ready")) && File.Exists(FileAt("ClientA.pid")) && File.Exists(FileAt("ClientB.pid"))){
                        bool ok=f.ReviewGroup(app,text=>text.Contains("ClientA.exe") && text.Contains("ClientB.exe"));
                        if(!ok) {TrialSignal("failed","review"); Application.ExitThread();return;}
                        TrialSignal("ready",app.Id);
                    }
                };
                timer.Start();Application.Run();
            }
            return 0;
        }catch(Exception e){TrialSignal(name+".error",e.ToString());return 1;}
    }
}
