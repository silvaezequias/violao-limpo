import sys,array,math,cmath
def fft(a):
    n=len(a)
    if n==1:return a
    e=fft(a[::2]);o=fft(a[1::2]);r=[0]*n
    for k in range(n//2):
        t=cmath.exp(-2j*math.pi*k/n)*o[k];r[k]=e[k]+t;r[k+n//2]=e[k]-t
    return r
a=array.array('f',open(sys.argv[1],'rb').read())
for c in (0,1):
    x=a[c::2]; N=16384; P=[0]*(N//2); m=0; bl=[]
    for s in range(48000,len(x)-N,N*2):
        X=fft([x[s+i]*(.5-.5*math.cos(2*math.pi*i/N)) for i in range(N)]); m+=1
        q=[abs(X[k])**2/(N*N*0.375)*2 for k in range(N//2)]
        for k in range(N//2):P[k]+=q[k]
        bl.append(q)
    P=[p/m for p in P]; hz=192000/N
    ed=[0,20,50,70,110,130,200,400,1000,2000,4000,8000,12000,16000,20000,24000,48000,96000]
    print('canal',c)
    for l,h in zip(ed,ed[1:]):
        ks=[k for k in range(N//2) if l<=k*hz<h]
        t=[10*math.log10(sum(q[k] for k in ks)+1e-20) for q in bl]
        print(f'  {l}-{h}: media {10*math.log10(sum(P[k] for k in ks)+1e-20):.1f} dB  min {min(t):.1f} max {max(t):.1f}')
    top=sorted(range(2,N//2),key=lambda k:-P[k])[:12]; print('  picos',[(round(k*hz),round(10*math.log10(P[k]))) for k in top])
    e=[max(abs(v) for v in x[i:i+19200]) for i in range(0,len(x),19200)]; print('  pico/100ms',[round(20*math.log10(v+1e-9)) for v in e])
