// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️
// 只读检查所选端点和已写入的设备规则，不能据此断言实时音频已加载。
using System;
using System.IO;
using Microsoft.Win32;

namespace RazerBatteryTray
{
    internal static class ApoDiagnostics
    {
        internal static bool IsVoiceClarity(string selection)
        {
            return !String.IsNullOrEmpty(selection) &&
                selection.IndexOf("#VocaEffectPack&",StringComparison.OrdinalIgnoreCase)>=0;
        }

        internal static string Binding(Guid id, bool capture)
        {
            return ReadBinding(id,capture,false);
        }

        internal static string ReadBinding(Guid id, bool capture, bool checkPack)
        {
            if (id == Guid.Empty) return "未选择";
            try
            {
                string path = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\" +
                    (capture ? "Capture" : "Render") + "\\" + id.ToString("B");
                using (var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var device = root.OpenSubKey(path))
                {
                    if (device == null || !Object.Equals(device.GetValue("DeviceState"), 1)) return "设备离线";
                    using (var fx = device.OpenSubKey("FxProperties"))
                    {
                        if (fx == null) return "未绑定";
                        if (Object.Equals(fx.GetValue("{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},5"), 1))
                            return "音频增强已关闭";
                        if (capture && checkPack && IsVoiceClarity(fx.GetValue("{9e6136e0-57ab-4949-b57a-3627be142855},100") as string))
                            return "Voice Clarity";
                        foreach (int slot in new int[] { 1, 2, 5, 6, 7, 13, 14, 15 })
                        {
                            object value = fx.GetValue("{d04e05a6-594b-4fb6-a80d-01af5eed7d1d}," + slot);
                            foreach (string token in value as string[] ?? new string[] { value as string })
                            {
                                Guid clsid;
                                if (!Guid.TryParse(token, out clsid)) continue;
                                using (var server = root.OpenSubKey(@"SOFTWARE\Classes\CLSID\" + clsid.ToString("B") + @"\InprocServer32"))
                                {
                                    if (server == null) continue;
                                    string dll = (server.GetValue("") as string ?? "").Trim('"');
                                    if (String.Equals(Path.GetFileName(dll), "EqualizerAPO.dll", StringComparison.OrdinalIgnoreCase))
                                        return File.Exists(dll) ? "已绑定" : "组件缺失";
                                }
                            }
                        }
                    }
                }
                return "未检测到绑定";
            }
            catch (UnauthorizedAccessException) { return "权限不足"; }
            catch (System.Security.SecurityException) { return "权限不足"; }
            catch (IOException) { return "无法读取"; }
            catch (ArgumentException) { return "无法识别"; }
        }

        internal static int IncludeCount(string[] lines)
        {
            int count=0;
            foreach (string line in lines)
                if (System.Text.RegularExpressions.Regex.IsMatch(line,@"^\s*Include\s*:\s*FerrisPulse\.txt\s*$",System.Text.RegularExpressions.RegexOptions.IgnoreCase)) count++;
            return count;
        }

        internal static string ExtraEffects(string[] lines)
        {
            bool sample=false, other=false;
            string gain="";
            foreach (string item in lines)
            {
                string line=item.Trim();
                if (line.StartsWith("#") || line.Length==0) continue;
                int colon=line.IndexOf(':');
                if (colon<0) continue;
                string name=line.Substring(0,colon).Trim().ToLowerInvariant();
                string value=line.Substring(colon+1).Trim();
                if (name=="include") {
                    if (String.Equals(value,"example.txt",StringComparison.OrdinalIgnoreCase)) sample=true;
                    else if (!String.Equals(value,HeadsetAudio.FileName,StringComparison.OrdinalIgnoreCase)) other=true;
                }
                if (name=="preamp") gain=value;
                if (name=="filter" || name.StartsWith("filter ") || name=="graphiceq" || name=="convolution") other=true;
            }
            string text=sample ? "example.txt" : "";
            if (gain!="") text+=(text=="" ? "" : " + ")+"前级 "+gain;
            return text!="" ? text : other ? "还有其他音效指令" : "";
        }

        internal static string CurveState(string[] lines, Guid output, Guid input)
        {
            if (lines.Length==0 || lines[0]!=HeadsetAudio.Marker) return "来源不明";
            if (lines.Length==1) return "已旁路";
            if (!Matches(lines,output,input)) return "设备不匹配";
            bool inDevice=false,eq=false;
            foreach (string line in lines)
            {
                if (line.StartsWith("Device:",StringComparison.OrdinalIgnoreCase))
                {
                    if (inDevice && !eq) return "曲线缺失";
                    inDevice=true;
                    eq=false;
                }
                if (line.StartsWith("GraphicEQ:",StringComparison.OrdinalIgnoreCase))
                {
                    if (!inDevice || eq) return "曲线重复或错位";
                    try { AudioCurve.Parse(line); }
                    catch (FormatException) { return "曲线格式错误"; }
                    eq=true;
                }
            }
            return eq ? "已匹配" : "曲线缺失";
        }

        internal static bool Matches(string[] lines, Guid output, Guid input)
        {
            if (lines.Length == 0 || lines[0] != HeadsetAudio.Marker) return false;
            bool play = false, record = false;
            foreach (string line in lines)
            {
                if (!line.StartsWith("Device:", StringComparison.OrdinalIgnoreCase)) continue;
                if (!play && output != Guid.Empty && line == HeadsetProfile.Route(output)) play = true;
                else if ((play || output == Guid.Empty) && !record && input != Guid.Empty && line == HeadsetProfile.Route(input)) record = true;
                else return false;
            }
            return (play || record) && play == (output != Guid.Empty) && record == (input != Guid.Empty);
        }
    }
}
