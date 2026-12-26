// Interop minimo com a WASAPI (IAudioClient3 = baixa latencia em modo compartilhado).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace ViolaoLimpo
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct WaveFormatExt
    {
        public ushort Tag, Channels; public uint Rate, AvgBytes; public ushort BlockAlign, Bits, CbSize;
        public ushort ValidBits; public uint ChannelMask; public Guid SubFormat;

        public static readonly Guid Pcm = new Guid("00000001-0000-0010-8000-00aa00389b71");
        public static readonly Guid Float = new Guid("00000003-0000-0010-8000-00aa00389b71");

        public static WaveFormatExt Make(int rate, int ch, int container, int valid, bool flt)
        {
            var f = new WaveFormatExt();
            f.Tag = 0xFFFE; f.Channels = (ushort)ch; f.Rate = (uint)rate; f.Bits = (ushort)container;
            f.BlockAlign = (ushort)(ch * container / 8); f.AvgBytes = f.Rate * f.BlockAlign; f.CbSize = 22;
            f.ValidBits = (ushort)valid; f.ChannelMask = ch == 1 ? 4u : ch == 2 ? 3u : 0u; f.SubFormat = flt ? Float : Pcm;
            return f;
        }
        public static WaveFormatExt Read(IntPtr p)
        {
            ushort tag = (ushort)Marshal.ReadInt16(p);
            if (tag == 0xFFFE) return (WaveFormatExt)Marshal.PtrToStructure(p, typeof(WaveFormatExt));
            return Make(Marshal.ReadInt32(p, 4), Marshal.ReadInt16(p, 2), Marshal.ReadInt16(p, 14), Marshal.ReadInt16(p, 14), tag == 3);
        }
        public bool IsFloat { get { return SubFormat == Float; } }
        public override string ToString() { return Rate + "Hz " + Channels + "ch " + ValidBits + "/" + Bits + (IsFloat ? " float" : " pcm"); }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct AudioClientProperties { public uint Size; public int IsOffload; public int Category; public int Options; }

    [StructLayout(LayoutKind.Sequential)]
    public struct PropKey { public Guid Fmt; public int Pid; public PropKey(string g, int p) { Fmt = new Guid(g); Pid = p; } }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    public struct PropVariant { [FieldOffset(0)] public ushort Vt; [FieldOffset(8)] public IntPtr Ptr; }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCo { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out IMMDeviceCollection c);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice d);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice d);
    }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection { [PreserveSig] int GetCount(out int n); [PreserveSig] int Item(int i, out IMMDevice d); }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        [PreserveSig] int OpenPropertyStore(int mode, out IPropertyStore s);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int n); [PreserveSig] int GetAt(int i, out PropKey k);
        [PreserveSig] int GetValue(ref PropKey k, out PropVariant v); [PreserveSig] int SetValue(ref PropKey k, ref PropVariant v); [PreserveSig] int Commit();
    }

    [ComImport, Guid("7ED4EE07-8E67-4CD4-8C1A-2B7A5987AD42"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioClient3
    {
        [PreserveSig] int Initialize(int share, int flags, long dur, long period, ref WaveFormatExt f, IntPtr session);
        [PreserveSig] int GetBufferSize(out int n);
        [PreserveSig] int GetStreamLatency(out long l);
        [PreserveSig] int GetCurrentPadding(out int n);
        [PreserveSig] int IsFormatSupported(int share, ref WaveFormatExt f, IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr f);
        [PreserveSig] int GetDevicePeriod(out long def, out long min);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr h);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        [PreserveSig] int IsOffloadCapable(int cat, out int b);
        [PreserveSig] int SetClientProperties(ref AudioClientProperties p);
        [PreserveSig] int GetBufferSizeLimits(ref WaveFormatExt f, int ev, out long min, out long max);
        [PreserveSig] int GetSharedModeEnginePeriod(IntPtr f, out uint def, out uint fund, out uint min, out uint max);
        [PreserveSig] int GetCurrentSharedModeEnginePeriod(out IntPtr f, out uint p);
        [PreserveSig] int InitializeSharedAudioStream(int flags, uint period, IntPtr f, IntPtr session);
    }
    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr d, out int frames, out int flags, out long pos, out long qpc);
        [PreserveSig] int ReleaseBuffer(int frames);
        [PreserveSig] int GetNextPacketSize(out int frames);
    }
    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAudioRenderClient
    {
        [PreserveSig] int GetBuffer(int frames, out IntPtr d);
        [PreserveSig] int ReleaseBuffer(int frames, int flags);
    }

    public class DeviceInfo
    {
        public string Id, Name, Short = "", Maker = "", Parent = ""; public bool IsDefault; // Name = "Short (Maker)"
        public override string ToString() { return Name; }
    }

    public class Cable { public string Mic, Out, Name, Full; public bool Fresh; } // Fresh: ainda com o nome de fabrica

    public static class Devices
    {
        [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant v);

        const string Desc = "a45c254e-df1c-4efd-8020-67d146a850e0", Dev = "b3f8fa53-0004-438e-9003-51a46e139bfc";
        static string Text(IPropertyStore s, string g, int pid) { var k = new PropKey(g, pid); PropVariant v; if (s.GetValue(ref k, out v) != 0) return null; string t = v.Vt == 31 ? Marshal.PtrToStringUni(v.Ptr) : null; PropVariantClear(ref v); return t; }
        // Troca o nome do aparelho no Windows, igual ao Painel de Som. Nao precisa de administrador.
        public static void Rename(string id, string name)
        {
            IMMDevice d; Check(Enumerator().GetDevice(id, out d), "renomear o canal"); IPropertyStore s; Check(d.OpenPropertyStore(2, out s), "renomear o canal"); var k = new PropKey(Desc, 2); var v = new PropVariant { Vt = 31, Ptr = Marshal.StringToCoTaskMemUni(name) };
            try { Check(s.SetValue(ref k, ref v), "renomear o canal"); Check(s.Commit(), "renomear o canal"); } finally { PropVariantClear(ref v); }
        }
        // Cabos virtuais: a ponta onde eu toco (Out) e o microfone que os outros programas enxergam (Mic).
        public static List<Cable> Cables(List<DeviceInfo> mics, List<DeviceInfo> outs)
        {
            var r = new List<Cable>(); foreach (var m in mics)
            {
                string k = m.Maker.ToLowerInvariant(); bool vac = k.Contains("virtual audio cable"); if (!vac && !(k.Contains("vb-audio") && k.Contains("cable"))) continue; DeviceInfo o = null;
                if (vac && mics.FindAll(x => x.Parent == m.Parent).Count > 1) continue; // VAC completo: varias linhas no mesmo aparelho, nao da para saber o par
                foreach (var x in outs) if (x.Parent == m.Parent && x.Parent != "" && (o == null || o.Short.Contains("16"))) o = x; if (o == null) continue;
                string n = m.Short.ToLowerInvariant(); r.Add(new Cable { Mic = m.Id, Out = o.Id, Name = m.Short, Full = m.Name, Fresh = vac ? n.StartsWith("line ") : n.Contains("cable") && n.Contains("output") });
            }
            return r;
        }

        static IMMDeviceEnumerator Enumerator() { return (IMMDeviceEnumerator)new MMDeviceEnumeratorCo(); }

        public static List<DeviceInfo> List(bool capture)
        {
            var r = new List<DeviceInfo>(); var e = Enumerator(); IMMDevice dd; string def = null;
            if (e.GetDefaultAudioEndpoint(capture ? 1 : 0, 0, out dd) == 0) dd.GetId(out def);
            IMMDeviceCollection c; Check(e.EnumAudioEndpoints(capture ? 1 : 0, 1, out c), "listar aparelhos");
            int n; c.GetCount(out n);
            for (int i = 0; i < n; i++)
            {
                IMMDevice d; if (c.Item(i, out d) != 0) continue;
                var info = new DeviceInfo(); d.GetId(out info.Id); info.IsDefault = info.Id == def; info.Name = info.Id;
                IPropertyStore s;
                if (d.OpenPropertyStore(0, out s) == 0)
                {
                    info.Name = Text(s, Desc, 14) ?? info.Id; info.Short = Text(s, Desc, 2) ?? info.Name; info.Maker = Text(s, Dev, 6) ?? ""; info.Parent = Text(s, Dev, 2) ?? "";
                }
                r.Add(info);
            }
            return r;
        }

        public static IAudioClient3 Open(string id)
        {
            IMMDevice d; Check(Enumerator().GetDevice(id, out d), "abrir o aparelho");
            var iid = typeof(IAudioClient3).GUID; object o; Check(d.Activate(ref iid, 23, IntPtr.Zero, out o), "ativar o aparelho");
            return (IAudioClient3)o;
        }

        public static void Check(int hr, string what)
        {
            if (hr >= 0) return;
            string m = "erro 0x" + hr.ToString("X8");
            switch ((uint)hr)
            {
                case 0x88890004: m = "o aparelho foi desconectado"; break;
                case 0x8889000A: m = "outro programa está usando este aparelho sozinho (o Reaper, por exemplo)"; break;
                case 0x88890008: m = "formato não aceito pelo aparelho"; break;
                case 0x8889000E: m = "o modo exclusivo está bloqueado nas propriedades do aparelho"; break;
                case 0x80070005: m = "o Windows bloqueou o microfone (Configurações > Privacidade > Microfone)"; break;
            }
            throw new AudioException("Não consegui " + what + ": " + m + ".", hr);
        }
    }
    public class AudioException : Exception { public int Code; public AudioException(string m, int c) : base(m) { Code = c; } }
}
