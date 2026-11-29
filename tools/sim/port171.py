import math
DEG=540.0
def cl(v,a,b): return a if v<a else b if v>b else v
def target(kmh,mass,scale,ax):
    w=50+2*max(0,kmh); w*=cl(math.sqrt(8/max(0.5,mass)),0.75,1.15); w=min(180,w)*cl(scale,0.5,2)
    return max(15,w*min(1,ax*DEG/30))/DEG
class M:
    def __init__(s): s.prev=float('nan');s.tf=1;s.velF=0;s.acc=0;s.fl=0;s.ed=0;s.ret=False;s.ot=0
    def shape(s,coef,satU,pos,capU,tg,brakeU,upn,dt):
        x=cl(pos,-1,1)*1e4;ax=abs(x)
        s.acc+=max(0.001,dt)
        if s.prev!=s.prev: s.prev=pos;s.acc=0
        elif pos!=s.prev or s.acc>=0.06:
            v=(pos-s.prev)/s.acc; s.velF+=(v-s.velF)*cl(s.acc/0.04,0,1); s.prev=pos;s.acc=0
        sg=(x>0)-(x<0); toward=-s.velF*sg
        fade=cl((ax/1e4-0.02)/0.1,0,1); slow=cl((0.7*tg-toward)/max(1e-6,0.7*tg),0,1)
        g=1+0.8*slow*fade if toward>0 else 1; s.tf+=(g-s.tf)*cl(dt/0.08,0,1)
        cap=int(min(capU,satU*s.tf)); want=cap*math.tanh(ax/800)
        ex=toward-tg-8/DEG
        if ex>0 and ax*DEG/1e4>2: want-=25000*ex
        deg=ax*DEG/1e4;sd=toward*DEG;fdt=cl(dt,0.001,0.1)
        if sd>5: s.ret=True
        elif sd<-3: s.ret=False
        if s.ret and deg>1 and abs(sd)<3: s.fl=min(0.4,s.fl+0.6*fdt)
        elif abs(sd)>6 or deg<0.7 or not s.ret: s.fl=max(0,s.fl-1.5*fdt)
        if ex<=0 and s.fl>0: want=max(want,s.fl*upn*cl((deg-0.5)/1.5,0,1))
        dw=cl(ex*DEG/40,0,1)
        if ex>0: s.ot+=fdt
        elif ex< -0.5*8/DEG: s.ot=0
        if s.ot<0.10: dw=0
        s.ed=min(dw,s.ed+fdt/0.2) if dw>s.ed else max(dw,s.ed-fdt/0.1)
        if want<-brakeU: want=-brakeU
        satU=int(max(cap,abs(want)))
        if ax<1: return 0,satU
        return int(round(cl(x-sg*want*1e4/coef,-1e4,1e4))),satU
def tomag(nm): return int(min(1e4,round(min(max(nm,0),3)/8*1e4)))
def ret(kmh,sp,Dm,st):
    m=M();pos=90/DEG;vel=0;t=0;dt=1e-3;nxt=0;tin=-1;over=0;pk=0
    coef=9000;off=0;sat=0;dc=0;ds=0
    while t<6:
        if t>=nxt:
            o,satv=m.shape(9000,tomag(sp),pos,tomag(3),target(kmh,8,1,abs(pos)),0,tomag(1.0),1/60)
            off=o;sat=satv;dc=200;ds=tomag(0.05)
            if m.ed>0: dc=max(dc,int(4000*m.ed)); ds=max(ds,tomag(0.6*m.ed))
            nxt+=1/60
        f=coef/1e4*(off-pos*1e4); f=max(-sat,min(sat,f))/1e4*8
        dmp=min(ds/1e4*8,abs(dc/1e4*7.5*vel)); f-=math.copysign(dmp,vel) if vel else 0
        tq=max(-8,min(8,f))
        if st>0 and abs(vel)<1e-3 and abs(tq)<st: vel=0
        else:
            fr=math.copysign(max(0.02,0.7*st),vel) if abs(vel)>1e-4 else 0
            vel+=(tq-(0.3+Dm-0.3 if False else Dm)*vel-fr)/0.35*dt  # Damping = baseDamping
            pos+=vel*dt
        t+=dt;pk=max(pk,abs(vel)*DEG)
        if tin<0 and abs(pos)*DEG<2: tin=t
        if tin>=0: over=max(over,-pos*DEG)
    return tin,over,pos*DEG,pk
bad=0
for Dm in (3.8,2.0,0.9,0.4):
  row=[]
  for st in (0,0.05,0.1,0.15):
    for kmh,sp in ((10,0.55),(30,1.0),(50,1.03)):
        ti,ov,end,pk=ret(kmh,sp,Dm,st)
        ok=ti>0 and abs(end)<=2 and ov<=5
        bad+=not ok
        row.append(f"{kmh}:{ti:.2f}/{ov:.1f}/{end:.1f}{'' if ok else '!'}")
  print(Dm," ".join(row))
print("falhas",bad)
for kmh,sp in ((10,0.55),(30,1.0),(50,1.03)): print("teste antigo",kmh,[round(v,2) for v in ret(kmh,sp,3.8,0)])
