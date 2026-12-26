// Usa os aparelhos reais, mas so toca no cabo virtual (nada sai nos fones). ~25 s.
using System; using System.Collections.Generic; using System.IO; using System.Linq; using System.Threading; using ViolaoLimpo;
static class T { static int bad=0; static void Ok(bool c,string m){Console.WriteLine((c?"OK    ":"FALHOU ")+m);if(!c)bad++;}
 static List<long> Clicks(WavMap w,long off,long len){ var r=new List<long>(); for(long i=0;i<len;i++) if(Math.Abs(w.At(off+i,0))>0.1){ r.Add(i); i+=12000; } return r; }
 [MTAThread] static int Main(string[] a){
  string dir=Path.Combine(a[0],"proj"); if(Directory.Exists(dir)) Directory.Delete(dir,true); Directory.CreateDirectory(dir);
  var ins=Devices.List(true); var v=ins.First(x=>x.Name.StartsWith(a.Length>2?a[2]:"Viol")&&!x.Maker.Contains("VB-Audio")); var cm=ins.First(x=>x.Name.Contains("VB-Audio")); var outs=Devices.List(false); var co=outs.First(x=>x.Name.StartsWith(a.Length>1?a[1]:"CABLE Input"));
  var cb=Devices.Cables(ins,outs); foreach(var c in cb) Console.WriteLine("  cabo: "+c.Full+" <- "+outs.First(x=>x.Id==c.Out).Name+" de fabrica="+c.Fresh); Ok(cb.Count>0&&outs.First(x=>x.Id==cb[0].Out).Name.StartsWith("CABLE Input"),"acha o cabo e a ponta certa"); Devices.Rename(cb[0].Mic,cb[0].Name); Ok(Devices.List(true).First(x=>x.Id==cb[0].Mic).Name==cb[0].Full,"grava o nome (o mesmo que ja estava)");
  File.Delete(Path.Combine(a[0],"mix.wav")); // metronomo de teste
  var rc=new Recorder(Path.Combine(dir,"base.wav")); var l=new float[4800]; for(int k=0;k<100;k++){ Array.Clear(l,0,4800); if(k%5==0) for(int i=0;i<200;i++) l[i]=(float)(0.6*Math.Sin(i*0.4)); rc.WaitRoom(); rc.Write(l,l,4800); } rc.Finish();
  var tl=new Timeline{Folder=dir}; var tb=new Track{Key="b",Name="Base"}; var t1=new Track{Key="1",Name="Violao"}; var t2=new Track{Key="2",Name="Cabo"}; tl.Tracks.AddRange(new[]{tb,t1,t2});
  tl.Edit(new[]{new Clip(tb,tl.Map(Path.Combine(dir,"base.wav")),0,0,long.MaxValue/4)});
  var s1=new Source{Hear=false}; var s2=new Source{Hear=false}; s2.Chain.Noise.Enabled=false; s1.Start(v.Id,false,128); s2.Start(cm.Id,false,128); s2.Channel=1;
  // placa simulada: "ouve" a base com 7 ms de buffer e devolve com 3 ms de atraso de captura, num relogio 100 ppm mais rapido
  var s3=new Source{Active=true,BlockFrames=128,AgeMs=3}; var t3=new Track{Key="3",Name="Simulada"}; tl.Tracks.Add(t3); Feed ff=null; bool end=false;
  var sim=new Thread(delegate(){ ff=new Feed(tl.Player,48000,96); var dl=new float[4096]; long w=0; float[] p=new float[128],q=new float[128]; var sw=System.Diagnostics.Stopwatch.StartNew(); while(!end){ while(w<sw.Elapsed.TotalSeconds*48004.8){ Array.Clear(p,0,128);Array.Clear(q,0,128); ff.Mix(p,q,128,true); for(int i=0;i<128;i++){ dl[w&4095]=p[i]; p[i]=dl[(w-480)&4095]; w++; } s3.Write(p,p,128);} Thread.Sleep(1);} }); sim.IsBackground=true; sim.Priority=ThreadPriority.Highest;
  var o=new Output(co.Id,false,false,128); o.Start(); o.Connect(new Sound[]{s1,s2,tl.Player}); tl.Listen(new[]{s1,s2,s3}); tl.Start(); sim.Start(); Thread.Sleep(1500);
  Console.WriteLine("entradas: "+s1.Period+"@"+s1.Rate+" rapido="+s1.Fast+" / "+s2.Period+"@"+s2.Rate);
  tl.Pos=0; tl.Record(new[]{new KeyValuePair<Source,Track>(s1,t1),new KeyValuePair<Source,Track>(s2,t2),new KeyValuePair<Source,Track>(s3,t3)}); Thread.Sleep(4500);
  // troca a saida no meio da gravacao, como ao ir para outro programa
  o.Stop(); o=new Output(co.Id,true,false,128); o.Start(); o.Connect(new Sound[]{s1,s2,tl.Player}); Thread.Sleep(5000);
  Ok(!s1.Failed&&!s2.Failed&&!o.Failed&&tl.Recording,"trocar a saida nao para a gravacao"); Ok(tl.Takes[0].Count>1500,"onda desenhada durante a gravacao: "+tl.Takes[0].Count);
  float heard=ff.DelayMs+7; string er=tl.StopAll(heard); Ok(er==null&&tl.Clips.Length==4,"gravou 3 faixas separadas junto com a base "+er);
  Console.WriteLine("  atraso compensado: ouvido "+heard.ToString("0.0")+" ms"); var c2=tl.Clips.Last(c=>c.T==t3); var ck=Clicks(c2.W,c2.Offset,c2.Length); var late=ck.Where(x=>x+c2.Start>5*48000+12000).Select(x=>((x+c2.Start+6000)%24000-6000)/48.0).ToArray(); var early=ck.Where(x=>x+c2.Start<4*48000).Select(x=>((x+c2.Start+6000)%24000-6000)/48.0).ToArray();
  Console.WriteLine("  desvio das batidas (ms) antes da troca: "+string.Join(" ",early.Select(x=>x.ToString("0.0")))+" | depois: "+string.Join(" ",late.Select(x=>x.ToString("0.0")))); Ok(late.Length>4&&late.Concat(early).All(x=>Math.Abs(x)<3),"batidas regravadas caem no tempo certo");
  var c1=tl.Clips.First(c=>c.T==t1); Ok(Math.Abs(c1.W.Frames-c2.W.Frames)<=480,"faixas com o mesmo tamanho"); int emp=o.Feeds.Sum(f=>f.Empty); Console.WriteLine("  vazios="+string.Join("/",o.Feeds.Select(f=>f.Empty.ToString()))+" simulada="+ff.Empty+" total="+emp+" atrasos="+o.Late+" travadas="+tl.Stalls+" falhas="+(s1.Glitch+s2.Glitch));
  // tocar para sozinho no fim
  tl.Pos=tl.End-24000; tl.Play(); Ok(tl.Playing,"toca"); Thread.Sleep(900); Ok(!tl.Playing,"para sozinho no fim");
  // edicao, desfazer, salvar, abrir
  long L0=c1.Length; tl.Replace(c1,new Clip(t1,c1.W,c1.Start,c1.Offset,48000),new Clip(t1,c1.W,c1.Start+48000,c1.Offset+48000,L0-48000)); Ok(tl.Clips.Length==5,"dividir"); tl.Undo(); Ok(tl.Clips.Length==4&&tl.Clips.Contains(c1),"desfazer"); t1.Mute=true; tl.Save();
  tl.Export(Path.Combine(a[0],"mix.wav")); var mx=new WavMap(Path.Combine(a[0],"mix.wav")); Ok(mx.Frames>=tl.End&&Clicks(mx,0,48000*3).Count>=5,"exportar mixagem "+mx.Frames/48000.0+" s");
  long en=tl.End; int lost=tl.Load(dir); Ok(lost==0&&tl.Clips.Length==4&&tl.End==en&&tl.Tracks[1].Mute,"salvar e abrir de novo");
  using(var w=new BinaryWriter(File.Create(Path.Combine(a[0],"im.wav")))){ int n=44100*2; w.Write(0x46464952);w.Write(36+n*2);w.Write(0x45564157);w.Write(0x20746d66);w.Write(16);w.Write((short)1);w.Write((short)1);w.Write(44100);w.Write(88200);w.Write((short)2);w.Write((short)16);w.Write(0x61746164);w.Write(n*2);for(int i=0;i<n;i++)w.Write((short)(16000*Math.Sin(2*Math.PI*441*i/44100.0))); }
  var im=new WavMap(tl.Import(Path.Combine(a[0],"im.wav"))); int zc=0; for(long i=1001;i<49001;i++) if(im.At(i-1,0)<0&&im.At(i,0)>=0) zc++; Ok(Math.Abs(im.Frames-96000)<3&&Math.Abs(zc-441)<=1,"importar WAV 44,1 kHz sem mudar o tom ("+zc+" Hz)");
  tl.Close(); s1.Stop(); s2.Stop(); o.Stop(); return bad; } }
