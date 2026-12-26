using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

internal sealed partial class BasketForm {
    // These are historical directory names, never derive them from the build number.
    internal static string UserDirectory(string local) {
        const string standard="AppAccelerationBasket";
        var names=new[]{standard,standard+".AI013",standard+".AI014",standard+".AI015",standard+".AI016",standard+".AI017"};
        var marker=Path.Combine(local,standard+".profile");
        if(File.Exists(marker)) {
            var name=File.ReadAllText(marker).Trim();
            if(!names.Contains(name)) throw new InvalidDataException("无效的数据目录标记："+marker);
            var dir=Path.Combine(local,name);
            if(!File.Exists(Path.Combine(dir,"basket.json"))) throw new IOException("找不到原名单："+dir);
            return dir;
        }
        var sources=names.Select(n=>Path.Combine(local,n)).Where(d=>File.Exists(Path.Combine(d,"basket.json")))
            .OrderByDescending(d=>File.GetLastWriteTimeUtc(Path.Combine(d,"basket.json"))).ToArray();
        if(sources.Length==0) return Path.Combine(local,standard);
        string chosen=sources[0];
        if(sources.Length>1) {
            chosen=null;
            foreach(var dir in sources) {
                var file=Path.Combine(dir,"basket.json");
                string info;
                try {string shape; info=ReadEntries(Document(ReadDocument(file),false),out shape).Count+" 项";}
                catch {info="读取异常";}
                var answer=MessageBox.Show("首次升级发现多套名单。以后沿用此目录及其浏览器资料吗？\n"+dir+
                    "\n"+info+" · "+File.GetLastWriteTime(file)+"\n是：固定使用    否：查看下一套    取消：停止启动",
                    "选择沿用的名单",MessageBoxButtons.YesNoCancel,MessageBoxIcon.Question);
                if(answer==DialogResult.Cancel) break;
                if(answer==DialogResult.Yes){chosen=dir;break;}
            }
            if(chosen==null) throw new OperationCanceledException("未选择名单，旧资料保持原样。");
        }
        var config=Path.Combine(chosen,"basket.json");
        string format;
        ReadEntries(Document(ReadDocument(config),false),out format);
        File.Copy(config,config+".before-upgrade-"+Guid.NewGuid().ToString("N")+".bak");
        var temp=marker+"."+Guid.NewGuid().ToString("N");
        File.WriteAllText(temp,Path.GetFileName(chosen),new UTF8Encoding(false));
        File.Move(temp,marker);
        return chosen;
    }
    string loadError;
    string loadShape="missing";
    bool stateBlocked;
    readonly Dictionary<Control,bool> savedControls=new Dictionary<Control,bool>();
    static string ReadDocument(string path) {
        using(var stream=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
            if(stream.Length>4194304) throw new InvalidDataException("size");
            using(var r=new StreamReader(stream,new UTF8Encoding(false,true),true))
                return r.ReadToEnd().TrimStart('\ufeff');
        }
    }
    static Map Document(string text,bool importing) {
        var obj=new JavaScriptSerializer().DeserializeObject(text);
        if(importing && obj is object[]) return new Map{{"Apps",obj}};
        var map=obj as Map;
        if(map==null) throw new InvalidDataException("root");
        var keys=map.Keys.Where(k=>k.Equals("Apps",StringComparison.OrdinalIgnoreCase)).ToArray();
        if(keys.Length!=1) throw new InvalidDataException("apps_key");
        if(keys[0]!="Apps") {map["Apps"]=map[keys[0]]; map.Remove(keys[0]);}
        return map;
    }
    static List<BasketApp> ReadEntries(Map map,out string shape) {
        var js=new JavaScriptSerializer();
        var raw=map["Apps"];
        var list=raw as object[];
        shape="array";
        if(raw is Map) { list=new[]{raw}; shape="singleton"; }
        if(list==null) throw new InvalidDataException("apps_shape");
        var result=new List<BasketApp>();
        var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var value in list) {
            var fields=value as Map;
            if(fields==null) throw new InvalidDataException("app_item");
            var app=js.ConvertToType<BasketApp>(fields);
            if(app==null || String.IsNullOrWhiteSpace(app.Path) || app.Path.IndexOfAny(Path.GetInvalidPathChars())>=0)
                throw new InvalidDataException("app_path");
            if(String.IsNullOrWhiteSpace(app.Id)) app.Id=Guid.NewGuid().ToString("N");
            if(!ids.Add(app.Id)) throw new InvalidDataException("duplicate_id");
            if(String.IsNullOrWhiteSpace(app.Name)) app.Name=Path.GetFileNameWithoutExtension(app.Path);
            if(String.IsNullOrEmpty(app.Adapter)) app.Adapter="Generic";
            if(ProtectedEntry(app) || app.Path.StartsWith(@"\\") || !Path.IsPathRooted(app.Path)) app.ManualOnly=true;
            result.Add(app);
        }
        return result;
    }
    SavedState ParseState() {
        var rev=Revision();
        if(rev=="") {
            if(stateBlocked) throw new InvalidDataException("missing_after_error");
            diskRevision=rev; loadShape="missing"; return new SavedState();
        }
        var map=Document(ReadDocument(stateFile),false);
        var records=ReadEntries(map,out loadShape);
        map.Remove("Apps");
        var state=new JavaScriptSerializer().ConvertToType<SavedState>(map);
        state.Apps=records;
        if(rev!=Revision()) throw new IOException();
        diskRevision=rev;
        return state;
    }
    static string Reason(Exception ex) {
        if(ex is InvalidDataException) return ex.Message;
        if(ex is UnauthorizedAccessException) return "access";
        if(ex is IOException) return "read_or_changed";
        if(ex is DecoderFallbackException) return "encoding";
        return "json_or_type_"+ex.GetType().Name;
    }
    void BlockState(Exception ex) {
        diskRevision=null;
        stateBlocked=true; loadError=Reason(ex); loadShape="error";
        loading=false;
        foreach(Control c in Controls) {
            if(c==appList || c==feedback || c.Contains(appList)) continue;
            if(!savedControls.ContainsKey(c)) savedControls.Add(c,c.Enabled);
            c.Enabled=false;
        }
        feedback.Text="列表读取失败 "+loadError+"，右键重试（已禁止保存）";
        feedback.ForeColor=System.Drawing.Color.Firebrick;
        Text="应用加速箩筐 v0.1.25 · 配置读取失败 "+loadError+" · 右键列表重试";
    }
    void RetryState() {
        if(!stateBlocked && (apps.Count!=0 || diskRevision!="")) {feedback.Text="已有配置，请使用合并导入"; return;}
        if(!File.Exists(stateFile)) {feedback.Text="尚未找到配置，请核对文件后重试";return;}
        LoadState();
        if(stateBlocked) return;
        foreach(var pair in savedControls) pair.Key.Enabled=pair.Value;
        savedControls.Clear();
        Text="应用加速箩筐 v0.1.25 增强版 · 预览";
        RefreshEverything();
        feedback.ForeColor=System.Drawing.Color.DarkGreen;
        feedback.Text="读取成功，共 "+apps.Count+" 项";
    }
    int MergeApps(string path,Func<int,int,bool> confirm) {
        if(stateBlocked || diskRevision==null || Revision()!=diskRevision) throw new IOException();
        if(String.Equals(Path.GetFullPath(path),Path.GetFullPath(stateFile),StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("same_file");
        string shape;
        var incoming=ReadEntries(Document(ReadDocument(path),true),out shape);
        var merged=new List<BasketApp>(apps);
        int manual=0;
        foreach(var a in incoming) {
            if(merged.Any(x=>String.Equals(x.Path,a.Path,StringComparison.OrdinalIgnoreCase) && (x.Arguments??"")== (a.Arguments??""))) continue;
            if(merged.Any(x=>String.Equals(x.Id,a.Id,StringComparison.OrdinalIgnoreCase))) throw new InvalidDataException("id_conflict");
            if(!Managed(a)) a.ManualOnly=true;
            if(a.ManualOnly) manual++;
            merged.Add(a);
        }
        int count=merged.Count-apps.Count;
        if(count==0) return 0;
        if(!confirm(count,manual)) return -1;
        if(Revision()!=diskRevision) throw new IOException();
        var doc=diskRevision==""?new Map():Document(ReadDocument(stateFile),false);
        doc["Apps"]=merged;
        Directory.CreateDirectory(stateDirectory);
        AtomicState(new JavaScriptSerializer().Serialize(doc));
        apps.Clear(); apps.AddRange(merged); loadShape="array"; RebuildList(); RefreshEverything();
        return count;
    }
    void ImportApps() {
        if(stateBlocked) {feedback.Text="请先修复当前配置并重试";return;}
        using(var pick=new OpenFileDialog{Title="只读导入可信的旧版应用登记",Filter="应用列表 (*.json)|*.json",RestoreDirectory=true,DereferenceLinks=false}) {
            if(pick.ShowDialog(this)!=DialogResult.OK) return;
            try {
                var count=MergeApps(pick.FileName,(n,m)=>ConfirmLocal("将新增 "+n+" 条，其中 "+m+" 条仅保留记录。保留当前配置，不导入代理、VPN、恢复记录或授权。仅导入自己信任的文件，启动前检查路径和参数。\n确认合并？"));
                feedback.Text=count<0?"已取消合并":"新增 "+count+" 条，现有 "+apps.Count+" 条";
            } catch(Exception ex) {MessageBox.Show(this,"导入未完成，请核对列表与文件。错误代码 "+Reason(ex),"导入提示");}
        }
    }
    void RecoveryMenu(ContextMenuStrip menu) {
        MenuAction(menu,"重试读取当前应用列表",RetryState);
        MenuAction(menu,"合并导入旧版应用列表…",ImportApps);
    }
}
