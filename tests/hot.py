"""Synthetic upstream servers. Never connect to any outside destination."""
import json, pathlib, socket, socketserver, subprocess, sys, threading, time, uuid, queue
root=pathlib.Path(sys.argv[1])
flags=subprocess.CREATE_NO_WINDOW

def headers(f):
    first=f.readline()
    while f.readline() not in (b'',b'\r\n'):pass
    return first

class Handler(socketserver.StreamRequestHandler):
    def handle(self):
        f=self.rfile
        send=self.wfile.write
        self.request.settimeout(22)
        lane=self.server.lane
        if lane=='http':
            if not headers(f).startswith(b'CONNECT basket.test:8081 '):return
            send(b'HTTP/1.1 200 Connection established\r\n\r\n')
        else:
            if f.read(1)!=b'\x05':return
            f.read(f.read(1)[0])
            send(b'\x05\x00')
            if f.read(4)!=bytes([5,1,0,3]):return
            if f.read(f.read(1)[0])!=b'basket.test' or int.from_bytes(f.read(2),'big')!=8081:return
            send(bytes([5,0,0,1,127,0,0,1,0,80]))
        line=headers(f).split()
        if len(line)<2:return
        path=line[1].decode()
        if path=='/check/'+token:
            events.put((path,lane))
            send(b'HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nConnection: close\r\n\r\n<html><body>')
            for n in range(3):
                if not gates[n].wait(15):return
                send(('<script src="/step%d"></script><!--'%n+' '*4096+'-->').encode())
            send(b'</body></html>')
        else:
            if path.startswith('/step'):events.put((path,lane))
            send(b'HTTP/1.1 200 OK\r\nContent-Type: application/javascript\r\nContent-Length: 2\r\nConnection: close\r\n\r\n//')

def serve(lane):
    s=socketserver.ThreadingTCPServer(('127.0.0.1',0),Handler)
    s.daemon_threads=True
    s.lane=lane
    threading.Thread(target=s.serve_forever,daemon=True).start()
    return str(s.server_address[1])

def call(op,*args,code='ok'):
    p=subprocess.run([root/'basketctl.exe',op,app,*args],capture_output=True,timeout=7,creationflags=flags)
    r=json.loads(p.stdout)
    assert r['code']==code and not r['routingVerified'],(op,r['code'])
    return r['data']

http,socks=serve('http'),serve('socks')
for label in ('chrome','edge'):
    gates=[threading.Event() for _ in range(3)]
    events=queue.Queue()
    token=uuid.uuid4().hex
    p=subprocess.Popen([root/'应用加速箩筐.exe',label,token,'8081',http,socks],cwd=root,creationflags=flags)
    try:
        ready=root/(token+'.id')
        for _ in range(150):
            if ready.exists() or p.poll()!=None:break
            time.sleep(.1)
        if not ready.exists():raise Exception((root/'browser-error.txt').read_text() if (root/'browser-error.txt').exists() else 'timeout')
        app,port=ready.read_text().split()
        def expect(path,lane):
            actual=events.get(timeout=14)
            assert actual==(path,lane),actual
        expect('/check/'+token,'http')
        state=call('engine-status')
        grant=state['approval']
        call('engine-select',uuid.uuid4().hex,'socks',code='not_authorized')
        call('engine-select',grant,'direct',code='invalid_arguments')
        gates[0].set()
        expect('/step0','http')
        assert call('engine-select',grant,'socks')['lane']=='socks'
        gates[1].set()
        expect('/step1','socks')
        (root/(token+'.end')).touch()
        for _ in range(10):
            time.sleep(.15)
            end=call('engine-status')
            if end['approval']==None:break
        assert not end['approval'] and end['lane']=='http' and end['treeId']==state['treeId']
        call('engine-select',grant,'socks',code='not_authorized')
        gates[2].set()
        expect('/step2','http')
        assert p.wait(18)==0
        with socket.socket() as s:
            assert s.connect_ex(('127.0.0.1',int(port)))!=0
        print('PASS',label,'stream + HTTP -> SOCKS -> HTTP, denied invalid/expired, listener closed',flush=True)
    finally:
        for gate in gates:gate.set()
        if p.poll()==None:p.wait(52)

