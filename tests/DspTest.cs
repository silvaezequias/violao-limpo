// Teste sem tocar som: usa o chiado real gravado da entrada + violao sintetico.
using System; using System.IO; using ViolaoLimpo;
static class T {
 static int bad=0; static void Ok(bool c,string m){ Console.WriteLine((c?"OK    ":"FALHOU ")+m); if(!c)bad++; }
 static double Db(double v){return 20*Math.Log10(v+1e-12);}
 static double Rms(float[] x,int a,int n){double s=0;for(int i=a;i<a+n;i++)s+=x[i]*(double)x[i];return Math.Sqrt(s/n);}
 static float[] Load(string f,int off=4){ var b=File.ReadAllBytes(f); int n=b.Length/8; var r=new float[65536*16]; for(int i=0;i<n;i++) r[i]=BitConverter.ToSingle(b,i*8+off);
  var s=new Sinc(4); int m=n/4-100; var o=new float[m-12000]; for(int i=0;i<o.Length;i++) o[i]=s.At(r,r.Length-1,(i+12000)*4L,0); return o; }
 static float[][] Run(Chain c,float[] x){ var L=new float[x.Length];var R=new float[x.Length]; var b=new float[128];var l=new float[128];var r=new float[128];
  for(int i=0;i+128<=x.Length;i+=128){ Array.Copy(x,i,b,0,128); c.Process(b,128,l,r); Array.Copy(l,0,L,i,128);Array.Copy(r,0,R,i,128);} return new[]{L,R}; }
 static int Main(string[] a){
  var noise=Load(a[0]); int nl=noise.Length; Console.WriteLine("chiado real 48k: "+Db(Rms(noise,0,nl)).ToString("0.0")+" dB, "+nl/48000.0+" s");
  int S=48000,T=S*24; var x=new float[T]; var cl=new float[T]; 
  int xf=S/4, per=nl-xf; for(int i=0;i<T;i++){ int p=i%per; x[i]=p<xf&&i>=per?(float)(noise[p]*Math.Sqrt(p/(double)xf)+noise[p+per]*Math.Sqrt(1-p/(double)xf)):noise[p]; }
  double[] fr={82.4,110,146.8,196,246.9,329.6}; var rnd=new Random(3);
  for(int k=0;k<12;k++){ int st=S*8+k*S/2; double f=fr[k%6]; int d=(int)(S/f); var ks=new double[d]; for(int i=0;i<d;i++)ks[i]=rnd.NextDouble()*2-1; int p=0; double pr=0;
   for(int i=st;i<Math.Min(T,st+S*4);i++){ double v=ks[p]; double nv=0.5*(v+pr)*0.998; pr=v; ks[p]=nv; p=(p+1)%d; cl[i]+=(float)(0.12*v);} }
  var mix=new float[T]; for(int i=0;i<T;i++) mix[i]=x[i]+cl[i];
  var c=new Chain(); c.Noise.StartLearn(); var y=Run(c,mix);
  { var cd=new Chain(); cd.Noise.StartLearn(); var b=new float[128];var l=new float[128];var r=new float[128]; bool was=true; int op=0; for(int i=0;i+128<=T;i+=128){Array.Copy(mix,i,b,0,128);cd.Process(b,128,l,r); if(i>S*18&&cd.Noise.GateOpen&&!was&&op++<6)Console.WriteLine((i/48000.0).ToString("0.00")+"s abriu "+cd.Noise.Debug()); was=cd.Noise.GateOpen; }} Ok(c.Noise.LearnState==2,"aprendeu o chiado, estado "+c.Noise.LearnState);
  double si=Db(Rms(mix,S*4,S*3)),so=Db(Rms(y[0],S*4,S*3)); Ok(so<-100,"silencio: "+si.ToString("0.0")+" -> "+so.ToString("0.0")+" dB");
  double te=Db(Rms(y[0],S*22,S)); Ok(te<-100,"silencio depois de tocar: "+te.ToString("0.0")+" dB");
  bool eq=true; for(int i=0;i<T;i++) if(y[0][i]!=y[1][i]) eq=false; Ok(eq,"os dois lados iguais com abertura 0");
  // fidelidade: mesma cadeia sem redutor, com sinal limpo, contra a saida limpa
  var c2=new Chain(); c2.Noise.Enabled=false; var refr=Run(c2,cl); double en=0,ex=0,es=0; var c3=new Chain(); c3.Noise.Enabled=false; var nr=Run(c3,mix);
  var ft=new Fft(1024); Func<float[],int,double[]> sp=delegate(float[] q,int st){var re=new double[1024];var im=new double[1024];for(int i=0;i<1024;i++)re[i]=q[st+i]*(0.5-0.5*Math.Cos(2*Math.PI*i/1024));ft.Forward(re,im);for(int i=0;i<513;i++)re[i]=Math.Sqrt(re[i]*re[i]+im[i]*im[i]);return re;};
  double[] hn=new double[2],hx=new double[2],hs=new double[2];
  for(int st=S*8;st<S*14;st+=512){ var r=sp(refr[0],st);var q=sp(y[0],st);var u=sp(nr[0],st); for(int k=2;k<420;k++){int h=k<64?0:1; hs[h]+=r[k]*r[k];hn[h]+=Math.Pow(q[k]-r[k],2);hx[h]+=Math.Pow(u[k]-r[k],2);} }
  for(int i=S*8;i<S*14;i++) es+=refr[0][i]*(double)refr[0][i];
  for(int h=0;h<2;h++) Console.WriteLine((h==0?"graves/medios (<3k)":"agudos (3k-20k)   ")+": fidelidade sem redutor "+(10*Math.Log10(hs[h]/hx[h])).ToString("0.0")+" dB, com redutor "+(10*Math.Log10(hs[h]/hn[h])).ToString("0.0")+" dB"); en=hn[1];ex=hx[1]; Ok(10*Math.Log10(hs[0]/hn[0])>25,"notas intactas nos graves e medios");
  //Console.WriteLine("tocando: SNR sem redutor "+(10*Math.Log10(es/ex)).ToString("0.0")+" dB, com redutor "+(10*Math.Log10(es/en)).ToString("0.0")+" dB");
  Ok(10*Math.Log10(hs[1]/hn[1])>22,"brilho das notas preservado");
  { double a1=0,a2=0; for(int st=S*16;st<S*17;st+=512){var r=sp(refr[0],st);var q=sp(y[0],st);var u=sp(nr[0],st);for(int k=64;k<420;k++){a1+=Math.Pow(u[k]-r[k],2);a2+=Math.Pow(q[k]-r[k],2);}} double dd=10*Math.Log10(a1/a2); Ok(dd>12,"chiado atras da nota que esta sumindo: "+dd.ToString("0.0")+" dB a menos"); }
  // ataque da 1a nota
  double e1=Rms(y[0],S*8,480)/Rms(refr[0],S*8,480), e2=Rms(y[0],S*8+480,960)/Rms(refr[0],S*8+480,960); Console.WriteLine("ataque: 0-10ms "+Db(e1).ToString("0.0")+" dB, 10-30ms "+Db(e2).ToString("0.0")+" dB"); Ok(Db(e1)>-3.5&&Math.Abs(Db(e2))<1.5,"ataque preservado");
  // impulso: atraso do filtro
  int best=0;double bv=0; for(int lag=0;lag<200;lag++){double s=0;for(int i=S*9;i<S*11;i++)s+=y[0][i+lag]*(double)refr[0][i]; if(s>bv){bv=s;best=lag;}} Ok(best<=4,"atraso do redutor: "+best+" amostras");
  // aprender tocando deve ser recusado
  foreach(var fn in new[]{a[0],a[0].Replace("raw1","raw0")}){ var c4=new Chain(); c4.Noise.StartLearn(); Run(c4,Load(fn,0)); Ok(c4.Noise.LearnState==3,"recusa aprender com as cordas soando (gravacao real)"); }
  // efeitos extremos nao estouram, e largura some em mono
  var c5=new Chain(); c5.Bass=12;c5.Mid=12;c5.Treble=12;c5.Comp=100;c5.Width=100;c5.Room=100;c5.Volume=30; c5.Noise.Enabled=false; var z=Run(c5,mix); double pk=0;bool nan=false; for(int i=0;i<T;i++){pk=Math.Max(pk,Math.Max(Math.Abs(z[0][i]),Math.Abs(z[1][i]))); nan|=float.IsNaN(z[0][i]);} Ok(pk<=0.95&&!nan,"tudo no maximo: pico "+pk.ToString("0.00"));
  var c6=new Chain(); c6.Width=100; c6.Noise.Enabled=false; var ww=Run(c6,cl); double md=0,sd=0; for(int i=S*8;i<S*14;i++){md+=Math.Pow((ww[0][i]+ww[1][i])/2-refr[0][i],2);sd+=Math.Pow(ww[0][i]-ww[1][i],2);} Ok(Math.Sqrt(md/es)<0.02&&sd/es>0.2,"abertura estereo existe e some em mono");
  Func<float,float,float,bool> lado=delegate(float gl,float gr,float nz){ var p=new SidePicker(48000); var rn=new Random(1); for(int i=0;i<S*14;i++){ float h=(float)(nz*Math.Sin(2*Math.PI*60*i/48000)+nz*(rn.NextDouble()-0.5)); p.Add(cl[i]*gl+h*0.05f,cl[i]*gr+h); if(i%128==0)p.Decide(); } return p.Decide(); };
  Ok(!lado(1,0,0.1f),"violao no esquerdo, zumbido forte no direito: usa o esquerdo"); Ok(!lado(0,0,0.1f),"sem tocar, zumbido no direito: fica no esquerdo"); Ok(lado(0,1,0.002f),"violao so no direito: troca para o direito");
  { // vazamento: violao (referencia) entra no microfone por uma sala simulada, atrasado; voz sintetica por cima em parte
    int A=S*26; var gtr=new float[A]; var mic=new float[A]; var voz=new float[A]; var ro=new Random(9);
    for(int k=0;k<48;k++){ int st=S*3+k*S*9/20; if(st>=S*23)break; double f=fr[(k*5)%6]*(k%3==0?1.5:1); int d=(int)(S/f); var ks=new double[d]; for(int i=0;i<d;i++)ks[i]=ro.NextDouble()*2-1; int p=0; double pr=0; for(int i=st;i<Math.Min(A,st+S*2);i++){double v=ks[p];double nv=0.5*(v+pr)*0.998;pr=v;ks[p]=nv;p=(p+1)%d;gtr[i]+=(float)(0.15*v);} }
    var ir=new double[2400]; for(int i=0;i<2400;i++) ir[i]=(i==0?1:0)+(ro.NextDouble()*2-1)*0.12*Math.Exp(-i/500.0); var vz=new float[A];
    for(int i=600;i<A;i++){ double zz=0; for(int j=0;j<2400&&i-600-j>=0;j+=3) zz+=ir[j]*gtr[i-600-j]; vz[i]=(float)(0.12*zz); }   // vazamento
    double ph=0; for(int i=S*15;i<S*19;i++){ double t=(i-S*15)/48000.0,f0=140+15*Math.Sin(t*5); ph+=2*Math.PI*f0/48000; double q=0; for(int h=1;h<25;h++) q+=Math.Sin(ph*h)/(h)*(1+2*Math.Exp(-Math.Pow((h*f0-700)/250,2))+1.5*Math.Exp(-Math.Pow((h*f0-1800)/300,2))); double en1=Math.Max(0,Math.Sin(2*Math.PI*1.5*t)); voz[i]=(float)(0.12*q*en1); }
    for(int i=0;i<A;i++){ mic[i]=x[i%(S*20)]*0.5f+vz[i]+voz[i]; }
    var g=new Chain(); var m=new Chain(); g.Noise.StartLearn(); m.Noise.StartLearn(); var bd=new Bleed(g); m.Noise.Bleeds=new[]{bd}; var bb=new float[128];var l1=new float[128];var r1=new float[128]; var om=new float[A];
    for(int i=0;i+128<=A;i+=128){ if(i/128==S*3/128) bd.Learn(); for(int j=0;j<128;j++)bb[j]=gtr[i+j]+0.00001f*(j%3-1); g.Process(bb,128,l1,r1); Array.Copy(mic,i,bb,0,128); m.Process(bb,128,l1,r1); Array.Copy(l1,0,om,i,128); }
    Ok(bd.State==2,"aprendeu o vazamento"); double an=Db(Rms(mic,S*11,S*3)),de=Db(Rms(om,S*11,S*3)); Ok(de<an-35,"so violao tocando, no microfone: "+an.ToString("0.0")+" -> "+de.ToString("0.0")+" dB");
    var cv=new Chain(); cv.Noise.Enabled=false; var rv=Run(cv,voz)[0]; double vs=0,ve=0,vb=0; var cm=new Chain(); cm.Noise.Enabled=false; var rm=Run(cm,mic)[0]; for(int st=S*15;st<S*19;st+=512){var r=sp(rv,st);var q=sp(om,st);var u=sp(rm,st);for(int k=2;k<200;k++){vs+=r[k]*r[k];ve+=Math.Pow(q[k]-r[k],2);vb+=Math.Pow(u[k]-r[k],2);}}
    Console.WriteLine("voz + violao: fidelidade da voz sem filtro "+(10*Math.Log10(vs/vb)).ToString("0.0")+" dB, com filtro "+(10*Math.Log10(vs/ve)).ToString("0.0")+" dB"); Ok(vs/ve>10,"voz continua inteira"); }
  // sinc 4:1
  var sn=new Sinc(4); var t1=new float[65536]; foreach(double f in new[]{1000.0,10000,18000,30000,40000}){ for(int i=0;i<65536;i++)t1[i]=(float)Math.Sin(2*Math.PI*f*i/192000); double s=0; for(int i=100;i<10000;i++){double v=sn.At(t1,65535,i*4,0);s+=v*v;} Console.WriteLine("  192k->48k "+f+" Hz: "+Db(Math.Sqrt(2*s/9900)).ToString("0.0")+" dB"); }
  var sw=System.Diagnostics.Stopwatch.StartNew(); Run(new Chain(),mix); Console.WriteLine("carga: "+(sw.Elapsed.TotalSeconds/24*100).ToString("0.0")+"% de 1 nucleo"); 
  return bad; }
}
