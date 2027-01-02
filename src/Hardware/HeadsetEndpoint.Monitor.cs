// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️
// 用户主动开启的本机耳返。只用选定端点，独立线程内申请和释放 WASAPI，不录制文件。
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace RazerBatteryTray
{
    public sealed partial class HeadsetEndpoint
    {
        [StructLayout(LayoutKind.Sequential,Pack=2)]
        private struct Pcm
        {
            public ushort tag, channels;
            public uint rate, bytes;
            public ushort align, bits, extra;
        }

        [ComImport,Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IClient
        {
            void Initialize(int mode,uint flags,long duration,long period,ref Pcm format,IntPtr session);
            void GetBufferSize(out uint frames);
            void GetStreamLatency(out long latency);
            void GetCurrentPadding(out uint padding);
            void IsFormatSupported(); void GetMixFormat(out IntPtr format); void GetDevicePeriod();
            void Start(); void Stop(); void Reset(); void SetEventHandle();
            void GetService(ref Guid iid,[MarshalAs(UnmanagedType.IUnknown)] out object service);
        }
        [ComImport,Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ICapture
        {
            void GetBuffer(out IntPtr data,out uint frames,out uint flags,IntPtr pos,IntPtr time);
            void ReleaseBuffer(uint frames);
            void GetNextPacketSize(out uint frames);
        }
        [ComImport,Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IRender
        {
            void GetBuffer(uint frames,out IntPtr data);
            void ReleaseBuffer(uint frames,uint flags);
        }

        internal sealed class MonitorSession : IDisposable
        {
            private readonly Guid input, output;
            private readonly Action<string> ended;
            private volatile bool stop;
            private readonly Thread worker;
            internal volatile int Percent;
            internal volatile bool MuteReturn;
            internal volatile MicPreviewFilter LocalFilter;
            // UI requests a new window. Only the capture thread opens COM objects
            // and it never writes old packets into the requested window.
            internal volatile LevelWindow InputLevel = new LevelWindow();
            internal void RefreshCapture() { InputLevel=new LevelWindow(); }

            // Six 100 ms blocks of energy, before the return-volume control.
            // Only sums of squares are retained, never audio samples.
            internal sealed class LevelWindow
            {
                private readonly double[] energy=new double[6];
                private int used,blocks;
                private double sum;
                internal volatile int Completed;
                internal volatile int TenthsDb=-1200;

                internal void Add(short[] samples,int count,bool silent)
                {
                    for(int i=0;i<count;i++)
                    {
                        double sample=silent ? 0 : samples[i];
                        sum+=sample*sample;
                        if (++used!=4800) continue;
                        energy[blocks%6]=sum;
                        sum=0;
                        used=0;
                        blocks++;
                        if (blocks>=6) {
                            double total=0;
                            foreach(double e in energy) total+=e;
                            TenthsDb=(int)Math.Round(100*Math.Log10(Math.Max(1e-12,total/(28800.0*32768*32768))));
                        }
                        Completed=blocks;
                    }
                }
            }
            private readonly int duration;
            internal int Peak, Frames, Sent;
            internal volatile int Meter;
            internal double SumSquares;
            internal string Result;

            internal MonitorSession(Guid mic, Guid headphones, int percent, int milliseconds, Action<string> finished)
            {
                if (HardwareCommandBus.IsHardwareSandboxActive || mic == Guid.Empty || headphones == Guid.Empty)
                    throw new InvalidOperationException("请选择麦克风和耳机。");
                input=mic; output=headphones; ended=finished;
                Percent=percent;
                duration=milliseconds==0 ? 0 : Math.Max(1,Math.Min(60000,milliseconds));
                worker = new Thread(Run) { IsBackground=true, Name="FerrisPulse microphone monitor" };
                worker.SetApartmentState(ApartmentState.STA);
                worker.Start();
            }

            private static void Release(object value)
            {
                if (value != null) Marshal.ReleaseComObject(value);
            }

            private static IClient Open(IDevices devices, Guid id, bool capture)
            {
                IDevice device=null;
                IClient client=null;
                try {
                    devices.GetDevice((capture ? "{0.0.1.00000000}." : "{0.0.0.00000000}.")+id.ToString("B"),out device);
                    Guid iid=typeof(IClient).GUID;
                    object obj;
                    device.Activate(ref iid,23,IntPtr.Zero,out obj);
                    client=(IClient)obj;
                    ushort channels=(ushort)(capture ? 1 : 2);
                    var pcm=new Pcm {tag=1,channels=channels,rate=48000,bits=16,
                        align=(ushort)(channels*2),bytes=(uint)(channels*96000)};
                    const uint autoConvertPcm=0x80000000;
                    client.Initialize(0,autoConvertPcm,500000,0,ref pcm,IntPtr.Zero);
                    return client;
                }
                catch { Release(client); throw; }
                finally { Release(device); }
            }

            internal static void Stereo(short[] mono,short[] stereo,int frames,int percent)
            {
                int level=Math.Max(0,Math.Min(100,percent));
                for (int i=0;i<frames;i++) {
                    short v=(short)(mono[i]*level/100);
                    stereo[i*2]=stereo[i*2+1]=v;
                }
            }

            internal static string Failure(string stage,int hr)
            {
                string reason;
                switch (unchecked((uint)hr)) {
                    case 0x80040154: reason="音频组件未注册，请恢复设备原有音效或修复驱动"; break;
                    case 0x8889000A: reason="设备被占用，请退出独占音频的应用"; break;
                    case 0x88890004: reason="设备已失效，请重新选择设备"; break;
                    case 0x88890008: reason="设备不支持当前音频格式"; break;
                    case 0x88890010: reason="Windows 音频服务未运行"; break;
                    case 0x80070005: reason="访问被拒绝，请检查设备权限"; break;
                    default: reason="请在诊断页检查设备"; break;
                }
                return stage+"失败（"+hr.ToString("X8")+"）"+reason;
            }

            // Query the engine format without initializing or starting a stream.
            internal static int CheckFormat(Guid id,bool capture)
            {
                if (HardwareCommandBus.IsHardwareSandboxActive) return 0;
                IDevices devices=null;
                IDevice device=null;
                object client=null;
                IntPtr format=IntPtr.Zero;
                try {
                    devices=(IDevices)new Enumerator();
                    devices.GetDevice((capture ? "{0.0.1.00000000}." : "{0.0.0.00000000}.")+id.ToString("B"),out device);
                    Guid iid=typeof(IClient).GUID;
                    device.Activate(ref iid,23,IntPtr.Zero,out client);
                    ((IClient)client).GetMixFormat(out format);
                    return 0;
                } catch (Exception ex) { return Marshal.GetHRForException(ex); }
                finally {
                    if (format!=IntPtr.Zero) Marshal.FreeCoTaskMem(format);
                    Release(client); Release(device); Release(devices);
                }
            }

            private void Run()
            {
                IDevices devices=null;
                IClient source=null, sink=null;
                ICapture reader=null;
                IRender writer=null;
                RnNoisePreview neural=null;
                string result="麦克风试听已结束。";
                string stage="音频设备枚举";
                try {
                    devices=(IDevices)new Enumerator();
                    stage="耳机初始化";
                    sink=Open(devices,output,false);
                    if (stop) return;
                    var clock=Stopwatch.StartNew();
                    var activeLevel=InputLevel;
                    stage="麦克风初始化";
                    source=Open(devices,input,true);
                    Guid iid=typeof(ICapture).GUID;
                    object obj;
                    source.GetService(ref iid,out obj);
                    reader=(ICapture)obj;
                    stage="耳机播放";
                    iid=typeof(IRender).GUID;
                    sink.GetService(ref iid,out obj);
                    writer=(IRender)obj;
                    uint capacity;
                    sink.GetBufferSize(out capacity);
                    var mono=new short[capacity];
                    var stereo=new short[capacity*2];
                    if (stop) return;
                    sink.Start();
                    stage="麦克风启动";
                    source.Start();
                    while (!stop && (duration==0 || clock.ElapsedMilliseconds<duration)) {
                        var requested=InputLevel;
                        if (requested!=activeLevel) {
                            stage="麦克风重开";
                            source.Stop();
                            Release(reader); reader=null;
                            Release(source); source=null;
                            if (stop) break;
                            source=Open(devices,input,true);
                            iid=typeof(ICapture).GUID;
                            source.GetService(ref iid,out obj);
                            reader=(ICapture)obj;
                            if (stop) break;
                            source.Start();
                            Meter=0;
                            activeLevel=requested;
                            continue;
                        }
                        uint n,flags,padding;
                        stage="麦克风读取";
                        reader.GetNextPacketSize(out n);
                        if (n==0) { Thread.Sleep(3); continue; }
                        IntPtr data;
                        reader.GetBuffer(out data,out n,out flags,IntPtr.Zero,IntPtr.Zero);
                        if (n==0) continue;
                        bool silent=(flags&2)!=0;
                        try {
                            if (n>capacity) continue;
                            if (!silent) Marshal.Copy(data,mono,0,(int)n);
                        } finally { reader.ReleaseBuffer(n); }
                        activeLevel.Add(mono,(int)n,silent);
                        Frames+=(int)n;
                        int packetPeak=0;
                        if (!silent) for (int i=0;i<n;i++) {
                            int v=mono[i];
                            packetPeak=Math.Max(packetPeak,Math.Abs(v));
                            SumSquares+=v*v;
                        }
                        Peak=Math.Max(Peak,packetPeak);
                        Meter=Math.Max(packetPeak,Meter*95/100);
                        stage="耳机播放";
                        sink.GetCurrentPadding(out padding);
                        if (padding+n>capacity || stop) continue; // Drop late packets instead of building latency.
                        silent=silent || MuteReturn;
                        if (!silent) {
                            var filter=LocalFilter;
                            if (filter!=null && filter.Neural) {
                                stage="RNNoise 本地处理";
                                if (neural==null) neural=new RnNoisePreview();
                                neural.Process(mono,(int)n);
                                stage="耳机播放";
                            } else if (neural!=null) { neural.Dispose(); neural=null; }
                            if (filter!=null) filter.Process(mono,(int)n);
                            Stereo(mono,stereo,(int)n,Percent);
                        }
                        writer.GetBuffer(n,out data);
                        try { if (!silent) Marshal.Copy(stereo,0,data,(int)n*2); }
                        finally { writer.ReleaseBuffer(n,silent ? 2u : 0u); }
                        Sent+=(int)n;
                    }
                    result=Frames==0 ? "未收到麦克风数据。" : "试听已自动停止。";
                }
                catch (Exception ex) {
                    result=Failure(stage,Marshal.GetHRForException(ex));
                }
                finally {
                    try { if (source != null) source.Stop(); } catch (COMException) { }
                    try { if (sink != null) sink.Stop(); } catch (COMException) { }
                    Release(reader); Release(writer); Release(source); Release(sink); Release(devices);
                    if (neural!=null) neural.Dispose();
                    Result=result;
                    if (!stop && ended!=null) ended(result);
                }
            }

            public void Dispose()
            {
                stop=true;
                if (worker.IsAlive) worker.Join(150);
            }
        }
    }
}
