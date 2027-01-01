// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️
// Sennheiser / EPOS GSP 370 电量查询。贡献：BlueQWQ。
// 协议参考：NasirA1991/gsp370-tray (docs/protocol.md)。只使用 0x9C。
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
            dev.Capabilities = new DeviceCapabilities { SupportsBattery = true };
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

        private MouseBatteryInfo QueryReceiver(string instance)
        {
            string path = @"SYSTEM\CurrentControlSet\Enum\" + instance + @"\Device Parameters";
            string name;
            using (RegistryKey key = Registry.LocalMachine.OpenSubKey(path))
                name = key == null ? null : key.GetValue("PortName") as string;
            if (name == null || !Regex.IsMatch(name, @"\ACOM[1-9][0-9]*\z")) return null;

            int level = ReadBattery(name);
            if (level == Unknown) return null;
            string id = GetDeviceId(instance);
            DateTime updated = DateTime.Now;
            bool sleeping = level == Offline;
            if (sleeping)
            {
                bool charging;
                string cachedName;
                if (!DriverStateStore.TryLoadBatteryState(id, out level, out charging, out cachedName, out updated))
                    return null;
            }
            else
            {
                DriverStateStore.SaveBatteryState(id, level, false, "GSP 370");
            }
            return CreateDevice(instance, level, sleeping, updated);
        }

        private MouseBatteryInfo CreateDevice(string instance, int level, bool sleeping, DateTime updated)
        {
            MouseBatteryInfo device = new MouseBatteryInfo {
                DeviceId = GetDeviceId(instance), HardwareId = instance, HardwareFingerprint = instance,
                Brand = Brand, Category = DeviceCategory.Headset, DeviceName = "GSP 370",
                Transport = "2.4G 无线", IsConnected = !sleeping, IsSleeping = sleeping,
                IsDonglePresent = true, BatteryPercent = level, ExactBatteryPercent = level,
                LastUpdated = updated, IsChargingUnknown = true
            };
            PopulateCapabilities(device);
            return device;
        }

        public override List<MouseBatteryInfo> QueryDevices()
        {
            List<MouseBatteryInfo> result = new List<MouseBatteryInfo>();
            if (HardwareCommandBus.IsHardwareSandboxActive) return result;
            // Only active usbser instances. Never probe arbitrary COM ports or the media-key HID.
            using (RegistryKey ports = Registry.LocalMachine.OpenSubKey(UsbSerial))
            {
                if (ports == null) return result;
                int count = (int)ports.GetValue("Count", 0);
                for (int i = 0; i < count; i++)
                {
                    string instance = ports.GetValue(i.ToString()) as string;
                    if (!IsReceiver(instance) || HardwareDriverRegistry.IsExternallyOwnedPath(instance)) continue;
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
            }
            return result;
        }
    }
}
