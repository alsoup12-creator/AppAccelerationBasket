using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Collections.Generic;
using System.Text;
using System.Windows.Forms;
using System.Drawing;

internal sealed partial class BasketForm {
    // All access is serialized by the WinForms message loop.
    sealed class Permit {
        internal string op,key,identity;
        internal BasketApp app;
        internal Stopwatch clock=Stopwatch.StartNew();
    }
    sealed class Receipt { internal string payload,result; }
    readonly List<Permit> permits=new List<Permit>();
    readonly Dictionary<string,Receipt> history=new Dictionary<string,Receipt>();
    ProxyProfile proposal;
    string proposalBase;
    bool reviewing;
    string diskRevision;
    string Revision() {
        try {File.GetAttributes(stateFile);}
        catch(FileNotFoundException) {return "";}
        catch(DirectoryNotFoundException) {return "";}
        using(var h=System.Security.Cryptography.SHA256.Create())
            return Convert.ToBase64String(h.ComputeHash(File.ReadAllBytes(stateFile)));
    }
    void AtomicState(string json) {
        if(diskRevision==null || diskRevision!=Revision()) throw new IOException("配置已变化或损坏，请重新打开预览版核对。");
        var data=new UTF8Encoding(false,true).GetBytes(json);
        string revision;
        using(var h=System.Security.Cryptography.SHA256.Create()) revision=Convert.ToBase64String(h.ComputeHash(data));
        var temp=stateFile+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                file.Write(data,0,data.Length); file.Flush(true);
            }
            if(diskRevision!=Revision()) throw new IOException("外部修改");
            if(diskRevision=="") File.Move(temp,stateFile); else File.Replace(temp,stateFile,null);
            diskRevision=revision;
        } finally { if(File.Exists(temp)) try { File.Delete(temp); } catch {} }
    }
    static bool ProtectedEntry(BasketApp a) {
        if(a==null || String.IsNullOrEmpty(a.Path)) return true;
        string file=Path.GetFileNameWithoutExtension(a.Path).ToLowerInvariant();
        return a.Adapter=="Codex" || file.Contains("codex") || file.Contains("chatgpt") ||
            file.Contains("skydive") || file.Contains("anticheat") || file.Contains("vpn") || file=="veee" || file=="basketctl" || file.Contains("应用加速箩筐");
    }
    bool Managed(BasketApp a) {
#if FIXTURE
        if(a!=null && a.Path==Application.ExecutablePath) return true;
#endif
        return a!=null && !a.ManualOnly && !ProtectedEntry(a) && !vpnPrograms.Any(v=>String.Equals(v.Path,a.Path,StringComparison.OrdinalIgnoreCase));
    }
    string IdentityOf(BasketApp a,string op) {
        if(op=="draft") return LineKey(GetProxy(false));
        if(op=="launch" || op=="direct" || op=="normal") return Wire.Json.Serialize(new {a,proxy=GetProxy(false),shared=SharesProfile(a)});
        return Wire.Json.Serialize(new {a.Id,a.Path,a.Adapter,a.Arguments,a.WorkingDirectory});
    }
    void Prune() {
        permits.RemoveAll(x=>((x.op=="normal" || x.op=="direct" || x.op=="launch")?!WithinGrant(x.clock.ElapsedMilliseconds):x.clock.ElapsedMilliseconds>=600000) ||
            (x.op=="launch" && !Ready(GetProxy(false))) ||
            (x.app!=null && (x.op!="register" && !apps.Contains(x.app) || !Managed(x.app))) ||
            x.identity!=IdentityOf(x.app,x.op));
    }
    bool Allow(BasketApp a,string op) {
        Prune();
        if(op!="draft" && (!Managed(a) || !Wire.Id(a.Id) || (op!="register" && !apps.Contains(a)))) return false;
        if((op=="normal" || op=="direct" || op=="launch") && !Eligible(a)) return false;
        if(op=="launch" && !Ready(GetProxy(false))) return false;
        permits.RemoveAll(x=>x.op==op && x.app==a);
        if(permits.Count>=256) return false;
        var p=new Permit{op=op,key=Guid.NewGuid().ToString("N"),identity=IdentityOf(a,op),app=a};
        if(!Audit("allow-"+op,a==null?"proxy":a.Id,p.key)) return false;
        permits.Add(p);
        return true;
    }
    void RevokeAll() { EndLaneGrant(); EndTask("revoked");
        permits.Clear(); foreach(var tracked in trees.Values) tracked.ClearReview(); foreach(var job in routeJobs.Values) revoked.Add(job); proposal=null;
        Audit("revoke-all","local","-");
        if(!pendingRestore)feedback.Text="已撤销全部 AI 授权并丢弃草稿";
    }
    object Entry(BasketApp a) {
        bool launchable=Eligible(a);
        var selected=GetSelectedApp();
        LaunchTree activeTree;
        return new {reviewActive=trees.TryGetValue(a.Id,out activeTree) && activeTree.Reviewed,id=a.Id,name=a.Name,adapter=a.Adapter,enabled=a.Enabled,tracked=HasTree(a),
            selected=selected==a,trackedRootRunning=IsTrackedLaunchRunning(a),lastMode=GetTrackedMode(a),lan=a.Lan??"",customArguments=!String.IsNullOrEmpty(a.Arguments),
            sharedBrowserProfile=SharesProfile(a),manualOnly=a.ManualOnly,manageable=Managed(a),eligible=launchable,normalSupported=launchable,dedicatedReady=launchable&&Ready(GetProxy(false)),
            launchRestriction=launchable?null:(!a.Enabled?"disabled":"gui_only"),
            approval=permits.Where(x=>x.op=="launch" && x.app==a).Select(x=>x.key).FirstOrDefault(),permissions=permits.Where(x=>x.app==a).ToDictionary(x=>x.op,x=>x.key)};
    }
    object ProxyInfo(ProxyProfile p) {
        if(p==null) return null;
        return new {protocol=p.Type,host=IsLoopback(p.Host)?p.Host:"redacted",port=p.Port};
    }
    string Management(string[] args) {
        string op=args[0];
        if(op=="capabilities") return Wire.Result("ok",new {operations=Wire.Ops.Select(x=>new {name=x,fields=Wire.Fields(x),write=Wire.WriteOp(x)}).ToArray(),networkWrite=false,browserEngineWrite="gui_granted_new_connections",applyDraft="gui_only",launchPolicy="approved_standard_install_only",approvalSeconds=600,launchSeconds=60});
        if(op=="proxy") return Wire.Result("ok",new {current=ProxyInfo(GetProxy(false)),draft=ProxyInfo(proposal),apply="gui_only"});
        if(op=="pending") return Wire.Result("ok",new {
            registrations=permits.Where(x=>x.op=="register").Select(x=>new {id=x.app.Id,name=x.app.Name,adapter=x.app.Adapter,approval=x.key}).ToArray(),
            draftApproval=permits.Where(x=>x.op=="draft").Select(x=>x.key).FirstOrDefault()});
        if(op=="config") {
            var found=apps.FirstOrDefault(x=>x.Id==args[1]);
            return found==null?Wire.Result("unknown_app"):Wire.Result("ok",Entry(found));
        }
        string id=op=="draft"?"proxy":args[1],key=op=="draft"?args[1]:args[2];
        string payload=Wire.Json.Serialize(args);
        Receipt old;
        if(history.TryGetValue(key,out old)) return old.payload==payload?old.result:Wire.Result("replay_conflict");
        var permit=permits.FirstOrDefault(x=>x.key==key && x.op==op && (x.app==null?"proxy":x.app.Id)==id);
        if(permit==null) { Audit("denied-"+op,id,key); return Wire.Result("not_authorized"); }
        var app=permit.app;
        if(reviewing || !Enabled || launchInProgress || networkSwitchInProgress || launchReceiptPending || loading) return Wire.Result("busy");
        if((op=="normal" || op=="direct" || op=="launch") && !Eligible(app)) return Wire.Result("not_supported");
        if((op=="launch" || op=="direct") && RunningForPlan(app)) return Wire.Result("restart_required"); if(op=="remove" && (HasTree(app) || IsTrackedLaunchRunning(app))) return Wire.Result("busy"); if(op=="normal" && RunningForPlan(app)) return Wire.Result("already_running");
        if(op=="register" && (apps.Any(x=>x.Id==id || String.Equals(x.Path,app.Path,StringComparison.OrdinalIgnoreCase)) || !File.Exists(app.Path))) return Wire.Result("candidate_changed");
        string lan=null;
        if(op=="configure") {
            try { lan=LaunchTree.Validate(args[3]=="clear"?"":args[3]); }
            catch { return Wire.Result("invalid_lan"); }
            if(args[3]!="clear" && lan!=args[3]) return Wire.Result("invalid_lan");
        }
        if(diskRevision==null || diskRevision!=Revision()) return Wire.Result("state_conflict");
        if(!Audit("intent-"+op,id,key)) return Wire.Result("audit_failed");
        permits.Remove(permit);
        if(history.Count>=256) history.Remove(history.Keys.First());
        var receipt=new Receipt{payload=payload,result=Wire.Result("outcome_unknown")};
        history.Add(key,receipt);
        try {
            object result=new {operation=op,id,request=key};
            if(op=="draft") {
                proposal=new ProxyProfile{Type=args[2],Host=args[3],Port=int.Parse(args[4]),Preset="自定义代理"};
                proposalBase=LineKey(GetProxy(false));
                result=new {operation=op,request=key,applied=false,draft=ProxyInfo(proposal)};
                feedback.Text="AI 已提交线路草稿，右键可审阅";
                        } else if(op=="revoke") {
                bool restored=app==laneApp && laneGrant!=null;
                CancelRoutes(app);
                result=new {operation=op,id,request=key,liveChanged=restored?(bool?)null:false,restoreRequested=restored,requiresRestart=HasTree(app)};
            } else if(op=="launch" || op=="direct") {
                launchInProgress=true;
                if(op=="direct") StartDirect(app); else StartTracked(app,GetProxy(true)); trees[id].AuthorizedImage=app.Path; routeJobs[id]=trees[id].Id;
                result=new {operation=op,id,pid=launchedProcessIds[id],treeId=trees[id].Id,request=key,readyVerified=false};
                Audit("started",id,key);
            } else if(op=="normal") {
                launchInProgress=true;
                int pid=StartNormal(app,true);
                result=new {operation=op,id,request=key,pid,readyVerified=false};
            } else if(op=="select") {
                SelectApp(app);
                if(GetSelectedApp()!=app) throw new InvalidOperationException();
            } else {
                int index=apps.IndexOf(app);
                bool enabled=app.Enabled;
                string before=app.Lan;
                switch(op) {
                case "register": apps.Add(app); break;
                case "remove": apps.Remove(app); break;
                case "enable": app.Enabled=true; break;
                case "disable": app.Enabled=false; break;
                case "configure": app.Lan=lan; break;
                default: throw new InvalidOperationException();
                }
                try { SaveState(); }
                catch {
                    if(op=="register") apps.Remove(app);
                    if(op=="remove") apps.Insert(index,app);
                    app.Enabled=enabled; app.Lan=before;
                    Audit("save-failed",id,key);
                    return receipt.result=Wire.Result("save_failed");
                }

                permits.RemoveAll(x=>x.app==app && (op=="remove" || x.op=="normal" || x.op=="direct" || x.op=="launch"));
                RebuildList();
                if(op=="register") SelectApp(app);
                result=new {operation=op,id,request=key,persisted=true,removed=op=="remove",enabled=app.Enabled,lan=app.Lan??""};
            }
            receipt.result=Wire.Result("ok",result);
            Audit("done-"+op,id,key);
            launchInProgress=false;
            RefreshEverything();
        } catch { Audit("uncertain-"+op,id,key); }
        finally { launchInProgress=false; }
        return receipt.result;
    }

    int StartNormal(BasketApp a,bool controlled) {
        int pid=LaunchAppNormally(a,controlled);
        launchedProcessIds[a.Id]=pid; RememberBirth(a.Id); launchedModes[a.Id]="Normal";
        return pid;
    }
    void AskPermissions() {
        var app=GetSelectedApp();
        if(!Managed(app)) { feedback.Text="请先选择可管理应用"; return; }
        using(var dialog=new Form{Text="AI 授权 · "+app.Name,ClientSize=new Size(590,374),StartPosition=FormStartPosition.CenterParent,Font=Font,MinimizeBox=false,MaximizeBox=false,FormBorderStyle=FormBorderStyle.FixedDialog}) {
            var checks=new CheckedListBox{Left=14,Top=104,Width=560,Height=204,CheckOnClick=true};
            var names=new List<string>{"select","enable","disable","configure","remove"};
            checks.Items.AddRange(new object[]{"在列表选中","启用","禁用后续启动（不关闭进程）","修改下次专用启动的私网直连例外（最多 32 个地址）","从箩筐移除登记（不卸载）"});
            if(Eligible(app)) {
                checks.Items.Add("请求直连启动一次（60 秒）"); names.Add("direct"); checks.Items.Add("撤销该应用路由授权（不改变运行中的进程）"); names.Add("revoke"); checks.Items.Add("普通启动一次，沿用当前网络（60 秒）"); names.Add("normal");
                if(Ready(GetProxy(false))) { checks.Items.Add("专用启动一次（60 秒）"); names.Add("launch"); }
            }
            var label=new TextBox{Multiline=true,ReadOnly=true,Left=14,Top=10,Width=560,Height=86,ScrollBars=ScrollBars.Vertical,
                Text=app.Path+"\r\n"+LineKey(GetProxy(false))+"  直连 "+(app.Lan??"")+"\r\n当前用户本机会话，每项一次，管理有效 10 分钟。覆盖该应用之前的授权。"};
            var ok=new Button{Left=336,Top=322,Width=110,Height=34,Text="授权所选",DialogResult=DialogResult.OK};
            var cancel=new Button{Left=458,Top=322,Width=110,Height=34,Text="取消",DialogResult=DialogResult.Cancel};
            dialog.Controls.AddRange(new Control[]{checks,label,ok,cancel}); dialog.CancelButton=cancel;
            string snapshot=Binding(app);
            if(dialog.ShowDialog(this)!=DialogResult.OK || !apps.Contains(app) || snapshot!=Binding(app)) return;
            permits.RemoveAll(x=>x.app==app);

            int count=0;
            foreach(int i in checks.CheckedIndices) {
                if(names[i]=="launch") { Grant(app); if(Armed(app)) count++; }
                else if(Allow(app,names[i])) count++;
            }
            feedback.Text="已授权 "+count+" 项，右键可全部撤销";
        }
    }
    bool ConfirmLocal(string text) {
        return MessageBox.Show(this,text,"本机 AI 管理",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
    }
    void StageCandidate() {
        using(var picker=new OpenFileDialog{Title="允许 AI 登记一个程序，不授予启动权限",Filter="本机程序 (*.exe)|*.exe",DereferenceLinks=false,RestoreDirectory=true}) {
            if(picker.ShowDialog(this)!=DialogResult.OK) return;
            var path=picker.FileName;
            if(!String.Equals(Path.GetExtension(path),".exe",StringComparison.OrdinalIgnoreCase) || path.StartsWith(@"\\") || new DriveInfo(Path.GetPathRoot(path)).DriveType!=DriveType.Fixed) { feedback.Text="请选择本机固定磁盘上的 EXE"; return; }
            var app=CreateApp(Path.GetFileNameWithoutExtension(path),path,"",Path.GetDirectoryName(path));
            if(!Managed(app) || apps.Any(x=>String.Equals(x.Path,path,StringComparison.OrdinalIgnoreCase))) { feedback.Text="受保护或已登记"; return; }
            if(ConfirmLocal("允许本机会话在 10 分钟内登记一次？不含启动权限。\n"+path))
                feedback.Text=Allow(app,"register")?"已允许登记，等待 AI 提交":"授权失败";
        }
    }
    void SetProfile(ProxyProfile p) {
        loading=true;
        try { presetBox.SelectedItem=p.Preset; typeBox.SelectedItem=p.Type; hostBox.Text=p.Host; portBox.Value=p.Port; }
        finally { loading=false; }
    }
    void ApplyProposal() {
        var before=GetProxy(false); var next=proposal;
        if(next==null || proposalBase!=LineKey(before)) { feedback.Text="草稿不存在或原线路已改变"; return; }
        if(!ConfirmLocal("只修改箩筐配置，不修改 Windows 代理。\n"+LineKey(before)+" → "+LineKey(next)+"\n保存后请自行核验线路。")) return;
        CommitReviewedProfile(before,next);
    }
    void CommitReviewedProfile(ProxyProfile before,ProxyProfile next) {
        if(next==null || proposal!=next || proposalBase!=LineKey(GetProxy(false))) throw new InvalidOperationException();
        try { SetProfile(next); SaveState(); }
        catch { SetProfile(before); throw; }
        RevokeAll(); checkedLine=null; RefreshEverything(); feedback.Text="已保存箩筐线路，未测试";
    }
    void MenuAction(ContextMenuStrip menu,string title,Action action) {
        menu.Items.Add(title,null,delegate {
            if(reviewing || launchInProgress || networkSwitchInProgress || (stateBlocked && title!="重试读取当前应用列表")) return;
            reviewing=true;
            try { action(); } catch { feedback.Text="操作失败，请检查配置与文件权限"; }
            finally { reviewing=false; }
        });
    }
    void CancelRoutes(BasketApp a) {
        if(a==laneApp) EndLaneGrant();
        permits.RemoveAll(x=>x.app==a && (x.op=="launch" || x.op=="direct" || x.op=="revoke"));
        LaunchTree active; if(trees.TryGetValue(a.Id,out active)) active.ClearReview();
        string job; if(routeJobs.TryGetValue(a.Id,out job)) revoked.Add(job);
    }
    bool Reviewable(string path) {
        var lower=Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        if(new[]{"anti-cheat","anti_cheat","easyanticheat","battleye","guard","security","defender","service","remote","skydive","mihomo","clash","proxifier","anydesk","teamviewer","todesk","sunlogin","vanguard","vgc","openvpn","rustdesk"}.Any(lower.Contains))return false;
        return Managed(new BasketApp{Path=path,Adapter="Generic"}) &&
            !apps.Any(x=>String.Equals(x.Path,path,StringComparison.OrdinalIgnoreCase) && !Managed(x));
    }
    bool ReviewGroup(BasketApp app,Func<string,bool> confirm) {
        LaunchTree tree;
        if(app==null || !Managed(app) || !Reviewable(app.Path) || !app.Enabled ||
           !trees.TryGetValue(app.Id,out tree) || revoked.Contains(tree.Id)) return false;
        var entries=tree.Candidates(app.Path,Reviewable);
        if(entries.Count==0 || entries.Count>64)return false;
        var images=entries.Select(x=>x.Image).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x=>x).ToArray();
        if(images.Length>12)return false;
        string prompt="本次启动 · "+app.Name+" · "+entries.Count+" 个进程\n"+
            "仅向本机 AI 分享以下现有进程的名称、PID、父子关系与网络快照，最长 10 分钟。不会启动程序或修改分流。\n\n"+
            String.Join("\n",images)+"\n\n请核对每一项，如含安全、远控或不认识的程序，请选否。可右键结束分析。";
        if(!confirm(prompt) || !apps.Contains(app) || !app.Enabled || !Managed(app) ||
           !trees.ContainsKey(app.Id) || trees[app.Id]!=tree || revoked.Contains(tree.Id) ||
           entries.Any(e=>!Reviewable(e.Image))) return false;
        if(!Audit("review-job",app.Id,tree.Id))return false;
        tree.Review(entries);
        return true;
    }
    void AddManagementMenu(ContextMenuStrip menu) {
        
        foreach(var mode in new[]{"proxy","direct"}) {
            string choice=mode;
            MenuAction(menu,choice=="proxy"?"预览代理方案":"预览直连方案",delegate {
                var app=GetSelectedApp();
                if(!Eligible(app)) { feedback.Text="仅支持白名单普通应用，控制通道不支持自动路由"; return; }
                Prune();
                var plan=Wire.Json.DeserializeObject(Plan(app.Id,choice)) as System.Collections.Generic.Dictionary<string,object>;
                var data=(System.Collections.Generic.Dictionary<string,object>)plan["data"];
                feedback.Text=(choice=="proxy"?"代理":"直连")+" · "+new System.Collections.Generic.Dictionary<string,string>{{"ready","可启动一次"},{"restart_required","需手动退出再启动"},{"manual_test_required","需手动测试线路"},{"approval_required","需授权"}}[(string)data["state"]]+" · 实际路径未验证";
            });
        }
        MenuAction(menu,"撤销选中应用的路由授权",delegate {
            var app=GetSelectedApp(); if(app==null) return;
            CancelRoutes(app); Audit("cancel-routes",app.Id,"-"); if(!pendingRestore) feedback.Text=app==laneApp?"已撤销授权，已恢复 HTTP":"已撤销授权，不改变运行中的进程";
        });
        MenuAction(menu,"分析本次启动的关联程序（只读 10 分钟）…",delegate {
            var app=GetSelectedApp();
            if(ReviewGroup(app,ConfirmLocal)) {
                feedback.Text="已授权本次关联分析，刷新进程树可查看当前连接";
                ShowTree();
            } else feedback.Text="未开启分析。请确认已专用启动普通应用且进程仍在运行。";
        });
        MenuAction(menu,"结束本次关联分析",delegate {
            var app=GetSelectedApp(); LaunchTree active;
            if(app!=null && trees.TryGetValue(app.Id,out active)) {
                active.ClearReview(); Audit("review-stop",app.Id,active.Id);
                feedback.Text="关联分析已结束，原有单独授权不变";
            }
        });
        MenuAction(menu,"浏览器直连与代理资料 · 切换共用或独立…",ToggleSharing);
        MenuAction(menu,"诊断游戏、Skydive 或 Edge…",delegate { using(var dialog=new SceneWindow())dialog.ShowDialog(this); });
        MenuAction(menu,"启动可切换线路的浏览器…",OpenLane);
        MenuAction(menu,"结束线路切换授权并恢复 HTTP",EndLaneGrant);
        MenuAction(menu,"选择该应用的 AI 权限…",AskPermissions);
        MenuAction(menu,"允许 AI 登记本机应用…",StageCandidate);
        MenuAction(menu,"允许 AI 提交一次回环线路草稿…",delegate {
            if(ConfirmLocal("允许本机会话在 10 分钟内提交一次回环线路草稿？需您另行确认才能保存。"))
                feedback.Text=Allow(null,"draft")?"已允许提交一次草稿":"授权失败";
        });
        MenuAction(menu,"审阅线路草稿…",ApplyProposal);
        MenuAction(menu,"撤销全部 AI 授权并丢弃草稿",RevokeAll);
        menu.Items.Add(new ToolStripSeparator());
        MenuAction(menu,"启用或禁用选中应用",delegate {
            var a=GetSelectedApp(); if(a==null) return;
            a.Enabled=!a.Enabled;
            try { SaveState(); } catch { a.Enabled=!a.Enabled; throw; }
            RevokeAll(); RefreshEverything();
        });
    }
}
