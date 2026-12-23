import sys,array,math
for r in (0,1):
    a=array.array('f',open(sys.argv[1]+f'/ruido_raw{r}.f32','rb').read())
    for c in (0,1):
        x=a[c::2][48000:]; 
        if not x: continue
        m=sum(x)/len(x); rms=math.sqrt(sum((v-m)**2 for v in x)/len(x)); pk=max(abs(v-m) for v in x)
        db=lambda v:20*math.log10(v+1e-12)
        N=9600; tones=[]
        for f in (60,120,180,240,300,420,1000,5000,10000):
            s=co=0
            for i in range(N*4):
                w=2*math.pi*f*i/48000; s+=(x[i]-m)*math.sin(w); co+=(x[i]-m)*math.cos(w)
            tones.append(f"{f}:{db(2*math.hypot(s,co)/(N*4)):.0f}")
        print('raw',r,'ch',c,'dc %.4f rms %.1f dB pico %.1f dB'%(m,db(rms),db(pk)),*tones)
