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
            upgraded.SaveState();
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
