"""Real Chromium binaries, local-only data plane, synthetic state; no real account."""
from contextlib import ExitStack,contextmanager,closing
from pathlib import Path
from concurrent.futures import ThreadPoolExecutor
import http.client,http.server,os,sys,json,socket,subprocess,threading,time,uuid
import loopback as lab
root=Path(sys.argv[1]).resolve()
apps={'chrome':Path(os.environ['ProgramFiles'])/'Google/Chrome/Application/chrome.exe',
      'edge':Path(os.environ['ProgramFiles(x86)'])/'Microsoft/Edge/Application/msedge.exe'}
cases={}
live=sys.argv[2:]==['--live-veee']
def routes(selected):
    return {name:'VeeeSocks' if name==selected else 'VeeeHttp' for name in apps}
def require(ok,msg):
    if not ok:raise RuntimeError(msg)
class Site(http.server.BaseHTTPRequestHandler):
    def log_message(self,*args):pass
    def do_CONNECT(self):
        if self.server.role!='mock' or self.path not in (f'basket.test:{site.server_port}',f'127.0.0.1:{site.server_port}'):
            return self.send_error(403)
        self.connection.settimeout(32)
        self.send_response_only(200,'Connection established')
        self.end_headers()
        self.close_connection=False
        self.handle_one_request()
        self.close_connection=True
    def do_GET(self):
        path=self.path.removeprefix(f'http://basket.test:{site.server_port}')
        parts=path.split('/')
        if len(parts)<3 or parts[1]!='check' or parts[2] not in cases:return self.send_error(404)
        token=parts[2]
        row=cases[token]
        if self.server.role=='mock':
            row['proxy'].append(path)
            with closing(http.client.HTTPConnection('127.0.0.1',site.server_port,timeout=34)) as c:
                c.request('GET',path,headers={'X-Test-Hop':'mock'})
                body=c.getresponse().read()
        else:
            row['paths'].append((path,self.headers.get('X-Test-Hop','direct')))
            if len(parts)==3:
                row['arrived'].set()
                row['release'].wait(28)
                body=("<!doctype html><title>Basket test</title><script>"
                      "const prior=localStorage.getItem('basket');"
                      "if(!prior)localStorage.setItem('basket','"+row['name']+"');"
                      "const state=!prior?'new':prior==='"+row['name']+"'?'retained':'unexpected';"
                      "document.write('<img src=\"/check/"+token+"/'+state+'\">');"
                      "</script>").encode()
                if live:
                    body=body.replace(b'</script>',b"""</script><img referrerpolicy="no-referrer" src="https://www.microsoft.com/favicon.ico?check="""+row['round'].encode()+b"""" onload="this.onload=null;this.onerror=null;this.src='/check/"""+token.encode()+b"""/loaded'" onerror="this.onerror=null;this.onload=null;this.src='/check/"""+token.encode()+b"""/failed'">""")
            else:
                if parts[3] in ('loaded','failed'):row['image']=parts[3]
                else:row['state']=parts[3]
                body=b''
        self.send_response(200)
        self.send_header('Content-Type','text/html; charset=UTF-8' if len(parts)==3 else 'image/png')
        self.send_header('Cache-Control','no-store')
        self.send_header('Content-Length',str(len(body)))
        self.end_headers()
        self.wfile.write(body)

def serve(stack,role):
    srv=stack.enter_context(http.server.ThreadingHTTPServer(('127.0.0.1',0),Site))
    srv.role=role
    threading.Thread(target=srv.serve_forever,daemon=True).start()
    stack.callback(srv.shutdown)
    return srv

@contextmanager
def engine(label,selected):
    with socket.socket() as s:
        s.bind(('127.0.0.1',0));port=s.getsockname()[1]
    rule=f"  - 'AND,((DOMAIN,basket.test),(DST-PORT,{site.server_port}),(PROCESS-PATH,{apps[selected]})),TestMock'" if selected else ''
    cfg=root/'local.yaml'
    cfg.write_text(f"""mixed-port: {port}
allow-lan: false
bind-address: 127.0.0.1
mode: rule
find-process-mode: always
ipv6: false
log-level: info
hosts:
  basket.test: 127.0.0.1
tun:
  enable: false
dns:
  enable: false
proxies:
  - name: TestMock
    type: http
    server: 127.0.0.1
    port: {mock.server_port}
rules:
{rule}
  - 'AND,((DOMAIN,basket.test),(DST-PORT,{site.server_port})),DIRECT'
  - MATCH,REJECT
""",encoding='utf-8')
    if live:
        lines=cfg.read_text(encoding='utf-8').split('proxies:')[0]
        lines+='''proxies:
  - {name: VeeeHttp, type: http, server: 127.0.0.1, port: 15236}
  - {name: VeeeSocks, type: socks5, server: 127.0.0.1, port: 15235, udp: false}
rules:
'''
        for app,upstream in routes(selected).items():
            lines+=f"  - 'AND,((DOMAIN,www.microsoft.com),(DST-PORT,443),(PROCESS-PATH,{apps[app]})),{upstream}'\n"
        lines+=f"  - 'AND,((DOMAIN,basket.test),(DST-PORT,{site.server_port})),DIRECT'\n  - MATCH,REJECT\n"
        cfg.write_text(lines,encoding='utf-8')
    with (root/(label+'.log')).open('wb') as out:
        p=subprocess.Popen([lab.engine,'-d',root,'-f',cfg],cwd=root,stdout=out,stderr=out,creationflags=subprocess.CREATE_NO_WINDOW)
        try:
            for _ in range(100):
                require(p.poll() is None,'engine exited')
                try:
                    with socket.create_connection(('127.0.0.1',port),.15):break
                except OSError:time.sleep(.05)
            else:raise RuntimeError('no engine')
            yield port
        finally:
            if p.poll() is None:p.terminate()
            p.wait(5)

def launch(label,app,port,selected,barrier):
    folder=root/app
    token=uuid.uuid4().hex
    row=cases[token]=dict(arrived=threading.Event(),release=threading.Event(),paths=[],proxy=[],name=app,round=label)
    cmd=[folder/'应用加速箩筐.exe',app,token,str(site.server_port),str(port)]
    p=subprocess.Popen(cmd,cwd=folder,creationflags=subprocess.CREATE_NO_WINDOW)
    try:
        for _ in range(160):
            if row['arrived'].wait(.1):break
            require(p.poll() is None,'browser exited before arrival')
        require(row['arrived'].is_set(),'page timeout')
        barrier.wait(15)
        (folder/(token+'.observe')).touch()
        for _ in range(60):
            if (folder/(token+'.id')).exists():break
            time.sleep(.1)
        require((folder/(token+'.id')).exists(),'review unavailable')
        ps=f'& ./Measure-BasketTask.ps1 -Name {app} -Samples 3 | ConvertTo-Json -Depth 8 -Compress'
        m=json.loads(subprocess.check_output(['pwsh.exe','-NoProfile','-NonInteractive','-Command',ps],
            cwd=folder,timeout=14,creationflags=subprocess.CREATE_NO_WINDOW))
        plan=m['trialPlan']
        require(plan['state']=='candidate' and plan['reviewedSameImage']>1 and plan['ruleScope']=='image_path_not_window','process grouping failed: '+str(plan))
        require(any(n['pid']==plan['pid'] and n['name']==apps[app].stem for n in m['nodes']),'candidate mismatch')
        print(label,app,'members',len(m['nodes']),'proxy samples',[n['proxySamples'] for n in m['nodes'] if n['proxySamples']],m['trialPlan'],flush=True)
    finally:
        row['release'].set()
        rc=p.wait(timeout=52)
    require(rc==0,'browser did not exit normally')
    expected='mock' if not live and selected==app else 'direct'
    if live:
        require(row.get('image')=='loaded','public image not decoded: '+str(row.get('image')))
        print('HTTPS image decoded',label,app,flush=True)
    print(label,app,'hops',[x[1] for x in row['paths']],'storage',row.get('state'),flush=True)
    require(row.get('state')==('new' if label=='baseline' else 'retained'),'state mismatch')
    require(len(row['paths'])==(3 if live else 2) and all(h==expected for _,h in row['paths']),'route mismatch')
    require(row['proxy']==([x[0] for x in row['paths']] if expected=='mock' else []),'upstream mismatch')
    return m

with ExitStack() as stack:
    site=serve(stack,'origin')
    mock=serve(stack,'mock')
    for app in apps:
        d=root/app
        d.mkdir()
        for file in ('应用加速箩筐.exe','basketctl.exe','Measure-BasketTask.ps1'):
            (d/file).write_bytes((root/file).read_bytes())
    approved={}
    for label,selected in [('baseline',None),('chrome-only','chrome'),('edge-only','edge'),('withdrawn',None)]:
        if selected:require(approved.get(selected),'no candidate, stopping trial')
        with engine(label,selected) as port, ThreadPoolExecutor(max_workers=2) as pool:
            barrier=threading.Barrier(2)
            jobs={name:pool.submit(launch,label,name,port,selected,barrier) for name in apps}
            for name in apps:
                m=jobs[name].result()
                if label=='baseline':
                    plan=m['trialPlan']
                    approved[name]=plan['state']=='candidate' and any(n['pid']==plan['pid'] and n['name']==apps[name].stem for n in m['nodes'])
        if live:
            log=(root/(label+'.log')).read_text(encoding='utf-8',errors='replace').splitlines()
            for name,route in routes(selected).items():
                matches=[line for line in log if 'www.microsoft.com:443' in line and '('+apps[name].name+')' in line]
                require(matches and all('using '+route in line for line in matches),'unconfirmed flow '+label+' '+name)
                print('PASS routing',label,name,route,flush=True)
    print('PASS 8 HTTPS image checks and route matches' if live else 'PASS 8 browser sessions, 16 local requests, isolated state and withdrawal')


