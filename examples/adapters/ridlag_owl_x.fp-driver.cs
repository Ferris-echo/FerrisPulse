using System;
using System.Collections.Generic;
using System.Diagnostics;
using RazerBatteryTray;

namespace FerrisPulse.Extensions
{
    public sealed class OwlXBatteryDriver : HardwareDriverBase
    {
        private const int Vid = 0x362D;
        private const int Pid = 0xFF09;
        private static readonly object Gate = new object();

        public override string DriverId { get { return "ridlag_owl_x_362d_ff09"; } }
        private const string ModelName = "猫头鹰 Owl X";
        public override string Brand { get { return "赴极"; } }
        public override bool IsExternalPackage { get { return true; } }
        public override int Priority { get { return 300; } }

        public override bool MatchesVidPid(int vid, int pid)
        {
            return vid == Vid && pid == Pid;
        }

        public override bool CanHandle(MouseBatteryInfo dev)
        {
            return dev != null && dev.DriverId == DriverId;
        }

        public override void PopulateCapabilities(MouseBatteryInfo dev)
        {
            if (dev == null) return;
            base.PopulateCapabilities(dev);
            dev.Capabilities.SupportsBattery = true;
            bool ready = !dev.IsSleeping && dev.DpiStageCount == 5 && dev.DpiStages != null;
            dev.Capabilities.SupportsDpi = ready;
            dev.Capabilities.SupportsDpiStages = ready;
            dev.SupportsDpiWrite = ready;
            dev.Capabilities.MinDpi = 100;
            dev.Capabilities.MaxDpi = 50000;
            dev.Capabilities.DpiStep = 1;
            bool rateReady = !dev.IsSleeping && Array.IndexOf(Rates, dev.PollingRate) >= 0;
            dev.Capabilities.SupportsPollingRate = rateReady;
            dev.SupportsPollingRateWrite = rateReady;
            dev.SupportedPollingRates = rateReady ? (int[])Rates.Clone() : new int[0];
            dev.Capabilities.SupportedPollingRates = dev.SupportedPollingRates;
            dev.MaxPollingRate = rateReady ? Rates[Rates.Length - 1] : 0;
        }

        private static bool IsReceiver(HidDeviceDescriptor ep)
        {
            if (ep == null || ep.VendorId != Vid || ep.ProductId != Pid ||
                ep.UsagePage != 0xFFC1 || ep.Usage != 1 ||
                ep.InputReportLength != 64 || ep.OutputReportLength != 64 ||
                ep.FeatureReportLength != 0 || string.IsNullOrEmpty(ep.DevicePath))
                return false;
            string path = ep.DevicePath.ToUpperInvariant();
            string identity = path + " " + (ep.InstanceId ?? "").ToUpperInvariant();
            return path.StartsWith(@"\\?\HID#VID_362D&PID_FF09", StringComparison.Ordinal) &&
                !identity.Contains("HIDI2C") && !identity.Contains("VIRTUAL") &&
                !identity.Contains("VHF") && !identity.Contains("ROOT\\") &&
                !identity.Contains("VIGEM");
        }

        // Windows includes the report ID at index 0. WebHID data starts at index 1.
        private static byte[] ReadReply(IntPtr handle, byte reportId, byte command)
        {
            Stopwatch timer = Stopwatch.StartNew();
            for (int i = 0; i < 8; i++)
            {
                int remaining = 500 - (int)timer.ElapsedMilliseconds;
                byte[] frame;
                if (remaining <= 0 || !HidTransport.ReadReportExact(handle, 64, remaining, out frame))
                    break;
                if (frame != null && frame.Length == 64 && frame[0] == reportId && frame[1] == command)
                    return frame;
            }
            return null;
        }

        private static bool IsOwlOnline(byte[] status)
        {
            // B6 03, first paired device 362D:FF0B, online.
            return status != null && status.Length == 64 && status[0] == 0xB6 &&
                status[1] == 3 && status[3] == 0x2D && status[4] == 0x36 &&
                status[5] == 0x0B && status[6] == 0xFF && status[7] == 1;
        }

        private static bool Decode(byte[] frame, out int percent, out bool charging)
        {
            percent = 0;
            charging = false;
            if (frame == null || frame.Length != 64 || frame[0] != 0xB4 || frame[1] != 6)
                return false;
            percent = frame[20] & 0x7F;
            charging = (frame[20] & 0x80) != 0;
            return percent <= 100;
        }

        // WebHID getXYV6 / setXYV6. Five visible entries per axis, 16 bytes apart.
        private static int ValueAt(byte[] frame, int offset)
        {
            return frame[offset] | (frame[offset + 1] << 8);
        }

        private static bool ValidTable(byte[] frame)
        {
            if (frame == null || frame.Length != 64 || frame[0] != 0xB4 || frame[1] != 0x49 ||
                frame[2] >= 5 || frame[2] != frame[3] || frame[2] != frame[4] || frame[5] != 6)
                return false;
            // The factory table had 50000 after both five-entry arrays. The
            // web driver's first edit zeroed both words. Accept only those layouts.
            int extra = ValueAt(frame, 16);
            if ((extra != 0 && extra != 50000) || ValueAt(frame, 32) != extra) return false;
            for (int i = 6; i < 64; i++)
            {
                if (i == 16 || i == 32) { i++; continue; }
                if (i < 16 || (i >= 22 && i < 32))
                {
                    int value = ValueAt(frame, i);
                    if (value < 100 || value > 50000) return false;
                    i++;
                }
                else if (frame[i] != 0) return false;
            }
            return true;
        }

        private static byte[] ReadTable(IntPtr handle)
        {
            byte[] request = new byte[64];
            request[0] = 0xB3;
            request[1] = 0x49;
            if (!HidTransport.WriteReport(handle, request, 64, 500)) return null;
            byte[] table = ReadReply(handle, 0xB4, 0x49);
            return ValidTable(table) ? table : null;
        }

        private static void ApplyTable(MouseBatteryInfo dev, byte[] table)
        {
            int[] x = new int[5], y = new int[5];
            for (int i = 0; i < 5; i++)
            {
                x[i] = ValueAt(table, 6 + 2 * i);
                y[i] = ValueAt(table, 22 + 2 * i);
            }
            dev.DpiStages = x;
            dev.DpiStagesY = y;
            dev.DpiStageCount = 5;
            dev.DpiStage = table[2] + 1;
            dev.Dpi = x[table[2]];
            dev.DpiY = y[table[2]];
        }

        private static byte[] BuildDpi(byte[] table, int stage, int[] x, int[] y)
        {
            if (!ValidTable(table) || stage < 1 || stage > 5 ||
                x == null || y == null || x.Length != 5 || y.Length != 5) return null;
            byte[] tx = new byte[64];
            tx[0] = 0xB3;
            tx[1] = 0x48;
            tx[2] = tx[3] = tx[4] = (byte)(stage - 1);
            tx[5] = table[5];
            for (int i = 0; i < 5; i++)
            {
                if (x[i] < 100 || x[i] > 50000 || y[i] < 100 || y[i] > 50000) return null;
                tx[6 + i * 2] = (byte)(x[i] & 255);
                tx[7 + i * 2] = (byte)(x[i] >> 8);
                tx[22 + i * 2] = (byte)(y[i] & 255);
                tx[23 + i * 2] = (byte)(y[i] >> 8);
            }
            return tx;
        }

        private static bool SameSettings(byte[] tx, byte[] table)
        {
            if (!ValidTable(table)) return false;
            for (int i = 2; i < 64; i++)
            {
                if (i == 16 || i == 32) { i++; continue; }
                if (tx[i] != table[i]) return false;
            }
            return true;
        }

        private static bool CheckIdentity(IntPtr handle)
        {
            byte[] query = new byte[64];
            query[0] = 0xB5;
            query[1] = 3;
            if (!HidTransport.WriteReport(handle, query, 64, 500) ||
                !IsOwlOnline(ReadReply(handle, 0xB6, 3))) return false;
            query[1] = 2;
            query[2] = 1;
            if (!HidTransport.WriteReport(handle, query, 64, 500)) return false;
            byte[] version = ReadReply(handle, 0xB6, 2);
            return version != null && version[2] == 6 && version[3] == 0 &&
                version[4] == 0x2D && version[5] == 0x36 && version[6] == 0x0B &&
                version[7] == 0xFF && (version[10] & 7) == 1 && (version[14] & 1) != 0;
        }

        private bool WithReceiver(MouseBatteryInfo dev, Func<IntPtr, bool> operation)
        {
            if (!CanHandle(dev) || dev.IsSleeping || string.IsNullOrEmpty(dev.HardwareId)) return false;
            lock (Gate)
            {
                foreach (HidDeviceDescriptor ep in HidTransport.Enumerate(Vid, Pid))
                {
                    if (!IsReceiver(ep) || !string.Equals(ep.DevicePath, dev.HardwareId,
                        StringComparison.OrdinalIgnoreCase)) continue;
                    IntPtr handle = HidTransport.Open(ep.DevicePath);
                    if (!HidTransport.IsValidHandle(handle)) return false;
                    try
                    {
                        if (!CheckIdentity(handle)) return false;
                        return operation(handle);
                    }
                    catch (Exception ex) { Trace(ex.Message); return false; }
                    finally { HidTransport.Close(handle); }
                }
            }
            return false;
        }

        private bool AccessDpi(MouseBatteryInfo dev, Func<byte[], byte[]> build)
        {
            return WithReceiver(dev, delegate(IntPtr handle)
            {
                byte[] table = ReadTable(handle);
                if (table == null) return false;
                if (build != null)
                {
                    byte[] tx = build(table);
                    if (tx == null) return false;
                    if (!SameSettings(tx, table))
                    {
                        if (!HidTransport.WriteReport(handle, tx, 64, 500)) return false;
                        byte[] ack = ReadReply(handle, 0xB6, 0xE4);
                        table = ReadTable(handle);
                        if (table != null) ApplyTable(dev, table);
                        if (ack == null || ack[2] != 0 || ack[3] != 0x48 ||
                            !SameSettings(tx, table))
                        {
                            Trace("DPI acknowledgement or readback failed");
                            return false;
                        }
                    }
                }
                ApplyTable(dev, table);
                return true;
            });
        }

        // RIDLAG wireless profile, captured B5 4A payload. Only byte 2 varies.
        private static readonly int[] Rates = { 1000, 2000, 4000, 8000 };
        private static readonly byte[] RatePayload = {
            0x4A, 0, 0, 4, 4, 2, 3, 4, 5, 0, 0, 2, 3, 4, 5, 0, 0, 0, 0, 0
        };

        private static int DecodeRate(byte[] frame)
        {
            if (frame == null || frame.Length != 64 || frame[0] != 0xB6 ||
                frame[1] != 0x4B || frame[3] >= Rates.Length) return 0;
            // Bytes beyond the 20-byte payload contain unrelated report data.
            for (int i = 1; i < RatePayload.Length; i++)
                if (i != 2 && frame[i + 1] != RatePayload[i]) return 0;
            return Rates[frame[3]];
        }

        private static int ReadRate(IntPtr handle)
        {
            byte[] request = new byte[64];
            request[0] = 0xB5;
            request[1] = 0x4B;
            if (!HidTransport.WriteReport(handle, request, 64, 500)) return 0;
            return DecodeRate(ReadReply(handle, 0xB6, 0x4B));
        }

        private static byte[] BuildRate(int rateHz)
        {
            int index = Array.IndexOf(Rates, rateHz);
            if (index < 0) return null;
            byte[] tx = new byte[64];
            tx[0] = 0xB5;
            Array.Copy(RatePayload, 0, tx, 1, RatePayload.Length);
            tx[3] = (byte)index;
            return tx;
        }

        public override bool SetPollingRate(MouseBatteryInfo dev, int rateHz)
        {
            byte[] tx = BuildRate(rateHz);
            if (tx == null) return false;
            return WithReceiver(dev, delegate(IntPtr handle)
            {
                int current = ReadRate(handle);
                if (current == 0)
                {
                    Trace("Unverified polling rate profile");
                    return false;
                }
                if (current != rateHz)
                {
                    if (!HidTransport.WriteReport(handle, tx, tx.Length, 500)) return false;
                    byte[] ack = ReadReply(handle, 0xB6, 0xE4);
                    current = ReadRate(handle);
                    if (current > 0) dev.PollingRate = current;
                    if (ack == null || ack[2] != 0 || ack[3] != 0x4A || current != rateHz)
                    {
                        Trace("Polling rate acknowledgement or readback failed");
                        return false;
                    }
                }
                dev.PollingRate = current;
                return true;
            });
        }

        public override bool SetDpi(MouseBatteryInfo dev, int dpiX, int dpiY, int stage)
        {
            return AccessDpi(dev, delegate(byte[] table)
            {
                int target = stage > 0 ? stage : table[2] + 1;
                if (target > 5 || stage < -1) return null;
                int[] x = new int[5], y = new int[5];
                for (int i = 0; i < 5; i++)
                {
                    x[i] = ValueAt(table, 6 + 2 * i);
                    y[i] = ValueAt(table, 22 + 2 * i);
                }
                // A stage selection must never replace a preset with stale host data.
                if (stage > 0 && dpiX != x[target - 1]) return null;
                if (stage <= 0) x[target - 1] = y[target - 1] = dpiX;
                return BuildDpi(table, target, x, y);
            });
        }

        public override bool UpdateHardwareStages(MouseBatteryInfo dev, int activeStage,
            int[] stagesX, int[] stagesY)
        {
            return AccessDpi(dev, delegate(byte[] table)
            {
                return BuildDpi(table, activeStage, stagesX, stagesY ?? stagesX);
            });
        }

        public override bool FastQueryDpi(MouseBatteryInfo dev, out int dpiX, out int dpiY,
            out int stage, out int count)
        {
            bool ok = AccessDpi(dev, null);
            dpiX = ok ? dev.Dpi : 0;
            dpiY = ok ? dev.DpiY : 0;
            stage = ok ? dev.DpiStage : 0;
            count = ok ? 5 : 0;
            return ok;
        }

        private void Trace(string message)
        {
            HardwareDiagnosticService.RecordDriverTrace(DriverId, "362D:FF09", message);
        }

        private MouseBatteryInfo Query(HidDeviceDescriptor ep)
        {
            string key = "OwlX:362D:FF09:" + ep.DevicePath.ToUpperInvariant();
            int percent;
            bool charging;
            DateTime updated;
            bool sleeping = false;
            byte[] dpiTable = null;
            int rate = 0;
            IntPtr handle = HidTransport.Open(ep.DevicePath);
            if (!HidTransport.IsValidHandle(handle))
            {
                Trace("Cannot open receiver");
                return null;
            }
            try
            {
                // B5 has 20 payload bytes. Windows pads to the collection's maximum length.
                byte[] statusQuery = new byte[64];
                statusQuery[0] = 0xB5;
                statusQuery[1] = 3;
                if (!HidTransport.WriteReport(handle, statusQuery, 64, 500))
                {
                    Trace("Receiver status request failed");
                    return null;
                }
                byte[] status = ReadReply(handle, 0xB6, 3);
                if (status != null && !IsOwlOnline(status))
                {
                    Trace("Owl X not active in the captured receiver slot");
                    return null;
                }
                byte[] answer = null;
                if (status != null)
                {
                    byte[] batteryQuery = new byte[64];
                    batteryQuery[0] = 0xB3;
                    batteryQuery[1] = 6;
                    if (HidTransport.WriteReport(handle, batteryQuery, 64, 500))
                        answer = ReadReply(handle, 0xB4, 6);
                }
                if (Decode(answer, out percent, out charging))
                {
                    updated = DateTime.Now;
                    DriverStateStore.SaveBatteryState(key, percent, charging, ModelName);
                    dpiTable = ReadTable(handle);
                    rate = ReadRate(handle);
                }
                else
                {
                    Trace("Missing or invalid response");
                    string model;
                    if (!DriverStateStore.TryLoadBatteryState(key, out percent, out charging, out model, out updated))
                        return null;
                    sleeping = true;
                }
            }
            finally { HidTransport.Close(handle); }

            MouseBatteryInfo dev = new MouseBatteryInfo();
            dev.DeviceId = key;
            dev.PhysicalUnitId = key;
            dev.HardwareId = ep.DevicePath;
            dev.HardwareFingerprint = "HID:362D:FF09:MS";
            dev.DriverId = DriverId;
            dev.Brand = Brand;
            dev.DeviceName = ModelName;
            dev.Category = DeviceCategory.Mouse;
            dev.Transport = "2.4G 无线";
            dev.BatteryPercent = percent;
            dev.ExactBatteryPercent = percent;
            dev.IsConnected = true;
            dev.IsDonglePresent = true;
            dev.IsSleeping = sleeping;
            dev.IsChargingUnknown = sleeping;
            dev.IsCharging = !sleeping && charging;
            dev.LastUpdated = updated;
            if (dpiTable != null) ApplyTable(dev, dpiTable);
            dev.PollingRate = rate;
            PopulateCapabilities(dev);
            return dev;
        }

        public override List<MouseBatteryInfo> QueryDevices()
        {
            List<MouseBatteryInfo> results = new List<MouseBatteryInfo>();
            lock (Gate)
            {
                foreach (HidDeviceDescriptor ep in HidTransport.Enumerate(Vid, Pid))
                {
                    if (!IsReceiver(ep))
                    {
                        Trace("Skipped non-matching interface");
                        continue;
                    }
                    try
                    {
                        MouseBatteryInfo dev = Query(ep);
                        if (dev != null) results.Add(dev);
                    }
                    catch (Exception ex) { Trace(ex.Message); }
                }
            }
            return results;
        }
    }
}
