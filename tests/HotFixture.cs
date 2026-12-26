// Synthetic local page, real installed browsers, isolated state. Never part of the release build.
using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
internal sealed partial class BasketForm {
    static string TestFile(string name){return Path.Combine(Application.StartupPath,name);}
    [STAThread] static int Main(string[] args) {
        try {
            string label=args[0];
            if(label!="chrome" && label!="edge")return 2;
            var exe=label=="chrome"?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"Google\Chrome\Application\chrome.exe"):
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),@"Microsoft\Edge\Application\msedge.exe");
            var token=Guid.ParseExact(args[1],"N").ToString("N");
            var address="http://basket.test:"+UInt16.Parse(args[2])+"/check/"+token;
            var folder=Directory.CreateDirectory(TestFile("mock")).FullName;
            var session=new SystemProxySession(TestFile("mock.json"),()=>new ProxySnapshot{Flags=1},v=>{throw new Exception("Unexpected system write");},(a,b)=>{});
            using(var f=new BasketForm(folder,session,(a,b)=>{})) {
                f.refreshTimer.Stop();
                var app=f.CreateApp(label,exe,"--headless --dump-dom --no-first-run --no-default-browser-check --disable-background-networking --disable-sync --disable-component-update --disable-default-apps --disable-extensions --disable-background-mode --disable-breakpad --disable-features=msEdgeFirstRunExperience,msEdgeStartupBoost --enable-logging --v=1 --host-resolver-rules=\"MAP * ~NOTFOUND, EXCLUDE 127.0.0.1\" "+address,Path.GetDirectoryName(exe));
                app.Id=label=="chrome"?new string('a',32):new string('b',32);
                if(app.Adapter!="Browser" || !File.Exists(exe))throw new Exception("browser unavailable");
                f.apps.Add(app);var handle=f.Handle;var list=f.appList.Handle;
                f.RebuildList();f.SelectApp(app);f.EnableControl();
                app.Enabled=true;
                f.BeginLane(app,UInt16.Parse(args[3]),UInt16.Parse(args[4]));
                File.WriteAllText(TestFile(token+".id"),app.Id+" "+f.laneEngine.Port);
                var elapsed=Stopwatch.StartNew();
                using(var timer=new System.Windows.Forms.Timer{Interval=100}){
                    bool ended=false;
                    timer.Tick+=delegate{
                        if(!ended && File.Exists(TestFile(token+".end"))){
                            ended=true;
                            if(label=="chrome")f.RevokeAll();else f.CheckLane(600000);
                        }
                        f.CheckLane();
                        if(f.trees[app.Id].Members().Count==0 || elapsed.Elapsed.TotalSeconds>48)Application.ExitThread();
                    };
                    timer.Start();Application.Run();
                    return f.trees[app.Id].Members().Count==0?0:3;
                }
            }
        } catch(Exception ex){File.WriteAllText(TestFile("browser-error.txt"),ex.ToString());return 1;}
    }
}

