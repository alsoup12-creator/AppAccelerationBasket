// Explicit opt-in integration test; never linked into the application.
using System;
internal sealed partial class BasketForm {
    static int Main(){
        foreach(string protocol in new[]{"HTTP","SOCKS5"}){
            var p=new ProxyProfile{Type=protocol,Host="127.0.0.1",Port=protocol=="HTTP"?15236:15235};
            foreach(string target in new[]{"github.com","www.microsoft.com"}){
                var r=CheckHttps(p,target);
                Console.WriteLine(protocol+" "+target+" "+r.stage+" status="+r.status+" validated="+r.certificateValidated);
                if(!r.certificateValidated || r.status!=200 || r.stage!="response") return 1;
            }
        }
        return 0;
    }
}
