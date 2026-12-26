using System;
using System.Net;
using System.Net.Sockets;
using System.Windows.Forms;
using System.Linq;
internal static class SceneTests {
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);}
    [STAThread] static void Main(){
        var display=new SceneTrace.Row{seen=1,localHttp=2,localSocks=3,loop=4,other=5,udp=6,waitingLocal=7,waiting=8};
        Check(display.Summary()=="出现 1 次｜HTTP 2 · SOCKS 3 · 其他本机 4 · 非回环 5 · UDP 绑定 6 · 等待建立（本机 / 非回环） 7 / 8","counter labels and values");
        var overlap=new SceneTrace(1);
        var verified=new System.Collections.Generic.Dictionary<int,SceneTrace.Row>{{1,overlap.rows["GTA5"]},{2,overlap.rows["Steam"]}};
        var a=new PackagedProxy.Connection{Pid=1,Address="192.0.2.7",Port=443};
        var b=new PackagedProxy.Connection{Pid=2,Address="::ffff:192.0.2.7",Port=80};
        overlap.CheckOverlap(verified,new[]{a});
        overlap.CheckOverlap(verified,new[]{b});
        Check(overlap.sharedSamples==0,"do not combine snapshots");
        b.Connecting=true;overlap.CheckOverlap(verified,new[]{a,b});
        Check(overlap.sharedSamples==0,"ignore pending address");
        b.Connecting=false;b.Pid=3;overlap.CheckOverlap(verified,new[]{a,b});
        Check(overlap.sharedSamples==0,"ignore outside scope");
        b.Pid=2;overlap.CheckOverlap(verified,new[]{a,b,b});
        Check(overlap.sharedSamples==1 && overlap.Report().Contains("仅按地址") && !overlap.Report().Contains("192.0.2.7"),"same IP different ports, no address disclosure");
        a.Address=b.Address="127.0.0.1";overlap.CheckOverlap(verified,new[]{a,b});
        Check(overlap.sharedSamples==1,"exclude loopback");
        var pending=new SceneTrace(2);
        var rowSky=pending.rows["Skydive"];rowSky.seen=1;
        rowSky.Add("127.0.0.1",15236,true);rowSky.Add("192.0.2.3",443,true);
        Check(rowSky.localHttp==0 && rowSky.other==0 && rowSky.waiting==1 && rowSky.waitingLocal==1 && pending.Report().Contains("等待建立"),"pending SYN isolated from established");
        Check(BasketForm.CheckUdpReply(new System.IO.MemoryStream(new byte[]{5,0,0,1,127,0,0,1,0,42})).Contains("接受"),"UDP associate accepted");
        Check(BasketForm.CheckUdpReply(new System.IO.MemoryStream(new byte[]{5,7,0,1})).Contains("不支持"),"UDP unsupported command");
        Check(BasketForm.CheckUdpReply(new System.IO.MemoryStream(new byte[]{5,2,0,1})).Contains("拒绝"),"UDP policy refusal");
        Check(BasketForm.CheckUdpReply(new System.IO.MemoryStream(new byte[]{5,0,0,3,1,97,0,0})).Contains("未返回有效"),"no relay port");
        bool truncated=false;
        try{BasketForm.CheckUdpReply(new System.IO.MemoryStream(new byte[]{5,0,0,4,0}));}catch(System.IO.EndOfStreamException){truncated=true;}
        Check(truncated,"short reply");
        var maple=new SceneTrace(0);
        maple.rows["Steam"].Add("127.0.0.1",15236);
        maple.rows["Steam"].seen=1;
        Check(maple.Report().Contains("未观察到目标进程") && maple.Report().Contains("仅相关程序"),"launcher alone");
        var gta=new SceneTrace(1);
        var game=gta.rows["GTA5_Enhanced"];game.seen=1;game.udp=2;
        game.Add("192.0.2.2",15236);game.Add("127.0.0.1",54321);
        Check(game.other==1 && game.loop==1 && gta.Report().Contains("未看到目标连接"),"non-loopback same port and UDP not proof");
        game.Add("::1",15235);
        Check(game.localSocks==1 && gta.Report().Contains("公网出口未知"),"IPv6 loopback");
        game.unknown=true;
        Check(gta.Report().Contains("部分数据缺失"),"partial snapshot");
        var sky=new SceneTrace(2);
        sky.rows["Skydive"].seen=1;sky.rows["Skydive"].Add("127.0.0.1",15236);
        Check(sky.Report().Contains("收到回复") && !sky.Report().Contains("127.0.0.1"),"Skydive command unconfirmed, redacted");
        var edge=new SceneTrace(3);
        edge.rows["msedge"].seen=1;edge.rows["msedge"].Add("127.0.0.1",15236);
        Check(edge.Report().Contains("控制端连接") && edge.Report().Contains("无法从这些计数"),"Edge connection cannot prove Dot control");
        using(var window=new SceneWindow()){
            var bar=window.Controls.OfType<FlowLayoutPanel>().Single();
            var choice=bar.Controls.OfType<ComboBox>().Single();
            for(int i=0;i<4;i++){
                choice.SelectedIndex=i;
                var trace=new SceneTrace(i);
                trace.Capture();
                Check(trace.samples==1 && window.Controls.OfType<TextBox>().Single().Text.Contains(trace.rows.Keys.First()),"scene scope "+i+"; Veee ready="+trace.ready);
            }
        }
        var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
        try{
            using(var client=new TcpClient())
            using(var udp=new UdpClient(new IPEndPoint(IPAddress.Loopback,0))){
                client.Connect((IPEndPoint)listener.LocalEndpoint);
                using(var server=listener.AcceptTcpClient()){
                    var self=new SceneTrace(2);
                    self.rows.Add("SceneTests",new SceneTrace.Row());
                    self.Capture();
                    var row=self.rows["SceneTests"];
                    Check(row.seen==1 && row.loop>=2 && row.udp>=1 && !row.unknown,"real loopback sockets, TCP and UDP owner");
                }
            }
        }finally{listener.Stop();}
    }
}
