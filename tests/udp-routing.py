"""Isolated IPv4 loopback experiment. No external destination, TUN or real upstream."""
import sys,shutil,socket,subprocess,threading,time,uuid,queue
import loopback as lab
from contextlib import ExitStack

lab.base.mkdir(parents=True)
ip=lab.ip
selected=lab.base/'GameSample.exe'
tunnel=sys.argv[1:]==['--tunnel']
other=lab.base/'second'/selected.name
other.parent.mkdir()
compiler=r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
subprocess.run([compiler,'/nologo','/platform:x64','/out:'+str(selected),
                str(lab.P(__file__).with_name('UdpClientFixture.cs'))],check=True,creationflags=subprocess.CREATE_NO_WINDOW)
shutil.copyfile(selected,other)
events=queue.Queue()
closing=threading.Event()
workers=[]
def run(fn,args):
    try:fn(*args)
    except OSError:
        if not closing.is_set() and fn.__name__!="handle":raise
def start(fn,args):
    worker=threading.Thread(target=run,args=(fn,args),daemon=True)
    workers.append(worker)
    worker.start()

def bind(stack,kind):
    s=stack.enter_context(socket.socket(socket.AF_INET,kind))
    s.bind((ip,0))
    if kind==socket.SOCK_STREAM:s.listen()
    return s,s.getsockname()[1]

def receive(s,kind):
    while True:
        data,addr=s.recvfrom(256)
        off=10 if kind=='relay' else 0
        if off and data[:10]!=header:continue
        if len(data)!=32+off:continue
        events.put((kind,data[off:].decode('ascii')))
        s.sendto(data[:off]+kind.encode()+data[off:],addr)

def tcp_echo(c,f,kind):
    token=f.read(32)
    if len(token)!=32:return
    events.put((kind,token.decode('ascii')))
    c.sendall(kind.encode()+token)

def accept_origin():
    def handle(c):
        with c,c.makefile('rb') as f:
            c.settimeout(5)
            tcp_echo(c,f,'origin')
    while True:
        c,_=native.accept()
        start(handle,(c,))

def negotiate():
    while True:
        c,_=server.accept()
        def handle(c):
            with c:
                c.settimeout(10)
                f=c.makefile('rb')
                if f.read(1)!=b'\x05':return
                f.read(f.read(1)[0])
                c.sendall(bytes([5,0]))
                request=f.read(4)
                if request==bytes([5,1,0,1]):
                    if f.read(6)!=header[4:]:return
                    c.sendall(bytes([5,0,0,1,127,0,0,1,0,80]))
                    return tcp_echo(c,f,'viahop')
                if request!=bytes([5,3,0,1]):return
                f.read(6)
                c.sendall(bytes([5,0,0,1,127,0,0,1])+relay_port.to_bytes(2,'big'))
                f.read(1)
        start(handle,(c,))

def check(exe,proxy,expected,destination=None,protocol='udp'):
    token=uuid.uuid4().hex
    result=subprocess.check_output([exe,str(proxy),str(destination or target),token,protocol],timeout=6,creationflags=subprocess.CREATE_NO_WINDOW).decode().strip()
    print('selected' if exe==selected else 'other',protocol,'proxy' if proxy else 'tunnel' if destination else 'raw',result[:len(expected)],flush=True)
    if result!=expected+token or events.get(timeout=1)!=(expected,token) or not events.empty():
        raise RuntimeError('route mismatch: expected '+expected)

with ExitStack() as stack:
    origin,target=bind(stack,socket.SOCK_DGRAM)
    if tunnel:
        native=stack.enter_context(socket.socket())
        native.bind((ip,target));native.listen()
        start(accept_origin,())
    relay,relay_port=bind(stack,socket.SOCK_DGRAM)
    server,upstream=bind(stack,socket.SOCK_STREAM)
    header=bytes([0,0,0,1,127,0,0,1])+target.to_bytes(2,'big')
    for fn,args in [(receive,(origin,'origin')),(receive,(relay,'relay')),(negotiate,())]:
        start(fn,args)
    with socket.socket() as tmp:
        tmp.bind((ip,0));port=tmp.getsockname()[1]
    cfg=lab.base/'udp.yaml'
    conditions=f'(NETWORK,UDP),(IP-CIDR,127.0.0.1/32,no-resolve),(DST-PORT,{target})'
    inbound=f'mixed-port: {port}'
    if tunnel:
        conditions=conditions.replace('(NETWORK,UDP),','')
        inbound=f"""listeners:
  - name: LocalTunnel
    type: tunnel
    listen: 127.0.0.1
    port: {port}
    target: 127.0.0.1:{target}
    network: [tcp, udp]"""
    cfg.write_text(f"""{inbound}
allow-lan: false
bind-address: 127.0.0.1
mode: rule
find-process-mode: always
log-level: debug
ipv6: false
tun: {{enable: false}}
dns: {{enable: false}}
proxies:
  - {{name: LocalRelay, type: socks5, server: 127.0.0.1, port: {upstream}, udp: true}}
rules:
  - 'AND,({conditions},(PROCESS-PATH,{selected})),LocalRelay'
  - 'AND,({conditions}),DIRECT'
  - MATCH,REJECT
""",encoding='utf-8')
    log=lab.base/'engine.log'
    with log.open('wb') as out:
        p=subprocess.Popen([lab.engine,'-d',lab.base,'-f',cfg],cwd=lab.base,stdout=out,stderr=out,creationflags=subprocess.CREATE_NO_WINDOW)
        try:
            for _ in range(60):
                if p.poll()!=None:raise RuntimeError('engine exited')
                try:
                    with socket.create_connection((ip,port),.1):break
                except OSError:time.sleep(.05)
            else:raise RuntimeError('listener unavailable')
            if tunnel:
                for proto in ('udp','tcp'):
                    for exe in (selected,other,selected,other):
                        check(exe,0,'origin',protocol=proto)
                        check(exe,0,('relay' if proto=='udp' else 'viahop') if exe==selected else 'origin',port,proto)
                print('PASS 16 raw and tunnel checks')
            else:
                for _ in range(2):
                    check(selected,0,'origin')
                    check(other,port,'origin')
                    check(selected,port,'relay')
                print('PASS six UDP echo checks')
        except Exception:
            print(log.read_text('utf-8')[-1400:])
            raise
        finally:
            try:
                if p.poll()==None:p.terminate()
                p.wait(timeout=5)
                if tunnel and sys.exc_info()[0] is None:
                    with socket.socket() as t,socket.socket(socket.AF_INET,socket.SOCK_DGRAM) as u:
                        t.bind((ip,port))
                        u.bind((ip,port))
                    for proto in ('tcp','udp'):
                        for exe in (selected,other):check(exe,0,'origin',protocol=proto)
                    print('PASS tunnel ports released, four raw requests after shutdown')
            finally:
                closing.set()
for worker in workers:worker.join(1)
