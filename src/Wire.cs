using System;
using System.IO;
using System.IO.Pipes;
using System.Diagnostics;
using System.Text;
using System.Linq;
using System.Security.Principal;
using System.Web.Script.Serialization;
using System.Collections.Generic;
using System.Threading.Tasks;
using Map=System.Collections.Generic.Dictionary<string,object>;

internal static class Wire {
    internal static readonly Encoding Utf8=new UTF8Encoding(false,true);
    internal static readonly string[] Ops={"status","apps","diagnose","tree","launch","config","proxy","pending","capabilities","select","enable","disable","remove","register","normal","configure","draft","plan","direct","revoke","evidence","session","batch-preview","batch-apply","engine-status","engine-select"};
    internal static readonly string Pipe="Basket.017."+WindowsIdentity.GetCurrent().User.Value+"."+Process.GetCurrentProcess().SessionId+"."+
        BitConverter.ToString(System.Security.Cryptography.SHA256.Create().ComputeHash(Utf8.GetBytes(AppDomain.CurrentDomain.BaseDirectory.ToUpperInvariant()))).Substring(0,23);
    internal static JavaScriptSerializer Json { get { return new JavaScriptSerializer{MaxJsonLength=524288,RecursionLimit=16}; } }
    internal static string Result(string code,object data=null) {
        return Json.Serialize(new {schema=2,ok=code=="ok",code,data,routingVerified=false});
    }
    internal static bool Id(string value) {
        Guid g;
        return Guid.TryParseExact(value,"N",out g) && g.ToString("N")==value;
    }
    internal static string[] Fields(string op) {
        switch(op) { case "engine-status": return new[]{"id"}; case "engine-select": return new[]{"id","approval","lane"}; case "batch-preview": return new[]{"session","enable","disable","select"}; case "batch-apply": return new[]{"session","plan"};
        case "plan": return new[]{"id","mode"}; case "evidence": case "tree": case "config": return new[]{"id"};
        case "draft": return new[]{"approval","protocol","host","port"};
        case "configure": return new[]{"id","approval","lan"};
        case "revoke": case "direct": case "launch": case "normal": case "register": case "remove": case "enable": case "disable": case "select":
            return new[]{"id","approval"};
        default: return new string[0];
        }
    }
    internal static bool WriteOp(string op) { return op=="batch-apply" || Fields(op).Contains("approval"); }
    internal static bool Valid(string[] a) {
        if(a==null || a.Length==0 || !Ops.Contains(a[0])) return false;
        var fields=Fields(a[0]);
        if(a.Length!=fields.Length+1 || (a[0]=="batch-preview" && a.Sum(x=>x==null?0:x.Length)>960)) return false;
        for(int i=0;i<fields.Length;i++) {
            string s=a[i+1];
            if(s==null) return false;
            switch(fields[i]) {
            case "enable": case "disable": if(s!="-" && (s.Length>791 || !s.Split(',').All(Id))) return false; break;
            case "select": if(s!="-" && !Id(s)) return false; break;
            case "lan": if(s!="clear" && (s.Length==0 || s.Length>511 || s.Any(c=>"0123456789.,".IndexOf(c)<0))) return false; break;
            case "lane": if(s!="http" && s!="socks") return false; break;
            case "mode": if(s!="proxy" && s!="direct") return false; break; case "protocol": if(s!="HTTP" && s!="SOCKS5") return false; break;
            case "host": if(s!="127.0.0.1" && s!="::1") return false; break;
            case "port": int n; if(!Int32.TryParse(s,out n) || n<1 || n>65535 || n.ToString()!=s) return false; break;
            default: if(!Id(s)) return false; break;
            }
        }
        return true;
    }
    // Length-prefixed UTF-8. Never allocate from unchecked peer lengths.
    internal static void Send(Stream stream,string data) {
        byte[] bytes=Utf8.GetBytes(data);
        if(bytes.Length>262144) bytes=Utf8.GetBytes(Result("too_large"));
        stream.Write(BitConverter.GetBytes(bytes.Length),0,4);
        stream.Write(bytes,0,bytes.Length);
    }
    static byte[] Exact(Stream stream,int n) {
        byte[] b=new byte[n];
        for(int i=0;i<n;) {
            int got=stream.Read(b,i,n-i);
            if(got==0) throw new EndOfStreamException();
            i+=got;
        }
        return b;
    }
    internal static string Receive(Stream stream,int max) {
        int n=BitConverter.ToInt32(Exact(stream,4),0);
        if(n<1 || n>max) throw new InvalidDataException();
        return Utf8.GetString(Exact(stream,n));
    }
}