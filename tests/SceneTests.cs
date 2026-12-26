using System;
using System.Net;
using System.Net.Sockets;
using System.Windows.Forms;
using System.Linq;
internal static class SceneTests {
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);}
    [STAThread] static void Main(){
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
