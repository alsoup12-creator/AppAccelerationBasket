using System; using System.Linq;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using System.Collections.Generic;
internal sealed partial class BasketForm {
    static BasketForm OpenSample(string dir) {
        return new BasketForm(dir,new SystemProxySession(Path.Combine(dir,"session.json"),()=>new ProxySnapshot{Flags=1},x=>{throw new Exception("write");},(k,v)=>{}),(k,v)=>{});
    }
    static string root=AppDomain.CurrentDomain.BaseDirectory;
    static JavaScriptSerializer js=new JavaScriptSerializer();
    static string item=js.Serialize(new BasketApp{Id=Guid.NewGuid().ToString("N"),Name="Sample",Path=Path.Combine(root,"SyntheticOnly.exe"),Enabled=true,Adapter="Generic"});
    static string good="{\"Apps\":["+item+"]}";
    static void Probe(string name,string json) {
        string dir=Directory.CreateDirectory(Path.Combine(root,name)).FullName;
        var file=Path.Combine(dir,"basket.json");
        File.WriteAllText(file,json,new UTF8Encoding(false));
        byte[] before=File.ReadAllBytes(file); string result;
        try { var value=js.Deserialize<SavedState>(json); result=value.Apps==null?"null":value.Apps.Count.ToString(); }
        catch(Exception ex){result=ex.GetType().Name;}
        try {
            using(var form=OpenSample(dir)){
                var handle=form.Handle; var list=form.appList.Handle;
                                bool valid=new[]{"array","singleton","missingFields","doubleBom","nullLan","roundtrip"}.Contains(name);
                Check(name=="emptyList"?(!form.stateBlocked && form.apps.Count==0):valid?(!form.stateBlocked && form.appList.Items.Count==1 && form.apps.Count==1):(form.stateBlocked && form.loadError!=null && form.ExecuteControl(new[]{"apps"}).Contains("load_failed")),name);
                Console.WriteLine(name+" serializer="+result+" loaded="+form.apps.Count+" visible="+form.appList.Items.Count+" revision="+(form.diskRevision!=null)+" unchanged="+before.SequenceEqual(File.ReadAllBytes(file)));
            }
        } catch { throw; }
    }
    static void Check(bool ok,string label) { if(!ok) throw new Exception("FAIL "+label); Console.WriteLine("PASS "+label); }
    static int Round(string step) {
        string dir=Directory.CreateDirectory(Path.Combine(root,"persistent")).FullName;
        string file=Path.Combine(dir,"basket.json"),source=Path.Combine(root,"legacy.json");
        if(step=="seed") {
            using(var f=OpenSample(dir)) {f.apps.Add(js.Deserialize<BasketApp>(item)); f.SaveState();}
            Check(File.Exists(file),"saved by first process");
            return 0;
        }
        using(var f=OpenSample(dir)) {
            var handle=f.Handle; var list=f.appList.Handle;
            if(step=="reload") {
                Check(!f.stateBlocked && f.apps.Count==1 && f.appList.Items.Count==1,"second process loaded saved list");
                var extra=js.Deserialize<BasketApp>(item); extra.Path=Path.Combine(root,"OtherSynthetic.exe"); extra.Name="Other";
                var manual=new BasketApp{Id=Guid.NewGuid().ToString("N"),Adapter="Generic",Name="Manual",Path=Path.Combine(root,"OfflineSynthetic.exe"),ManualOnly=true};
                string doc=js.Serialize(new {Apps=new[]{f.apps[0],extra,manual},Proxy=new {Port=9999},Authorization="fake",Recovery=true});
                File.WriteAllText(source,doc);
                var before=File.ReadAllText(file);
                Check(f.MergeApps(source,(n,m)=>false)==-1 && File.ReadAllText(file)==before,"cancel leaves target unchanged");
                Check(f.MergeApps(source,(n,m)=>n==2 && m==1)==2,"merge two new entries");
                Check(f.MergeApps(source,(n,m)=>true)==0 && File.ReadAllText(source)==doc,"repeat merge no duplicates and source untouched");
                var saved=File.ReadAllText(file);
                Check(!saved.Contains("fake") && !saved.Contains("Recovery") && js.Deserialize<SavedState>(saved).Proxy.Port==js.Deserialize<SavedState>(before).Proxy.Port && f.permits.Count==0,"target settings preserved and authorizations excluded");
            } else {
                Check(f.apps.Count==3 && f.appList.Items.Count==3 && f.loadShape=="array","third process loaded merged list");
                Check(!f.Managed(f.apps[2]) && !f.Eligible(f.apps[2]) && !f.Allow(f.apps[2],"select"),"manual record remains non-controllable");
                Check(f.ExecuteControl(new[]{"status"}).Contains("\"apps\":3"),"status count matches GUI");
            }
        }
        return 0;
    }
    [STAThread] static int Main(string[] args){
        try {return Run(args);} catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
    static void ProbeProtocol(bool socks,bool valid) {
        var listener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);
        listener.Start();
        string target=ProbeHosts[socks?2:1];
        string actual=null;
        var work=System.Threading.Tasks.Task.Run(delegate {
            using(var client=listener.AcceptTcpClient())using(var s=client.GetStream()){
                s.ReadTimeout=3000;
                if(socks) {
                    ReadExact(s,3);
                    s.Write(new byte[]{5,0},0,2);
                    int length=ReadExact(s,5)[4];
                    actual=Encoding.ASCII.GetString(ReadExact(s,length))+":"+System.Net.IPAddress.NetworkToHostOrder(BitConverter.ToInt16(ReadExact(s,2),0));
                    byte[] reply={5,0,0,1,127,0,0,1,0,80};
                    s.Write(reply,0,valid?10:4);
                } else {
                    using(var reader=new StreamReader(s)) {
                        actual=reader.ReadLine().Split(' ')[1];
                        while(!String.IsNullOrEmpty(reader.ReadLine())){}
                        var reply=Encoding.ASCII.GetBytes(valid?"HTTP/1.1 200 OK\r\n\r\n":"HTTP/1.1 2000 Invalid\r\n\r\n");
                        s.Write(reply,0,6);System.Threading.Thread.Sleep(15);
                        s.Write(reply,6,reply.Length-6);
                    }
                }
            }
        });
        try {
            bool success=true;
            using(var c=new System.Net.Sockets.TcpClient("127.0.0.1",((System.Net.IPEndPoint)listener.LocalEndpoint).Port)){
                c.ReceiveTimeout=3000;
                try{if(socks) TestSocks5(c.GetStream(),target);else TestHttpConnect(c.GetStream(),target);}
                catch(IOException){success=false;}
            }
            Check(work.Wait(4000) && actual==target+":443" && success==valid,(socks?"SOCKS5":"HTTP")+" alternate host, valid="+valid);
        }finally{listener.Stop();}
    }
    static int Run(string[] args) {
        if(args.Length>0 && args[0]=="serve") {
            using(var f=OpenSample(Path.Combine(root,"persistent"))) {
                var handle=f.Handle; var list=f.appList.Handle;
                f.EnableControl();
                var timer=new System.Windows.Forms.Timer{Interval=100};
                var limit=DateTime.UtcNow.AddSeconds(15);
                timer.Tick+=delegate { if(File.Exists(Path.Combine(root,"finish")) || DateTime.UtcNow>limit) Application.ExitThread(); };
                timer.Start();
                File.WriteAllText(Path.Combine(root,"visible"),f.appList.Items.Count.ToString());
                Application.Run();
            }
            return 0;
        }
        if(args.Length>0) return Round(args[0]);
        Application.EnableVisualStyles();
        foreach(int code in new[]{200,301,403,503}){
            using(var ms=new MemoryStream(Encoding.ASCII.GetBytes("HTTP/1.1 "+code+" Result\r\n")))
                Check(ReadStatus(ms)==code,"HTTPS status "+code);
        }
        bool malformed=false;
        try{ReadStatus(new MemoryStream(Encoding.ASCII.GetBytes("HTTP/1.1 2000 bad\r\n")));}catch(IOException){malformed=true;}
        Check(malformed,"malformed HTTP response blocked");
        bool refusedHost=false;
        try{CheckHttps(new ProxyProfile{Type="HTTP",Host="127.0.0.1",Port=12345},"unlisted.invalid");}catch(ArgumentException){refusedHost=true;}
        Check(refusedHost,"no arbitrary test target");
        using(var checkForm=OpenSample(Directory.CreateDirectory(Path.Combine(root,"check")).FullName)){
            var checkProfile=new ProxyProfile{Type="HTTP",Host="127.0.0.1",Port=12345};
            checkForm.httpsLine=LineKey(checkProfile);
            checkForm.httpsResult=new HttpsCheck{target=checkForm.probeHost,status=200,stage="response"};
            Check(checkForm.LatestHttps(checkProfile)!=null && !checkForm.Ready(checkProfile),"HTTPS check cannot grant launch");
            checkProfile.Port++;
            Check(checkForm.LatestHttps(checkProfile)==null,"changed port hides old HTTPS result");
        }
        var trial=new LaunchTree.TrialWindow();
        var single=new[]{17};
        Check(trial.Check(0,new int[0],true).reason=="no_endpoint","idle group produces no plan");
        Check(trial.Check(1,single,true).samples==1 && trial.Check(2,single,true).samples==1,"duplicate reads do not count");
        Check(trial.Check(501,single,true).pid==null && trial.Check(1001,single,true).pid==17,"three spaced observations");
        Check(trial.Check(1402,new[]{17,18},true).reason=="ambiguous" && trial.Check(1900,single,true).samples==1,"competing endpoint clears candidate");
        Check(trial.Check(2400,new[]{19},true).samples==1 && trial.Check(9000,new[]{19},true).samples==1,"identity change and long gap reset");
        Check(trial.Check(9450,single,false).reason=="incomplete","incomplete data blocks recommendation");
        foreach(bool socks in new[]{true,false}) foreach(bool valid in new[]{true,false}) ProbeProtocol(socks,valid);
        var local=Directory.CreateDirectory(Path.Combine(root,"upgrade")).FullName;
        Check(UserDirectory(local)==Path.Combine(local,"AppAccelerationBasket"),"fresh stable location");
        var old=Directory.CreateDirectory(Path.Combine(local,"AppAccelerationBasket.AI016")).FullName;
        var records=Enumerable.Range(1,9).Select(i=>new BasketApp{Id=i.ToString("x32"),Name="Test"+i,Path=Path.Combine(local,"Test"+i+".exe"),Enabled=true,Adapter=i==1?"Browser":"Generic"}).ToArray();
        var original=Path.Combine(old,"basket.json");
        File.WriteAllText(original,js.Serialize(new {Apps=records}));
        var profile=Directory.CreateDirectory(Path.Combine(old,"browser-profiles",records[0].Id)).FullName;
        File.WriteAllText(Path.Combine(profile,"sample"),"retained");
        Check(UserDirectory(local)==old && Directory.GetFiles(old,"*.bak").Length==1,"first adoption and backup");
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(local,"AppAccelerationBasket.AI017")).FullName,"basket.json"),good);
        using(var upgraded=OpenSample(UserDirectory(local))) {
            Check(upgraded.apps.Select(x=>x.Id).SequenceEqual(records.Select(x=>x.Id)),"nine IDs preserved despite newer preview");
            Check(File.ReadAllText(Path.Combine(upgraded.browserProfilesDirectory,upgraded.apps[0].Id,"sample"))=="retained","same profile path");
            var browser=upgraded.apps[0];
            var direct=Directory.CreateDirectory(upgraded.BrowserFolder(browser,true)).FullName;
            File.WriteAllText(Path.Combine(direct,"sample"),"direct");
            Check(direct!=profile,"separate by default");
            upgraded.SetSharing(browser,true);
            Check(upgraded.BrowserFolder(browser,true)==profile,"same dedicated profile after opt in");
            upgraded.SaveState();
        }
        using(var restored=OpenSample(UserDirectory(local))) {
            var browser=restored.apps[0];
            Check(restored.BrowserFolder(browser,true)==profile,"sharing persists on reopen");
            restored.SetSharing(browser,false);
            Check(File.ReadAllText(Path.Combine(restored.BrowserFolder(browser,true),"sample"))=="direct" &&
                File.ReadAllText(Path.Combine(restored.BrowserFolder(browser,false),"sample"))=="retained","revert keeps both profiles");
        }
        using(var again=OpenSample(UserDirectory(local))) Check(again.apps.Count==9 && again.apps[0].Id==records[0].Id,"save and reopen");
        File.Move(original,original+".offline");
        bool blocked=false;
        try{UserDirectory(local);}catch(IOException){blocked=true;}
        Check(blocked,"missing pinned list blocks fallback");
        File.WriteAllText(Path.Combine(local,"AppAccelerationBasket.profile"),"../other");
        blocked=false;
        try{UserDirectory(local);}catch(InvalidDataException){blocked=true;}
        Check(blocked,"reject invalid pin");
        Probe("emptyList","{\"Apps\":[]}");
        Probe("missingList","{}");
        Probe("array",good);
        Probe("singleton","{\"Apps\":"+item+"}");
        Probe("missingFields","{\"Apps\":[{\"Path\":\"C:\\\\SampleOnly.exe\"}]}");
        Probe("noPath","{\"Apps\":[{\"Name\":\"sample\"}]}");
        Probe("stringList","{\"Apps\":["+js.Serialize(item)+"]}");
        Probe("rootList","["+item+"]");
        Probe("doubleBom","\ufeff\ufeff"+good);
        Probe("badType",good.Replace("true","\"notBoolean\""));
        Probe("corrupt","{broken");
        Probe("nullLan",good.Replace("\"Lan\":null,",""));
        string retry=Directory.CreateDirectory(Path.Combine(root,"retry")).FullName;
        var file=Path.Combine(retry,"basket.json"); File.WriteAllText(file,"{broken");
        using(var f=OpenSample(retry)) {
            var h=f.Handle; var list=f.appList.Handle;
            bool refused=false;
            try {f.SaveState();} catch(IOException){refused=true;}
            Check(refused && File.ReadAllText(file)=="{broken" && f.ExecuteControl(new[]{"status"}).Contains("\"apps\":null"),"failed load blocks overwrite and false zero");
            var menu=new ContextMenuStrip(); f.RecoveryMenu(menu);
            File.WriteAllText(file,good,Encoding.Unicode);
            menu.Items[0].PerformClick();
            Check(!f.stateBlocked && f.apps.Count==1 && f.appList.Items.Count==1,"GUI retry after UTF16 repair");
        }
        string save=Directory.CreateDirectory(Path.Combine(root,"save")).FullName;
        using(var f=OpenSample(save)){f.apps.Add(js.Deserialize<BasketApp>(item));f.SaveState();}
        Probe("roundtrip",File.ReadAllText(Path.Combine(save,"basket.json")));
        return 0;
    }
}

