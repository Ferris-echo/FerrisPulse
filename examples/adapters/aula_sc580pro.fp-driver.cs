// ============================================================================
// 模块名称: aula_sc580pro.fp-driver.cs
// 所属区域: 外部动态驱动脚本 (FerrisPulse Extensions, Priority 300)
// 核心职责:
//   AULA（狼蛛）SC580PRO 三模电竞鼠标只读电量驱动。
//   协议来源: 本机官方配置程序 CBMouse.exe v1.0.3 的 device/mouse/sc580pro/MS.ini
//   (Protocol=3, Identify=M138, Sensor=0x3311) + 2026-12-25 实机只读 HID 探测。
//   只实现经实机验证的只读 GetDeviceInfo(0x30)；不重写 SetDpi / SetPollingRate，
//   DPI / 回报率 / 灯效写入一律未启用（未获取写指令实证，遵守物理事实优先）。
// 依赖关系: HidTransport.cs, HardwareDriverBase.cs, MouseBatteryInfo.cs, DriverStateStore.cs
//
// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️:
// 1. 严格 C# 5.0 / .NET Framework 4.0 语法（禁止 $"..." 插值、?.、nameof、out var、=>）。
// 2. 文件必须保存为 UTF-8 with BOM 编码。
// 3. 协议偏移/校验必须来自真实回包，禁止臆造写命令。
// ============================================================================

using System;
using System.Collections.Generic;
using RazerBatteryTray;

namespace FerrisPulse.Extensions
{
    public sealed class AulaSC580ProDriver : HardwareDriverBase
    {
        private const int WiredVid = 0x088D;
        private const int WiredPid = 0x062E;
        private const int WirelessVid = 0x089D;
        private const int WirelessPid = 0x062F;

        private const int TargetUsagePage = 0xFF02; // 配置/电量集合
        private const int TargetUsage = 0x0000;
        private const int ReportLength = 33;

        public override string DriverId { get { return "script.aula.sc580pro"; } }
        public override string Brand { get { return "AULA"; } }
        public override bool IsExternalPackage { get { return true; } }

        public override bool MatchesVidPid(int vid, int pid)
        {
            if (vid == WiredVid && pid == WiredPid) return true;
            if (vid == WirelessVid && pid == WirelessPid) return true;
            return false;
        }

        public override void PopulateCapabilities(MouseBatteryInfo dev)
        {
            if (dev == null) return;
            dev.Capabilities.SupportsBattery = true;
            dev.Capabilities.SupportsDpi = false;
            dev.Capabilities.SupportsDpiStages = false;
            dev.Capabilities.SupportsXyIndependence = false;
            dev.Capabilities.SupportsPollingRate = false;
            dev.Capabilities.SupportsHardwareDpiMonitor = false;
            dev.Capabilities.SensorDescription = "PAW3311 · 只读电量适配";
            dev.Capabilities.ThemeColorHex = "#FF6B00";
        }

        public override List<MouseBatteryInfo> QueryDevices()
        {
            List<MouseBatteryInfo> result = new List<MouseBatteryInfo>();

            // 同一只鼠标的 USB 有线 (088D:062E) 与 2.4G 接收器 (089D:062F) 可能同时被系统枚举。
            // 优先使用当前在线应答的 USB 有线通道；它离线时再试 2.4G 通道。
            MouseBatteryInfo wired = QueryTransport(WiredVid, WiredPid, "USB 有线", false);
            if (wired != null)
            {
                result.Add(wired);
                return result;
            }

            MouseBatteryInfo wireless = QueryTransport(WirelessVid, WirelessPid, "2.4G 无线", true);
            if (wireless != null) result.Add(wireless);
            return result;
        }

        private MouseBatteryInfo QueryTransport(int vid, int pid, string transport, bool isDongle)
        {
            try
            {
                List<HidDeviceDescriptor> eps = HidTransport.Enumerate(vid, pid);
                if (eps == null || eps.Count == 0) return null;

                HidDeviceDescriptor target = null;
                for (int i = 0; i < eps.Count; i++)
                {
                    HidDeviceDescriptor ep = eps[i];
                    if (ep == null) continue;
                    // 精确四元组隔离：VID + PID + UsagePage/Usage + Input/Output 报告长度 33。
                    // 注意该集合的 Usage 恰好是 0x0000（不能用 0 值做真假判断）。
                    if (ep.UsagePage == TargetUsagePage && ep.Usage == TargetUsage &&
                        ep.InputReportLength == ReportLength && ep.OutputReportLength == ReportLength)
                    {
                        target = ep;
                        break;
                    }
                }
                if (target == null) return null;

                IntPtr handle = HidTransport.Open(target.DevicePath);
                if (!HidTransport.IsValidHandle(handle)) return null;
                try
                {
                    HidTransport.DrainReports(handle, ReportLength, 3);
                    byte[] tx = BuildDeviceInfoQuery();

                    for (int attempt = 0; attempt < 3; attempt++)
                    {
                        if (!HidTransport.WriteReport(handle, tx, tx.Length, 300)) continue;
                        System.Threading.Thread.Sleep(35);

                        byte[] rx;
                        if (!HidTransport.ReadReport(handle, ReportLength, 800, out rx) || rx == null) continue;
                        if (rx.Length < 3) continue;

                        int status = (int)rx[2];
                        if (status == 1) { System.Threading.Thread.Sleep(300); continue; } // busy：等 300ms 重发
                        if (status == 3) { System.Threading.Thread.Sleep(100); continue; } // data error：等 100ms 重发
                        if (status == 2) return null; // offline：鼠标休眠/超出范围
                        if (status != 0) return null;

                        int battery;
                        int chargeState;
                        bool online;
                        if (!TryParseDeviceInfo(rx, out battery, out chargeState, out online)) continue;
                        if (!online) return null;

                        MouseBatteryInfo info = BuildDeviceInfo(vid, pid, transport, isDongle, target.DevicePath, battery, chargeState);
                        DriverStateStore.SaveBatteryState(info.DeviceId, battery, chargeState == 1, "AULA SC580PRO");
                        return info;
                    }
                }
                finally
                {
                    HidTransport.Close(handle);
                }
            }
            catch { }
            return null;
        }

        private static byte[] BuildDeviceInfoQuery()
        {
            // 33 字节报告：buf[0]=Report ID 0x00；buf[1]=cmd 0x30 GetDeviceInfo；
            // buf[2]=status 0；buf[3]=0x01 单包；buf[4]=data length 0；data 区全 0，校验和 0。
            byte[] tx = new byte[ReportLength];
            tx[0] = 0x00;
            tx[1] = 0x30;
            tx[2] = 0x00;
            tx[3] = 0x01;
            tx[4] = 0x00;
            return tx;
        }

        // 实机 RX 样本 (33B):
        // 00 30 00 01 0B 4D 31 33 38 01 16 11 AA 02 64 01 00 ... 00 22
        // data (从 buf[5] 起, 长 11): M138 | fw 0x1601 | sensor 0x11 | AA | state 0x02 | 100% | online 0x01
        // 尾字节 buf[32] = sum(buf[5..31]) & 0xFF = 0x22
        public static bool TryParseDeviceInfo(byte[] rx, out int batteryPercent, out int chargeState, out bool online)
        {
            batteryPercent = -1;
            chargeState = -1;
            online = false;
            if (rx == null || rx.Length < ReportLength) return false;
            if (rx[1] != 0x30) return false;       // 回包命令字节
            if (rx[2] != 0x00) return false;       // status 0 = OK
            if (rx[4] != 0x0B) return false;       // data length 11
            if (rx[5] != 0x4D || rx[6] != 0x31 || rx[7] != 0x33 || rx[8] != 0x38) return false; // "M138"

            int sum = 0;
            for (int i = 5; i <= 31; i++) sum += (int)rx[i];
            if ((sum & 0xFF) != (int)rx[32]) return false;

            int pct = (int)rx[14];
            if (pct < 0 || pct > 100) return false;
            batteryPercent = pct;
            chargeState = (int)rx[13];             // 0 电池 / 1 充电中 / 2 满电
            online = (rx[15] == 0x01);             // 在线标志
            return true;
        }

        private MouseBatteryInfo BuildDeviceInfo(int vid, int pid, string transport, bool isDongle, string devicePath, int batteryPercent, int chargeState)
        {
            MouseBatteryInfo info = new MouseBatteryInfo();
            info.DeviceId = string.Format("AULA:{0:X4}:{1:X4}", vid, pid);
            info.DriverId = this.DriverId;
            info.Brand = "AULA";
            info.Category = DeviceCategory.Mouse;
            info.DeviceName = "AULA SC580PRO";
            info.Transport = transport;
            info.HardwareFingerprint = string.Format("HID:{0:X4}:{1:X4}", vid, pid);
            info.HardwareId = devicePath;
            info.IsConnected = true;
            info.IsDonglePresent = isDongle;
            info.IsSleeping = false;
            info.BatteryPercent = batteryPercent;
            info.IsCharging = (chargeState == 1);
            info.IsChargingUnknown = false;
            info.LastUpdated = DateTime.Now;
            this.PopulateCapabilities(info);
            return info;
        }
    }
}
