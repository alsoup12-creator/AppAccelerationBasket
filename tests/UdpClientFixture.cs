using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

static class UdpClientFixture {
    static byte[] Read(Stream stream,int count){
        var data=new byte[count];
        for(int i=0;i<count;i++){
            int b=stream.ReadByte();
            if(b<0)throw new EndOfStreamException();
            data[i]=(byte)b;
        }
        return data;
    }
    static int Main(string[] args){
        int proxy=UInt16.Parse(args[0]), target=UInt16.Parse(args[1]);
        using(var control=new TcpClient())
        using(var udp=new UdpClient(new IPEndPoint(IPAddress.Loopback,0))){
            var payload=Encoding.ASCII.GetBytes(Guid.ParseExact(args[2],"N").ToString("N"));
            if(args.Length==4 && args[3]=="tcp"){
                control.Connect(IPAddress.Loopback,target);
                control.ReceiveTimeout=2500;
                var tcp=control.GetStream();
                tcp.Write(payload,0,payload.Length);
                Console.WriteLine(Encoding.ASCII.GetString(Read(tcp,38)));
                return 0;
            }
            int port=target;
            if(proxy!=0){
                control.Connect(IPAddress.Loopback,proxy);
                control.ReceiveTimeout=2000;
                var s=control.GetStream();
                s.Write(new byte[]{5,1,0},0,3);
                if(BitConverter.ToString(Read(s,2))!="05-00")return 1;
                s.Write(new byte[]{5,3,0,1,0,0,0,0,0,0},0,10);
                var reply=Read(s,10);
                if(BitConverter.ToString(reply,0,8)!="05-00-00-01-7F-00-00-01")return 2;
                port=reply[8]*256+reply[9];
                byte[] packet=new byte[payload.Length+10];
                new byte[]{0,0,0,1,127,0,0,1,(byte)(target>>8),(byte)target}.CopyTo(packet,0);
                payload.CopyTo(packet,10);payload=packet;
            }
            udp.Client.ReceiveTimeout=2000;
            udp.Connect(IPAddress.Loopback,port);
            udp.Send(payload,payload.Length);
            IPEndPoint ep=null;
            try{
                var data=udp.Receive(ref ep);
                Console.WriteLine(Encoding.ASCII.GetString(data,proxy==0?0:10,data.Length-(proxy==0?0:10)));
            }catch(SocketException e){
                if(e.SocketErrorCode!=SocketError.TimedOut)throw;
                Console.WriteLine("timeout");
            }
            return 0;
        }
    }
}
