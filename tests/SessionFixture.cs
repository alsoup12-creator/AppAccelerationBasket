using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Drawing;
using System.Collections.Generic;

internal sealed partial class BasketForm {
    [STAThread] static void Main() {
        Application.EnableVisualStyles();
        string dir=Application.StartupPath;
        try {
            var mock=new SystemProxySession(Path.Combine(dir,"mock.json"),()=>new ProxySnapshot{Flags=1},x=>{throw new Exception("unexpected write");},(k,v)=>{});
            using(var f=new BasketForm(dir,mock,(k,v)=>{})) {
                f.refreshTimer.Stop();
                if(f.apps.Count==0) {
                    for(int i=1;i<=4;i++) f.apps.Add(new BasketApp{Id=i.ToString("x32"),Name="Synthetic"+i,Adapter="Generic",Enabled=i!=2,ManualOnly=i==4,Path=Path.Combine(dir,"Synthetic"+i+".exe")});
                    f.SaveState(); f.RebuildList();
                }
                var handle=f.Handle; var list=f.appList.Handle;
                f.EnableControl();
                Action<string> click=label=>f.appList.ContextMenuStrip.Items.Cast<ToolStripItem>().Single(t=>t.Text==label).PerformClick();
                var timer=new System.Windows.Forms.Timer{Interval=40};
                var until=DateTime.UtcNow.AddMinutes(2);
                timer.Tick+=delegate {
                    if(File.Exists(Path.Combine(dir,"stop")) || DateTime.UtcNow>=until){Application.ExitThread();return;}
                    string cmd=Path.Combine(dir,"event");
                    if(!File.Exists(cmd))return;
                    timer.Stop();
                    string op=File.ReadAllText(cmd).Trim(); File.Delete(cmd);
                    try {
                        if(op=="grant" || op=="limited" || op=="cancel") {
                            var prompt=new System.Windows.Forms.Timer{Interval=80};
                            prompt.Tick+=delegate {
                                var dialog=Application.OpenForms["BasketSession"];
                                if(dialog==null)return;
                                prompt.Stop();
                                var checks=(CheckedListBox)dialog.Controls["targets"];
                                if(checks.Items.Count!=3 || ((Button)dialog.Controls["approve"]).Enabled) {
                                    dialog.DialogResult=DialogResult.Cancel; return;
                                }
                                checks.SetItemChecked(0,true); checks.SetItemChecked(1,true);
                                foreach(string field in new[]{"select","enable","disable"})
                                    ((CheckBox)dialog.Controls[field]).Checked=op!="limited" || field=="select";
                                ((Button)dialog.Controls[op=="cancel"?"cancel":"approve"]).PerformClick();
                            };
                            prompt.Start(); click("AI 管理会话…"); prompt.Dispose();
                        } else if(op=="revoke") click("结束 AI 管理会话");
                        else if(op=="expire") f.taskScope.until=DateTime.UtcNow.AddSeconds(-1);
                        else if(op=="change") f.apps[0].Arguments="synthetic-change";
                        else if(op=="new") f.apps.Add(new BasketApp{Id=5.ToString("x32"),Name="Synthetic5",Path=Path.Combine(dir,"Synthetic5.exe"),Adapter="Generic"});
                        else throw new Exception("unknown fixture event");
                        File.WriteAllText(Path.Combine(dir,"ack"),op);
                    } catch(Exception ex) {File.WriteAllText(Path.Combine(dir,"error"),ex.ToString()); Application.ExitThread();}
                    timer.Start();
                };
                timer.Start(); File.WriteAllText(Path.Combine(dir,"ready"),"ok"); Application.Run();
            }
        } catch(Exception e){File.WriteAllText(Path.Combine(dir,"error"),e.ToString());}
    }
}