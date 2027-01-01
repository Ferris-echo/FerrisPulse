// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️
// Sennheiser / EPOS GSP 370 电量查询与可选侧音。贡献：BlueQWQ。
// 协议参考：NasirA1991/gsp370-tray (docs/protocol.md)。侧音不可回读。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Ports;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace RazerBatteryTray
{
    public sealed class Gsp370Driver : HardwareDriverBase
    {
        private const int Unknown = -1;
        private const int Offline = -2;
        private const string UsbSerial = @"SYSTEM\CurrentControlSet\Services\usbser\Enum";
        private static readonly byte[] Query = { 0x01, 0x9C, 0xFC, 0x00 };

        public override string DriverId { get { return "BuiltIn:Gsp370"; } }
        public override string Brand { get { return "EPOS"; } }

        public override bool CanHandle(MouseBatteryInfo dev)
        {
            return dev != null && dev.Category == DeviceCategory.Headset &&
                string.Equals(dev.DriverId, DriverId, StringComparison.OrdinalIgnoreCase);
        }

        public override void PopulateCapabilities(MouseBatteryInfo dev)
        {
            if (dev == null) return;
            dev.DriverId = DriverId;
            dev.Capabilities = new DeviceCapabilities { SupportsBattery = true, SupportsSidetone = true };
            dev.SupportsDpiWrite = false;
        }

        public static bool IsReceiver(string instance)
        {
            return instance != null && Regex.IsMatch(instance,
                @"\AUSB\\VID_1395&PID_(009A|00AB)&MI_04\\[^\\]+\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        // Skip asynchronous events and incomplete frames. Never clamp invalid values to 100%.
        public static int ParseBattery(byte[] data, int count)
        {
            if (data == null || count > data.Length) return Unknown;
            for (int i = 0; i + 7 <= count; i++)
            {
                if (data[i] != 4 || data[i + 1] != 14 || data[i + 3] != 1 ||
                    data[i + 4] != 0x9C || data[i + 5] != 0xFC) continue;
                int length = data[i + 2];
                if (i + 3 + length > count) continue;
                if ((length == 4 || length == 5) && data[i + 6] == 0x0C) return Offline;
                if (length == 5 && data[i + 6] == 0 && data[i + 7] <= 100)
                    return data[i + 7];
            }
            return Unknown;
        }

        private static SerialPort CreatePort(string name)
        {
            // With both control lines low the EPOS 00AB stopped answering until replugged.
            return new SerialPort(name, 921600, Parity.None, 8, StopBits.One) {
                DtrEnable = true, RtsEnable = true, WriteTimeout = 500
            };
        }

        private static int ReadBattery(string name)
        {
            using (SerialPort port = CreatePort(name))
            {
                port.Open();
                port.DiscardInBuffer(); // Drop any reply left by a previous session.
                Thread.Sleep(550); // Allow the Windows usbser control lines to settle.
                port.Write(Query, 0, Query.Length);
                Stopwatch timer = Stopwatch.StartNew();
                byte[] buffer = new byte[256];
                int used = 0;
                while (used < buffer.Length)
                {
                    int remaining = 1500 - (int)timer.ElapsedMilliseconds;
                    if (remaining <= 0) break;
                    port.ReadTimeout = remaining;
                    int n = port.Read(buffer, used, buffer.Length - used);
                    if (n == 0) break;
                    used += n;
                    int result = ParseBattery(buffer, used);
                    if (result != Unknown) return result;
                }
            }
            return Unknown;
        }

        private static string GetDeviceId(string instance)
        {
            // COM numbers can change. Keep registry path separators out of DeviceId.
            return "EPOS:GSP370:" + instance.ToUpperInvariant().Replace('\\', ':');
        }

        private static string PortName(string instance)
        {
            string path = @"SYSTEM\CurrentControlSet\Enum\" + instance + @"\Device Parameters";
            string name;
            using (RegistryKey key = Registry.LocalMachine.OpenSubKey(path))
                name = key == null ? null : key.GetValue("PortName") as string;
            return name != null && Regex.IsMatch(name, @"\ACOM[1-9][0-9]*\z") ? name : null;
        }

        // Query only. A normal scan may also restore a saved sidetone setting.
        internal int ProbeBattery(string instance)
        {
            if (HardwareCommandBus.IsHardwareSandboxActive || !IsReceiver(instance) ||
                HardwareDriverRegistry.IsExternallyOwnedPath(instance)) return -4;
            using (var ports = Registry.LocalMachine.OpenSubKey(UsbSerial))
            {
                if (ports == null) return -3;
                int count = (int)ports.GetValue("Count",0);
                for (int i=0;i<count;i++)
                {
                    if (!String.Equals(ports.GetValue(i.ToString()) as string,instance,StringComparison.OrdinalIgnoreCase)) continue;
                    string name=PortName(instance);
                    if (name==null) return -5;
                    return ReadBattery(name);
                }
            }
            return -3;
        }

        public static byte[][] SidetoneFrames(int percent)
        {
            if (percent < 0 || percent > 100) throw new ArgumentOutOfRangeException("percent");
            int level = percent == 0 ? 0 : 6 + (percent - 1) * 10 / 99;
            return new byte[][] {
                new byte[] { 1, (byte)(percent == 0 ? 0xA1 : 0xA0), 0xFC, 0 },
                new byte[] { 1, 0xA2, 0xFC, 1, (byte)level }
            };
        }

        public static int Ack(byte[] bytes, int length, byte op)
        {
            if (bytes == null || length > bytes.Length) return 0;
            for (int i = 0; i + 7 <= length; i++)
                if (bytes[i] == 4 && bytes[i+1] == 14 && bytes[i+2] == 4 &&
                    bytes[i+3] == 1 && bytes[i+4] == op && bytes[i+5] == 0xFC)
                    return bytes[i+6] == 0 ? 1 : -1;
            return 0;
        }

        private static bool SendAndConfirm(SerialPort port, byte[] frame)
        {
            Thread.Sleep(100);
            port.Write(frame, 0, frame.Length);
            byte[] buffer = new byte[256];
            Stopwatch clock = Stopwatch.StartNew();
            int used = 0;
            while (used < buffer.Length)
            {
                int remaining = 1500 - (int)clock.ElapsedMilliseconds;
                if (remaining <= 0) break;
                port.ReadTimeout = remaining;
                int n = port.Read(buffer, used, buffer.Length - used);
                if (n == 0) break;
                used += n;
                int state = Ack(buffer, used, frame[1]);
                if (state != 0) return state == 1;
            }
            return false;
        }

        public override bool ExecuteCustomAction(MouseBatteryInfo dev, string actionId, int value)
        {
            if (HardwareCommandBus.IsHardwareSandboxActive || !CanHandle(dev) || !dev.IsConnected ||
                actionId != "sidetone" || value < 0 || value > 100 || !IsReceiver(dev.HardwareId) ||
                dev.DeviceId != GetDeviceId(dev.HardwareId) ||
                HardwareDriverRegistry.IsExternallyOwnedPath(dev.HardwareId)) return false;
            // Never use a stale PortName after a dongle has been unplugged.
            using (RegistryKey active = Registry.LocalMachine.OpenSubKey(UsbSerial))
            {
                if (active == null) return false;
                for (int i = 0; i < (int)active.GetValue("Count", 0); i++)
                {
                    if (!string.Equals(active.GetValue(i.ToString()) as string, dev.HardwareId,
                        StringComparison.OrdinalIgnoreCase)) continue;
                    string name = PortName(dev.HardwareId);
                    if (name == null) return false;
                    using (SerialPort port = CreatePort(name))
                    {
                        port.Open();
                        port.DiscardInBuffer();
                        Thread.Sleep(450);
                        foreach (byte[] frame in SidetoneFrames(value))
                            if (!SendAndConfirm(port, frame)) return false;
                        return true;
                    }
                }
            }
            return false;
        }

        private readonly HashSet<string> connected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // FC9C reports only a percentage. Keep this UI hint separate from hardware
        // charging state, cached battery readings and low-battery notifications.
        private sealed class Trend
        {
            internal int Level, Rises;
            internal DateTime LastRise, LastSample;
        }
        private readonly Dictionary<string,Trend> trends = new Dictionary<string,Trend>(StringComparer.OrdinalIgnoreCase);

        private bool Rising(string instance, int level, DateTime now)
        {
            Trend t;
            if (!trends.TryGetValue(instance,out t) || now < t.LastSample ||
                (now-t.LastSample).TotalMinutes > 10 || level < t.Level || level >= 100)
            {
                trends[instance] = new Trend { Level=level, LastSample=now };
                return false;
            }
            if ((now-t.LastRise).TotalMinutes > 10) t.Rises=0;
            if (level > t.Level)
            {
                t.Rises++;
                t.LastRise=now;
            }
            t.LastSample=now;
            t.Level=level;
            return t.Rises>=2;
        }

        private MouseBatteryInfo QueryReceiver(string instance)
        {
            string name = PortName(instance);
            if (name == null) return null;

            int level;
            lock (HardwareCommandBus.GetDeviceLock(new MouseBatteryInfo { HardwareFingerprint = instance }))
                level = ReadBattery(name);
            if (level == Unknown) return null;
            string id = GetDeviceId(instance);
            DateTime updated = DateTime.Now;
            bool sleeping = level == Offline;
            if (sleeping)
            {
                connected.Remove(instance);
                trends.Remove(instance);
                bool charging;
                string cachedName;
                if (!DriverStateStore.TryLoadBatteryState(id, out level, out charging, out cachedName, out updated))
                    return null;
            }
            else
            {
                DriverStateStore.SaveBatteryState(id, level, false, "GSP 370");
            }
            MouseBatteryInfo device = CreateDevice(instance, level, sleeping, updated);
            if (!sleeping && connected.Add(instance))
            {
                int restore, value;
                lock (HardwareCommandBus.GetDeviceLock(device))
                {
                    if (DriverStateStore.TryLoadCustomActionValue(id, "restoreSidetone", out restore) && restore == 1 &&
                        DriverStateStore.TryLoadCustomActionValue(id, "sidetone", out value))
                        HardwareCommandBus.ExecuteCustomAction(device, "sidetone", value);
                }
            }
            return device;
        }

        private MouseBatteryInfo CreateDevice(string instance, int level, bool sleeping, DateTime updated)
        {
            if (sleeping) trends.Remove(instance);
            MouseBatteryInfo device = new MouseBatteryInfo {
                DeviceId = GetDeviceId(instance), HardwareId = instance, HardwareFingerprint = instance,
                Brand = Brand, Category = DeviceCategory.Headset, DeviceName = "GSP 370",
                Transport = "2.4G 无线", IsConnected = !sleeping, IsSleeping = sleeping,
                IsDonglePresent = true, BatteryPercent = level, ExactBatteryPercent = level,
                LastUpdated = updated, IsChargingUnknown = true,
                ChargingEstimated = !sleeping && Rising(instance,level,updated)
            };
            PopulateCapabilities(device);
            return device;
        }

        public override List<MouseBatteryInfo> QueryDevices()
        {
            lock (connected) return ScanReceivers();
        }

        private List<MouseBatteryInfo> ScanReceivers()
        {
            List<MouseBatteryInfo> result = new List<MouseBatteryInfo>();
            if (HardwareCommandBus.IsHardwareSandboxActive) return result;
            // Only active usbser instances. Never probe arbitrary COM ports or the media-key HID.
            using (RegistryKey ports = Registry.LocalMachine.OpenSubKey(UsbSerial))
            {
                if (ports == null) { connected.Clear(); trends.Clear(); return result; }
                HashSet<string> present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int count = (int)ports.GetValue("Count", 0);
                for (int i = 0; i < count; i++)
                {
                    string instance = ports.GetValue(i.ToString()) as string;
                    if (!IsReceiver(instance) || HardwareDriverRegistry.IsExternallyOwnedPath(instance)) continue;
                    present.Add(instance);
                    try
                    {
                        MouseBatteryInfo device = QueryReceiver(instance);
                        if (device != null) result.Add(device);
                    }
                    catch (UnauthorizedAccessException) { } // EPOS Gaming Suite may own the port.
                    catch (IOException) { } // Receiver unplugged during this scan.
                    catch (TimeoutException) { }
                    catch (InvalidOperationException) { }
                    catch (ArgumentException) { }
                }
                foreach (string key in new List<string>(trends.Keys))
                    if (!present.Contains(key)) trends.Remove(key);
                connected.RemoveWhere(delegate(string id) { return !present.Contains(id); });
            }
            return result;
        }
    }
}
