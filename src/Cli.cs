using System;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Diagnostics;
using System.Linq;
using Map=System.Collections.Generic.Dictionary<string,object>;

internal static class Cli {
    [DllImport("kernel32.dll")]
    static extern bool GetNamedPipeServerProcessId(SafePipeHandle h,out int pid);
    static string Call(string[] a) {
        if(!Wire.Valid(a)) return Wire.Result("invalid_arguments");
        using(var p=new NamedPipeClientStream(".",Wire.Pipe,PipeDirection.InOut,PipeOptions.Asynchronous,TokenImpersonationLevel.Identification)) {
            var task=Task.Run(delegate {
                try {
                    p.Connect(1200);
                    int pid;
                    if(!GetNamedPipeServerProcessId(p.SafePipeHandle,out pid)) return Wire.Result("untrusted_host");
                    using(var host=Process.GetProcessById(pid))
                        if(!String.Equals(host.MainModule.FileName,Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"应用加速箩筐.exe"),StringComparison.OrdinalIgnoreCase))
                            return Wire.Result("untrusted_host");
                    Wire.Send(p,Wire.Json.Serialize(a));
                    return Wire.Json.Serialize(Wire.Json.Deserialize<Map>(Wire.Receive(p,262144)));
                } catch(TimeoutException) { return Wire.Result("offline"); }
                catch { return Wire.Result(Wire.WriteOp(a[0])?"outcome_unknown":"disconnected"); }
            });
            return task.Wait(6000)?task.Result:Wire.Result(Wire.WriteOp(a[0])?"outcome_unknown":"timeout");
        }
    }
    static object Get(Map m,string key) { object v; return m!=null && m.TryGetValue(key,out v)?v:null; }
    static object Schema(string key) {
        switch(key) {
        case "port": return new {type="integer",minimum=1,maximum=65535};
        case "enable": case "disable": return new {type="string",pattern="^(-|[a-f0-9]{32}(,[a-f0-9]{32}){0,23})$",description="CSV of approved ids, or - for no change"};
        case "select": return new {type="string",pattern="^(-|[a-f0-9]{32})$"};
        case "lane": return new {type="string",@enum=new[]{"http","socks"}};
        case "mode": return new {type="string",@enum=new[]{"proxy","direct"}}; case "protocol": return new {type="string",@enum=new[]{"HTTP","SOCKS5"}};
        case "host": return new {type="string",@enum=new[]{"127.0.0.1","::1"}};
        case "lan": return new {type="string",maxLength=511,description="Comma-separated private IPv4s, or clear"};
        default: return new {type="string",pattern="^[a-f0-9]{32}$"};
        }
    }
    static object Tool(string op) {
        string[] names=Wire.Fields(op);
        return new {name=op,description=new[]{"Read preview status","List entries and scoped approvals","Last manual handshake, passive","Read last dedicated job","Dedicated launch once, explicit consent only","Read one entry","Read redacted app proxy and draft","Read approved registration candidates and draft permission","Discover supported operations","Select entry","Enable entry","Disable future launches","Remove registration only","Register GUI-approved candidate","Launch normally once without changing system network","Set private IPv4 bypass list for next launch","Stage local proxy proposal for human review only","Preview per-app route for next launch","Start once requesting direct access","Cancel remaining route grants, leave processes untouched","Read scoped job and network component hints","Read current GUI-approved task scope and enabled states","Preview explicit changes within this session, - leaves a field alone","Commit one reviewed plan for next launch, no process changes","Read dedicated browser engine selector and current grant","Switch new proxy connections for one GUI-approved browser session"}[Array.IndexOf(Wire.Ops,op)],
            annotations=new {readOnlyHint=!Wire.WriteOp(op),destructiveHint=op=="remove",idempotentHint=true},
            inputSchema=new {type="object",properties=names.ToDictionary(n=>n,n=>Schema(n)),required=names,additionalProperties=false}};
    }
    static string Error(object id,int code,string message) {
        return Wire.Json.Serialize(new {jsonrpc="2.0",id,error=new {code,message}});
    }
    static bool initialized;
    static string Rpc(string line) {
        Map r;
        try { r=Wire.Json.DeserializeObject(line) as Map; }
        catch { return Error(null,-32700,"Parse error"); }
        object id=Get(r,"id");
        string method=Get(r,"method") as string;
        if(method==null || (Get(r,"jsonrpc") as string)!="2.0" || (r.ContainsKey("id") && !(id is int || id is long || id is string)))
            return Error(null,-32600,"Invalid request");
        if(!r.ContainsKey("id")) return null;
        Map p=Get(r,"params") as Map;
        object result;
        if(method=="initialize") {
            string v=Get(p,"protocolVersion") as string;
            if(!new[]{"2024-11-05","2025-03-26","2025-06-18","2025-11-25"}.Contains(v)) v="2025-06-18";
            result=new {protocolVersion=v,capabilities=new {tools=new {}},serverInfo=new {name="basket",version="0.1.28"}};
            initialized=true;
        } else if(method=="ping") result=new {};
        else if(!initialized) return Error(id,-32002,"Initialize first");
        else if(method=="tools/list") result=new {tools=Wire.Ops.Select(Tool).ToArray()};
        else if(method=="tools/call") {
            string op=Get(p,"name") as string;
            if(!Wire.Ops.Contains(op)) return Error(id,-32602,"Unknown tool");
            var args=p.ContainsKey("arguments")?Get(p,"arguments") as Map:new Map();
            var keys=Wire.Fields(op);
            if(args==null || args.Count!=keys.Length || keys.Any(k=>k=="port"?!(Get(args,k) is int):!(Get(args,k) is string))) return Error(id,-32602,"Invalid arguments");
            var argv=new[]{op}.Concat(keys.Select(k=>Get(args,k).ToString())).ToArray();
            if(!Wire.Valid(argv)) return Error(id,-32602,"Invalid arguments");
            string text=Call(argv);
            var data=Wire.Json.Deserialize<Map>(text);
            result=new {content=new[]{new {type="text",text}},structuredContent=data,isError=!true.Equals(Get(data,"ok"))};
        } else return Error(id,-32601,"Method not found");
        return Wire.Json.Serialize(new {jsonrpc="2.0",id,result});
    }
    static void Stdio() {
        using(var input=new BufferedStream(Console.OpenStandardInput())) {
            byte[] buffer=new byte[16384];
            int n=0,b;
            while((b=input.ReadByte())!=-1) {
                if(b!=10) { if(n<buffer.Length) buffer[n]=(byte)b; if(n<=buffer.Length) n++; continue; }
                string response;
                try { response=n>buffer.Length?Error(null,-32600,"Frame too large"):Rpc(Wire.Utf8.GetString(buffer,0,n)); }
                catch { response=Error(null,-32700,"Invalid frame"); }
                if(response!=null) Console.WriteLine(response);
                n=0;
            }
        }
    }
    static int Main(string[] a) {
        Console.OutputEncoding=Wire.Utf8;
        if(a.Length==1 && a[0]=="mcp") { Stdio(); return 0; }
        string result=Call(a);
        Console.WriteLine(result);
        return true.Equals(Get(Wire.Json.Deserialize<Map>(result),"ok"))?0:1;
    }
}