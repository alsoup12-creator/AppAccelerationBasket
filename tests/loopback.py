"""Windows loopback-only process rule experiment. No system proxy, TUN, or real upstream."""
import http.client, http.server, os, pathlib, shutil, socket, subprocess, threading, time, uuid
from contextlib import ExitStack
P = pathlib.Path
engine = P(os.environ['ProgramFiles'])/'Clash Verge'/'verge-mihomo.exe'
base = P(__file__).resolve().parents[1]/'dist'/'test-results'/('engine-'+uuid.uuid4().hex)
if __name__=='__main__': base.mkdir(parents=True)
ip = '127.0.0.1'
events = []
class Handler(http.server.BaseHTTPRequestHandler):
    def log_message(self,*args): pass
    def do_CONNECT(self):
        if self.server.role!='mock' or self.path!=f'{ip}:{origin.server_port}':
            return self.send_error(403)
        self.connection.settimeout(3)
        self.send_response_only(200,'Connection established')
        self.end_headers()
        self.close_connection=False
        self.handle_one_request()
        self.close_connection=True
    def do_GET(self):
        self.connection.settimeout(3)
        path=self.path
        if path.startswith('/check/observe-') and hasattr(self.server,'release'):
            self.server.release.wait(30)
            return
        if self.server.role=='mock':
            prefix='http://'+ip+':'+str(origin.server_port)
            path=path.removeprefix(prefix)
            if not path.startswith('/check/'): return self.send_error(403)
            events.append(('mock',path))
            client=http.client.HTTPConnection(ip,origin.server_port,timeout=3)
            client.request('GET',path,headers={'X-Mock':'yes'})
            reply=client.getresponse().read()
            client.close()
        else:
            tag='mock-origin' if self.headers.get('X-Mock')=='yes' else 'direct-origin'
            events.append((tag,path))
            status=getattr(self.server,'outcomes',{}).get((tag,path),'')
            reply=(tag+path+status).encode()
        self.send_response(200)
        self.send_header('Content-Length',str(len(reply)))
        self.end_headers()
        try: self.wfile.write(reply)
        except OSError: pass
def serve(stack,role):
    srv=stack.enter_context(http.server.ThreadingHTTPServer((ip,0),Handler))
    srv.role=role
    threading.Thread(target=srv.serve_forever,daemon=True).start()
    stack.callback(srv.shutdown)
    return srv
def render(active,port,helper,base):
    config=base/'test.yaml'
    target=f'AND,((IP-CIDR,127.0.0.1/32,no-resolve),(DST-PORT,{origin.server_port})'
    rule=f"  - '{target},(PROCESS-PATH,{helper})),TestMock'" if active else ''
    config.write_text(f"""mixed-port: {port}
allow-lan: false
bind-address: 127.0.0.1
mode: rule
find-process-mode: always
log-level: info
ipv6: false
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
  - '{target}),DIRECT'
  - MATCH,REJECT
""",encoding='utf-8')
    return config
def run(active):
    with socket.socket() as s:
        s.bind((ip,0)); port=s.getsockname()[1]
    config=render(active,port,helper,base)
    log=base/('on.log' if active else 'off.log')
    with log.open('wb') as out:
        p=subprocess.Popen([str(engine),'-d',str(base),'-f',str(config)],cwd=base,stdout=out,stderr=out,creationflags=subprocess.CREATE_NO_WINDOW)
        try:
            for i in range(80):
                if p.poll() is not None: raise RuntimeError(log.read_text(encoding='utf-8'))
                try:
                    with socket.create_connection((ip,port),timeout=.1): break
                except OSError: time.sleep(.05)
            else: raise RuntimeError('listener unavailable')
            for app in [other,helper,other,helper]:
                path='/check/'+uuid.uuid4().hex
                before=len(events)
                data=subprocess.check_output([str(app),'-q','-sS','--max-time','4','--noproxy','invalid.test','--proxy',f'http://{ip}:{port}',f'http://{ip}:{origin.server_port}{path}'],timeout=6,creationflags=subprocess.CREATE_NO_WINDOW)
                expected=['mock','mock-origin'] if active and app==helper else ['direct-origin']
                seen=[e for e,key in events[before:] if key==path]
                print('rule=%s'%active,app.name,seen,flush=True)
                if seen!=expected or data!=(expected[-1]+path).encode():
                    raise RuntimeError('unexpected route: '+log.read_text(encoding='utf-8')[-1200:])
        finally:
            if p.poll() is None: p.terminate()
            p.wait(timeout=5)
if __name__=='__main__':
    with ExitStack() as stack:
        origin=serve(stack,'origin')
        mock=serve(stack,'mock')
        helper=base/'SyntheticLogin.exe'
        other=base/'SyntheticOther.exe'
        for app in (helper,other): shutil.copyfile(P(os.environ['SystemRoot'])/'System32'/'curl.exe',app)
        run(False)
        run(True)
        run(False)
        print('PASS 12 loopback requests: baseline, path rule, withdrawal')
    
