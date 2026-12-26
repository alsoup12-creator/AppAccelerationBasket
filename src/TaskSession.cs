using System;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Drawing;
using System.Collections.Generic;
using System.Windows.Forms;
using Map=System.Collections.Generic.Dictionary<string,object>;

internal sealed partial class BasketForm {
    // Mutations and grant checks run on the existing UI thread.
    sealed class TaskSession {
        internal string id=Guid.NewGuid().ToString("N"), disk, binding;
        internal DateTime until;
        internal Stopwatch age=Stopwatch.StartNew();
        internal BasketApp[] scope;
        internal string[] ops;
        internal int generation;
        internal Dictionary<string,Batch> plans=new Dictionary<string,Batch>();
    }
    sealed class Batch {
        internal int generation;
        internal string[] on,off;
        internal string select,receipt;
    }
    TaskSession taskScope;
    string ended="off";
    bool busyBatch;
    bool SessionCandidate(BasketApp a) {
        if(a==null || !Managed(a) || !Wire.Id(a.Id) || apps.Count(x=>x.Id==a.Id)!=1 ||
           !(a.Adapter=="Generic" || a.Adapter=="Browser" || a.Adapter=="Discord")) return false;
        var file=Path.GetFileNameWithoutExtension(a.Path).ToLowerInvariant();
        return !new[]{"remote","security","defender","antivirus","anti-cheat","service","anydesk","teamviewer","rustdesk","mstsc","winvnc","sunlogin","todesk","openai"}.Any(file.Contains)
            && a.Path.IndexOf(@"\Windows\",StringComparison.OrdinalIgnoreCase)<0;
    }
    string ScopeBinding(TaskSession s) {
        return Wire.Json.Serialize(new {entries=s.scope,line=GetProxy(false)});
    }
    void EndTask(string reason) {
        if(taskScope==null) return;
        taskScope=null; ended=reason;
        Audit("session-end",reason,"-");
        Text="应用加速箩筐 v0.1.25 增强版 · 预览";
        feedback.Text="AI 管理会话已结束，已保存的名单保持不变";
    }
    void CheckTask() {
        var s=taskScope; if(s==null) return;
        if(s.age.ElapsedMilliseconds>=600000 || DateTime.UtcNow>=s.until) {EndTask("expired");return;}
        try {
            if(stateBlocked || diskRevision!=s.disk || Revision()!=s.disk ||
               s.scope.Any(x=>!apps.Contains(x) || !SessionCandidate(x)) || ScopeBinding(s)!=s.binding)
                EndTask("state_changed");
        } catch { EndTask("state_unavailable"); }
    }
    void BeginTask(BasketApp[] entries,string[] ops,DateTime until) {
        if(entries.Length<1 || entries.Length>24 || entries.Distinct().Count()!=entries.Length ||
            entries.Any(a=>!apps.Contains(a) || !SessionCandidate(a)) || ops.Length==0 ||
            ops.Any(o=>o!="select" && o!="enable" && o!="disable") || stateBlocked ||
            until<=DateTime.UtcNow || until>DateTime.UtcNow.AddMinutes(10) ||
            diskRevision==null || diskRevision!=Revision()) throw new InvalidOperationException();
        var next=new TaskSession{scope=entries,ops=ops,until=until,disk=diskRevision};
        next.binding=ScopeBinding(next);
        if(!Audit("session-open",String.Join(",",entries.Select(a=>a.Id)),String.Join(",",ops)+" until="+until.ToString("o")))
            throw new IOException();
        EndTask("replaced");
        taskScope=next;
        Text="应用加速箩筐 v0.1.25 · AI 管理中 "+entries.Length+" 项 · "+until.ToLocalTime().ToString("HH:mm:ss")+" 到期";
        feedback.Text="会话仅管理名单，右键可随时结束";
    }
    void TaskDialog() {
        CheckTask();
        var entries=apps.Where(SessionCandidate).ToArray();
        if(entries.Length==0){feedback.Text="请先登记可管理的普通应用";return;}
        var before=Wire.Json.Serialize(entries);
        var deadline=DateTime.UtcNow.AddMinutes(10);
        using(var box=new Form{Text="AI 管理会话 · 仅限普通登记项",Name="BasketSession",Font=Font,StartPosition=FormStartPosition.CenterParent,ClientSize=new Size(700,445),FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false}) {
            var list=new CheckedListBox{Name="targets",Left=16,Top=54,Width=668,Height=224,CheckOnClick=true,HorizontalScrollbar=true};
            foreach(var a in entries) list.Items.Add(a.Name+"   ·   "+a.Path+"   ["+a.Id+"]",false);
            var select=new CheckBox{Text="选择应用",Name="select",Left=18,Top=284,Width=140};
            var on=new CheckBox{Text="启用下次启动",Name="enable",Left=174,Top=284,Width=170};
            var off=new CheckBox{Text="禁用下次启动",Name="disable",Left=370,Top=284,Width=180};
            var ok=new Button{Name="approve",Text="批准会话",Left=433,Top=394,Width=120,Height=34,Enabled=false,DialogResult=DialogResult.OK};
            var cancel=new Button{Name="cancel",Text="取消",Left=565,Top=394,Width=118,Height=34,DialogResult=DialogResult.Cancel};
            box.CancelButton=cancel;
            var info=new Label{Left=16,Top=318,Width=670,Height=70};
            Action update=delegate {
                int n=list.CheckedItems.Count;
                ok.Enabled=n>0 && n<=24 && (select.Checked || on.Checked || off.Checked) && DateTime.UtcNow<deadline;
                info.Text="已选 "+n+" 项（最多 24）。批准后可重复操作，到 "+deadline.ToLocalTime().ToString("HH:mm:ss")+" 截止。\n当前用户本机会话共享。仅影响名单，不启动或关闭程序，不改网络。\n请勿选择宿主、远控、安全程序或系统服务。批准将替换当前会话。";
            };
            list.ItemCheck+=delegate{box.BeginInvoke(update);};
            foreach(var c in new[]{select,on,off}) c.CheckedChanged+=delegate{update();};
            box.Controls.AddRange(new Control[]{new Label{Text="勾选允许管理的应用和操作。未勾选的应用保持原状。",Left=16,Top=16,Width=670,Height=30},list,select,on,off,info,ok,cancel});
            update();
            if(box.ShowDialog(this)!=DialogResult.OK || before!=Wire.Json.Serialize(entries)) return;
            BeginTask(list.CheckedIndices.Cast<int>().Select(i=>entries[i]).ToArray(),
                new[]{select,on,off}.Where(c=>c.Checked).Select(c=>c.Name).ToArray(),deadline);
        }
    }
    void TaskMenu(ContextMenuStrip menu) {
        menu.Items.Add(new ToolStripSeparator());
        MenuAction(menu,"AI 管理会话…",TaskDialog);
        MenuAction(menu,"查看当前会话范围",delegate {
            CheckTask(); var s=taskScope;
            if(s==null) {feedback.Text="没有有效的 AI 管理会话"; return;}
            var names=s.ops.Select(x=>x=="select"?"选择":x=="enable"?"启用":"禁用");
            MessageBox.Show(this,"允许重复"+String.Join("、",names)+"，截至 "+s.until.ToLocalTime().ToString("HH:mm:ss")+"\n"+
                String.Join("\n",s.scope.Select(x=>x.Name+" · "+x.Id)), "当前会话范围");
        });
        MenuAction(menu,"结束 AI 管理会话",delegate{EndTask("revoked");});
        refreshTimer.Tick+=delegate{CheckTask();};
        FormClosed+=delegate{EndTask("closed");};
    }
    static string[] BatchIds(string value){return value=="-"?new string[0]:value.Split(',');}
    object[] TaskRows(TaskSession s,Batch b) {
        return s.scope.Select(x=>(object)new{id=x.Id,name=x.Name,enabled=x.Enabled,selected=GetSelectedApp()==x,
            nextEnabled=b==null?x.Enabled:b.on.Contains(x.Id)?true:b.off.Contains(x.Id)?false:x.Enabled,
            nextSelected=b==null || b.select=="-"?GetSelectedApp()==x:b.select==x.Id}).ToArray();
    }
    string TaskControl(string[] a) {
        CheckTask();
        var s=taskScope;
        if(a[0]=="session") {
            if(s==null) return Wire.Result("ok",new {active=false,reason=ended});
            return Wire.Result("ok",new {active=true,session=s.id,expiresUtc=s.until.ToString("o"),operations=s.ops,
                generation=s.generation,entries=TaskRows(s,null),launchAllowed=false,networkAllowed=false});
        }
        if(s==null || a[1]!=s.id) {Audit("session-denied","scope","-");return Wire.Result("session_inactive");}
        if(reviewing || !Enabled || busyBatch || loading || launchInProgress || networkSwitchInProgress || launchReceiptPending) return Wire.Result("busy");
        if(a[0]=="batch-preview") {
            var b=new Batch{on=BatchIds(a[2]),off=BatchIds(a[3]),select=a[4],generation=s.generation};
            var ids=b.on.Concat(b.off).ToArray();
            if(ids.Distinct().Count()!=ids.Length || (ids.Length==0 && b.select=="-")) return Wire.Result("invalid_arguments");
            if(ids.Concat(BatchIds(b.select)).Any(id=>!s.scope.Any(x=>x.Id==id)) ||
               (b.on.Length>0 && !s.ops.Contains("enable")) || (b.off.Length>0 && !s.ops.Contains("disable")) ||
               (b.select!="-" && !s.ops.Contains("select"))) {
                Audit("session-denied","outside_scope","-");return Wire.Result("outside_scope");
            }
            if(s.plans.Count>=128) s.plans.Remove(s.plans.Keys.First());
            string plan=Guid.NewGuid().ToString("N");
            s.plans.Add(plan,b);
            return Wire.Result("ok",new {plan,generation=s.generation,entries=TaskRows(s,b),liveChanged=false});
        }
        Batch change;
        if(!s.plans.TryGetValue(a[2],out change)) return Wire.Result("unknown_plan");
        if(change.receipt!=null) return change.receipt;
        if(change.generation!=s.generation) return Wire.Result("stale_plan");
        busyBatch=true;
        try { return CommitBatch(s,change,a[2]); }
        finally {busyBatch=false;}
    }
    void SetTaskSelection(BasketApp entry) {
        loading=true;
        try {
            if(entry==null) appList.SelectedItems.Clear(); else SelectApp(entry);
            if(GetSelectedApp()!=entry) throw new InvalidOperationException();
        } finally {loading=false;}
    }
    string CommitBatch(TaskSession s,Batch b,string plan) {
        var touched=s.scope.Where(a=>b.on.Contains(a.Id)||b.off.Contains(a.Id)).ToArray();
        var previous=GetSelectedApp();
        var next=b.select=="-"?previous:s.scope.Single(x=>x.Id==b.select);
        string details="on="+String.Join(",",b.on)+" off="+String.Join(",",b.off)+" select="+b.select;
        if(!Audit("batch-intent",details,plan)) { EndTask("audit_failed"); return Wire.Result("audit_failed"); }
        b.receipt=Wire.Result("outcome_unknown");
        try {
            string json=null;
            if(touched.Any(x=>x.Enabled!=b.on.Contains(x.Id))) {
                var doc=Document(ReadDocument(stateFile),false);
                var raw=doc["Apps"] as object[] ?? new object[]{doc["Apps"]};
                foreach(var app in touched) {
                    var row=raw.Cast<Map>().Single(m=>m.Any(k=>k.Key.Equals("Id",StringComparison.OrdinalIgnoreCase) && (k.Value as string)==app.Id));
                    var key=row.Keys.SingleOrDefault(k=>k.Equals("Enabled",StringComparison.OrdinalIgnoreCase))??"Enabled";
                    row[key]=b.on.Contains(app.Id);
                }
                doc["Apps"]=raw;
                json=new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(doc);
            }
            CheckTask();
            if(taskScope!=s) return Wire.Result("session_inactive");
            if(next!=previous) SetTaskSelection(next);
            if(json!=null) AtomicState(json);
        } catch {
            if(GetSelectedApp()!=previous) SetTaskSelection(previous);
            Audit("batch-rollback","failed",plan);
            return b.receipt=Wire.Result("save_failed");
        }
        foreach(var x in touched) x.Enabled=b.on.Contains(x.Id);
        permits.RemoveAll(x=>touched.Contains(x.app) && (x.op=="launch" || x.op=="normal" || x.op=="direct"));
        s.disk=diskRevision; s.binding=ScopeBinding(s); s.generation++;
        if(next!=previous || (next!=null && !next.Enabled)) {launchButton.Enabled=false; normalLaunchButton.Enabled=false;}
        feedback.Text="名单已更新，未启动或停止进程";
        bool audited=Audit("batch-done",details,plan); if(!audited) EndTask("audit_failed");
        return b.receipt=Wire.Result("ok",new {plan,generation=s.generation,persisted= touched.Length>0,
            entries=TaskRows(s,null),liveChanged=false,audited});
    }
}