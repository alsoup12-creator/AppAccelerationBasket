"""Isolated evidence -> decision -> engine trial -> withdrawal. Only synthetic paths."""
import json, pathlib, socket, subprocess, sys, threading, time, uuid
from contextlib import ExitStack, contextmanager
import loopback as lab

base=pathlib.Path(sys.argv[1]).resolve()
names=('ClientA','ClientB')
flags=subprocess.CREATE_NO_WINDOW
def check(ok,message):
    if not ok: raise RuntimeError(message)

def waitfile(d,name):
    for _ in range(200):
        if (d/name).exists():return (d/name).read_text(encoding='utf-8-sig')
        for e in d.glob('*.error'): raise RuntimeError(e.read_text(encoding='utf-8-sig'))
        if (d/'failed').exists(): raise RuntimeError('review failed')
        time.sleep(.05)
    raise RuntimeError('timeout: '+name)

@contextmanager
def running(cmd,d,log,stop=None):
    with (d/log).open('wb') as out:
        p=subprocess.Popen(cmd,cwd=d,stdout=out,stderr=out,creationflags=flags)
        try: yield p
        finally:
            if stop:
                (d/stop).touch()
                try:p.wait(4)
                except subprocess.TimeoutExpired:pass
            if p.poll() is None:p.terminate()
            p.wait(5)

@contextmanager
def engine(d,port,phase,choice=None):
    check(choice is None or choice in names,'invalid synthetic target')
    cfg=lab.render(choice is not None,port,d/(str(choice)+'.exe'),d)
    with running([lab.engine,'-d',d,'-f',cfg],d,phase+'.log') as p:
        for _ in range(100):
            check(p.poll() is None,'engine exited')
            try:
                with socket.create_connection((lab.ip,port),.15):break
            except OSError:time.sleep(.05)
        else:raise RuntimeError('engine unavailable')
        yield

def measure(d):
    ps="& ./Measure-BasketTask.ps1 -Name Demo -Samples 3 | ConvertTo-Json -Depth 8 -Compress"
    value=subprocess.check_output(['pwsh.exe','-NoProfile','-NonInteractive','-Command',ps],
        cwd=d,creationflags=flags,timeout=16)
    return json.loads(value.decode('utf-8-sig'))

def verify(d,phase,chosen,login,broken=False):
    outcomes=[]
    for name in names:
        key=uuid.uuid4().hex
        path='/check/'+key
        # The simulated service rejects direct login. Other requests work on either path.
        for tag in ('direct-origin','mock-origin'):
            ok=name!=login or (tag=='mock-origin' and not broken)
            lab.origin.outcomes[tag,path]=':ok' if ok else ':denied'
        (d/'new').write_text(key,encoding='ascii')
        (d/'new').rename(d/(name+'.ask'))
        reply=waitfile(d,key+'.result')
        seen=[e for e,k in lab.events if k==path]
        expected=['mock','mock-origin'] if name==chosen else ['direct-origin']
        expected_ok=name!=login or (phase=='trial' and not broken)
        outcomes.append(reply.endswith(':ok'))
        print(phase,name,seen,reply.split(':')[-1],flush=True)
        check(seen==expected and reply==expected[-1]+path+(':ok' if expected_ok else ':denied'),'route or business mismatch')
    return all(outcomes)

def scenario(label,roles,broken=False):
    d=base/label
    d.mkdir()
    for f in base.iterdir():
        if f.suffix in ('.exe','.ps1'): (d/f.name).write_bytes(f.read_bytes())
    with socket.socket() as s:
        s.bind((lab.ip,0));port=s.getsockname()[1]
    (d/'entry').write_text(str(port))
    (d/'origin').write_text(str(lab.origin.server_port))
    lab.origin.release=threading.Event()
    for role in roles:(d/(role+'.observe')).touch()
    with ExitStack() as group:
        with engine(d,port,'before'):
            group.enter_context(running([d/'应用加速箩筐.exe'],d,'fixture.log','stop'))
            group.callback(lab.origin.release.set)
            appid=waitfile(d,'ready')
            m=measure(d)
            plan=m['trialPlan']
            print(label,plan,flush=True)
            if len(roles)!=1:
                check(plan['reason']=='ambiguous' and plan['pid'] is None,'must not guess')
                return
            check(plan['state']=='candidate' and plan['samples']==3 and not plan['changesApplied'],'missing plan')
            selected=[name for name in names if int(waitfile(d,name+'.pid'))==plan['pid']]
            check(len(selected)==1 and selected[0]==roles[0],'wrong agent selection')
            chosen=selected[0]
            verify(d,'before',None,roles[0])
            latest=json.loads(subprocess.check_output([d/'basketctl.exe','evidence',appid],cwd=d,creationflags=flags,timeout=6))['data']
            job=latest['observed']
            check(not latest['revoked'] and job['reviewActive'] and job['treeId']==m['treeId'] and job['trialPlan']==plan,'stale plan')
            check(any(n['pid']==plan['pid'] and n['name']==chosen for n in job['nodes']),'identity mismatch')
            lab.origin.release.set()
        try:
            with engine(d,port,'trial',chosen):
                passed=verify(d,'trial',chosen,roles[0],broken)
                check(passed!=broken,'unexpected result')
        finally:
            with engine(d,port,'withdrawn'):
                verify(d,'withdrawn',None,roles[0])
                (d/'withdraw').touch()
                time.sleep(.35)
                r=subprocess.run([d/'basketctl.exe','evidence',appid],cwd=d,capture_output=True,timeout=5,creationflags=flags)
                check(json.loads(r.stdout)['code']=='not_authorized','access still active')
        print('PASS',label,'outcome',('failed and reverted' if broken else 'improved and reverted'),flush=True)

with ExitStack() as stack:
    lab.origin=lab.serve(stack,'origin')
    lab.origin.outcomes={}
    lab.mock=lab.serve(stack,'mock')
    scenario('first',['ClientA'])
    scenario('swapped',['ClientB'])
    scenario('no-benefit',['ClientA'],True)
    scenario('ambiguous',names)
    print('PASS swapped roles, unsuccessful trial, withdrawal and ambiguity')

