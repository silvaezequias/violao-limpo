using System; using System.Runtime.InteropServices; using System.Threading; using System.IO;
using ViolaoLimpo;
class Probe {
 [MTAThread] static void Main(string[] a){
  foreach(bool cap in new[]{true,false}) foreach(var d in Devices.List(cap)){
   Console.WriteLine((cap?"IN  ":"OUT ")+d.Name+(d.IsDefault?" [padrao]":""));
   foreach(int raw in new[]{0,1}) try{
     var c=Devices.Open(d.Id); var p=new AudioClientProperties{Size=16,Category=0,Options=raw};
     int hp=c.SetClientProperties(ref p); IntPtr f; c.GetMixFormat(out f); uint df,fu,mi,ma;
     int hr=c.GetSharedModeEnginePeriod(f,out df,out fu,out mi,out ma); long x,y; c.GetDevicePeriod(out x,out y);
     Console.WriteLine("   raw="+raw+" hr="+hp.ToString("X")+" mix="+WaveFormatExt.Read(f)+" periodo("+hr.ToString("X")+") def="+df+" fund="+fu+" min="+mi+" max="+ma+" | excl min="+y/10000.0+"ms");
   }catch(Exception e){Console.WriteLine("   raw="+raw+" "+e.Message);}
   var ce=Devices.Open(d.Id); string s="   exclusivo:";
   foreach(int ch in new[]{1,2}) foreach(int b in new[]{16,24,32}){ var w=WaveFormatExt.Make(48000,ch,b,b==32?24:b,false); if(ce.IsFormatSupported(1,ref w,IntPtr.Zero)==0) s+=" "+w; }
   Console.WriteLine(s);
  }
  // grava 4s cruas do "Viol" em raw e normal, para medir o ruido
  foreach(var d in Devices.List(true)) if(d.Name.StartsWith("Viol")) foreach(int raw in new[]{0,1}){
   var c=Devices.Open(d.Id); var p=new AudioClientProperties{Size=16,Category=0,Options=raw}; c.SetClientProperties(ref p);
   IntPtr f; c.GetMixFormat(out f); var w=WaveFormatExt.Read(f); uint df,fu,mi,ma; c.GetSharedModeEnginePeriod(f,out df,out fu,out mi,out ma);
   int hr=c.InitializeSharedAudioStream(0x40000,mi,f,IntPtr.Zero); Console.WriteLine("init raw="+raw+" "+hr.ToString("X")); if(hr!=0)continue;
   var ev=new AutoResetEvent(false); c.SetEventHandle(ev.SafeWaitHandle.DangerousGetHandle()); object o; var g=typeof(IAudioCaptureClient).GUID; c.GetService(ref g,out o); var cc=(IAudioCaptureClient)o;
   using(var bw=new BinaryWriter(File.Create(a[0]+"\\ruido_raw"+raw+".f32"))){ c.Start(); int t0=Environment.TickCount,pk=0; long tot=0;
    while(Environment.TickCount-t0<4000){ ev.WaitOne(200); int n; while(cc.GetNextPacketSize(out n)==0&&n>0){ IntPtr q;int fl;long z,zz; cc.GetBuffer(out q,out n,out fl,out z,out zz); var buf=new byte[n*w.BlockAlign]; Marshal.Copy(q,buf,0,buf.Length); bw.Write(buf); cc.ReleaseBuffer(n); pk++; tot+=n; } }
    c.Stop(); Console.WriteLine("  pacotes="+pk+" quadros="+tot+" ch="+w.Channels); }
  }
 }}
