// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️
// 按端点 GUID 路由。只打开用户选定的麦克风，不更改系统默认设备，不录音。
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace RazerBatteryTray
{
    public sealed partial class HeadsetEndpoint
    {
        public Guid Id { get; private set; }
        public string Name { get; private set; }
        public string DevicePath { get; private set; }
        public bool Capture { get; private set; }

        public override string ToString() { return Name + "  ·  " + Id.ToString("N").Substring(0, 6); }

        // Windows USB composite siblings share VID/PID and the instance prefix before
        // the final interface number. Never select by a partial product name alone.
        public static bool SameReceiver(string receiver, string endpoint)
        {
            if (String.IsNullOrEmpty(receiver) || String.IsNullOrEmpty(endpoint)) return false;
            int split = receiver.LastIndexOf('&');
            if (split <= receiver.LastIndexOf('\\') || !receiver.EndsWith("&0004", StringComparison.OrdinalIgnoreCase))
                return false;
            string expected = receiver.ToUpperInvariant().Replace("&MI_04\\", "&MI_00\\");
            return expected != receiver.ToUpperInvariant() &&
                endpoint.EndsWith(expected.Substring(0, split) + "&0000", StringComparison.OrdinalIgnoreCase);
        }

        public static List<HeadsetEndpoint> List(bool capture)
        {
            List<HeadsetEndpoint> endpoints = new List<HeadsetEndpoint>();
            string root = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\" + (capture ? "Capture" : "Render");
            using (RegistryKey audio = Registry.LocalMachine.OpenSubKey(root))
            {
                if (audio == null) return endpoints;
                foreach (string keyName in audio.GetSubKeyNames())
                {
                    Guid id;
                    if (!Guid.TryParse(keyName, out id)) continue;
                    using (RegistryKey ep = audio.OpenSubKey(keyName))
                    {
                        if (ep == null || (int)ep.GetValue("DeviceState", 0) != 1) continue;
                        using (RegistryKey props = ep.OpenSubKey("Properties"))
                        {
                            if (props == null) continue;
                            const string prop = "{b3f8fa53-0004-438e-9003-51a46e139bfc},";
                            string label = props.GetValue("{a45c254e-df1c-4efd-8020-67d146a850e0},2") as string;
                            endpoints.Add(new HeadsetEndpoint {
                                Id = id, Capture = capture,
                                DevicePath = props.GetValue(prop + "2", "") as string,
                                Name = label + " · " + props.GetValue(prop + "6", "")
                            });
                        }
                    }
                }
            }
            return endpoints;
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class Enumerator { }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDevices
        {
            void EnumAudioEndpoints();
            void GetDefaultAudioEndpoint();
            void GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice device);
        }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDevice
        {
            void Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
        }
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IVolume
        {
            void Register(); void Unregister(); void GetCount(); void SetDb();
            void SetScalar(float value, IntPtr context);
            void GetDb();
            void GetScalar(out float value);
            void SetChannelDb(); void SetChannel(); void GetChannelDb(); void GetChannel();
            void SetMute([MarshalAs(UnmanagedType.Bool)] bool value, IntPtr context);
            void GetMute([MarshalAs(UnmanagedType.Bool)] out bool value);
        }
        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMeter { void GetPeakValue(out float peak); }

        public sealed class Microphone : IDisposable
        {
            private IVolume volume;
            private IMeter meter;
            public Microphone(HeadsetEndpoint endpoint)
            {
                if (endpoint == null || !endpoint.Capture) throw new ArgumentException("请选择录音设备。");
                IDevices devices = (IDevices)new Enumerator();
                IDevice device = null;
                try
                {
                    devices.GetDevice("{0.0.1.00000000}." + endpoint.Id.ToString("B"), out device);
                    object obj;
                    Guid iid = typeof(IVolume).GUID;
                    device.Activate(ref iid, 23, IntPtr.Zero, out obj);
                    volume = (IVolume)obj;
                    iid = typeof(IMeter).GUID;
                    try
                    {
                        device.Activate(ref iid, 23, IntPtr.Zero, out obj);
                        meter = (IMeter)obj;
                    }
                    catch (COMException) { } // Some capture endpoints have no peak meter.
                }
                catch { Dispose(); throw; }
                finally
                {
                    if (device != null) Marshal.ReleaseComObject(device);
                    Marshal.ReleaseComObject(devices);
                }
            }
            public int Level { get { float v; volume.GetScalar(out v); return (int)Math.Round(v * 100); } }
            public bool Muted { get { bool v; volume.GetMute(out v); return v; } }
            public int Peak
            {
                get
                {
                    if (meter == null) return -1;
                    float peak;
                    meter.GetPeakValue(out peak);
                    return Math.Max(0, Math.Min(100, (int)(peak * 100)));
                }
            }
            public void Apply(int level, bool mute)
            {
                if (level < 0 || level > 100 || HardwareCommandBus.IsHardwareSandboxActive)
                    throw new InvalidOperationException("禁止写入麦克风。");
                if (mute && !Muted) volume.SetMute(true, IntPtr.Zero);
                if (level != Level) volume.SetScalar(level / 100f, IntPtr.Zero);
                if (!mute && Muted) volume.SetMute(false, IntPtr.Zero);
            }
            public void Dispose()
            {
                if (meter != null) { Marshal.ReleaseComObject(meter); meter = null; }
                if (volume != null) { Marshal.ReleaseComObject(volume); volume = null; }
            }
        }
    }
}
