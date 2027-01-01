// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️
// 单个播放/录音端点对，独立用户配置。仅在用户要求接入时备份并添加一次主配置引用。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using System.Xml.Serialization;
using Microsoft.Win32;

namespace RazerBatteryTray
{
    public sealed class HeadsetProfile
    {
        public Guid Output, Input;
        public AudioCurve Playback = new AudioCurve(), Recording = new AudioCurve();
        public bool HighPass, Enabled, Automatic;
        public string Rules = "";
        public static readonly string[] Presets = { "平直", "音乐", "电影", "FPS", "人声" };

        public int SelectPreset(HashSet<string> running)
        {
            int winner = -1;
            foreach (string line in (Rules ?? "").Split('\n'))
            {
                if (String.IsNullOrWhiteSpace(line)) continue;
                string[] parts = line.Split('=');
                if (parts.Length != 2 || !Regex.IsMatch(parts[0].Trim(), @"^[\w .+-]{1,100}$"))
                    throw new FormatException("游戏规则格式示例：cs2.exe = FPS");
                string name = Regex.Replace(parts[0].Trim(), @"\.exe$", "", RegexOptions.IgnoreCase);
                int index = Array.FindIndex(Presets, delegate(string s) {
                    return String.Equals(s, parts[1].Trim(), StringComparison.OrdinalIgnoreCase);
                });
                if (index < 0) throw new FormatException("规则只支持平直、音乐、电影、FPS、人声。");
                if (winner < 0 && running != null && running.Contains(name)) winner = index;
            }
            return winner;
        }

        public string Render(int index)
        {
            StringBuilder s = new StringBuilder(HeadsetAudio.Marker + "\r\n");
            if (!Enabled) return s.ToString();
            if (Output == Guid.Empty && Input == Guid.Empty) throw new FormatException("请指定至少一个音频端点。");
            if (Output != Guid.Empty)
            {
                s.Append("Device: ").Append(Output.ToString("D")).Append("\r\nChannel: all\r\n");
                s.Append(index < 0 ? Playback.Render() : AudioCurve.Preset(index).Render());
            }
            if (Input != Guid.Empty)
            {
                s.Append("Device: ").Append(Input.ToString("D")).Append("\r\nChannel: all\r\n");
                if (HighPass) s.Append("Filter: ON HP Fc 80 Hz\r\n");
                s.Append(Recording.Render());
            }
            return s.ToString();
        }
    }

    public static class HeadsetAudio
    {
        public const string Marker = "# FerrisPulse managed EQ v1";
        public const string FileName = "FerrisPulse.txt";
        private static readonly string ProfilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FerrisPulse", "headset.xml");
        private static readonly object Sync = new object();
        private static volatile HeadsetProfile active;
        private static int lastIndex = -1, busy;
        private static long nextCheck;
        private static volatile bool loaded, stopped;
        public static string LastError { get; private set; }
        public static bool HasProfile { get { return File.Exists(ProfilePath); } }
        public static string ConfigDirectory
        {
            get
            {
                using (RegistryKey key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\EqualizerAPO"))
                {
                    string path = key == null ? null : key.GetValue("ConfigPath") as string;
                    if (!String.IsNullOrWhiteSpace(path) && Path.IsPathRooted(path)) return path;
                }
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "EqualizerAPO", "config");
            }
        }

        public static HeadsetProfile Load()
        {
            if (!File.Exists(ProfilePath)) return new HeadsetProfile();
            XmlReaderSettings settings = new XmlReaderSettings {
                DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 262144
            };
            using (XmlReader r = XmlReader.Create(ProfilePath, settings))
            {
                HeadsetProfile p = (HeadsetProfile)new XmlSerializer(typeof(HeadsetProfile)).Deserialize(r);
                p.Playback.Render();
                p.Recording.Render();
                p.SelectPreset(null);
                return p;
            }
        }

        private static void Atomic(string path, string text)
        {
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, text, new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        // Only a single active Include is valid. Do not silently double the gain.
        public static bool IsLinked(string directory)
        {
            string path = Path.Combine(directory, "config.txt");
            if (!File.Exists(path)) return false;
            int count = 0;
            foreach (string line in File.ReadLines(path))
                if (Regex.IsMatch(line, @"^\s*Include\s*:\s*FerrisPulse\.txt\s*$", RegexOptions.IgnoreCase)) count++;
            return count == 1;
        }

        // Explicit one-time opt-in only. Preserve every original byte, including BOMs and comments.
        internal static void Link(string directory)
        {
            string path = Path.Combine(directory, "config.txt");
            if (!File.Exists(path)) throw new IOException("未找到 Equalizer APO 主配置。请先安装并选择设备。");
            if (IsLinked(directory)) return;
            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length > 1048576 || Array.IndexOf(bytes, (byte)0) >= 0)
                throw new IOException("主配置过大或编码不兼容，请手动添加引用。");
            string text = new UTF8Encoding(false, true).GetString(bytes);
            if (text.IndexOf(FileName, StringComparison.OrdinalIgnoreCase) >= 0)
                throw new IOException("主配置已有同名引用，请在配置编辑器确认只启用一次。");
            string owned = Path.Combine(directory, FileName);
            if (File.Exists(owned))
            {
                if (!File.ReadAllText(owned).StartsWith(Marker + "\r\n", StringComparison.Ordinal))
                    throw new IOException("FerrisPulse.txt 已被其他配置占用。");
            }
            else WriteManaged(directory, Marker + "\r\n");
            string backup = path + ".before-FerrisPulse." + DateTime.Now.ToString("yyyyMMddHHmmssfff") + ".bak";
            File.Copy(path, backup, false);
            string prefix = text.StartsWith("\uFEFF", StringComparison.Ordinal) ? "\uFEFF" : "";
            Atomic(path, prefix + "Include: FerrisPulse.txt\r\nDevice: all\r\nChannel: all\r\n" + text.Substring(prefix.Length));
        }

        public static void LinkInstalled()
        {
            if (HardwareCommandBus.IsHardwareSandboxActive) throw new InvalidOperationException("测试环境禁止应用。");
            lock (Sync) Link(ConfigDirectory);
        }

        internal static void WriteManaged(string directory, string text)
        {
            string path = Path.Combine(directory, FileName);
            if (File.Exists(path))
            {
                string existing = File.ReadAllText(path);
                if (!existing.StartsWith(Marker + "\r\n", StringComparison.Ordinal))
                    throw new IOException("同名文件不属于 FerrisPulse，已保留原文件。");
                if (existing == text) return;
            }
            Atomic(path, text);
        }

        public static string Apply(HeadsetProfile profile)
        {
            if (HardwareCommandBus.IsHardwareSandboxActive) throw new InvalidOperationException("测试环境禁止应用。");
            profile.SelectPreset(null);
            string text = profile.Render(-1);
            string directory = ConfigDirectory;
            lock (Sync)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ProfilePath));
                StringBuilder xml = new StringBuilder();
                using (XmlWriter w = XmlWriter.Create(xml, new XmlWriterSettings { OmitXmlDeclaration = true }))
                    new XmlSerializer(typeof(HeadsetProfile)).Serialize(w, profile);
                Atomic(ProfilePath, xml.ToString());
                active = profile;
                lastIndex = -1;
                loaded = true;
                LastError = null;
                if (!File.Exists(Path.Combine(directory, "config.txt")))
                    return "预设已保存在本机。尚未检测到 Equalizer APO，系统音效未更新。";
                if (!profile.Enabled && !File.Exists(Path.Combine(directory, FileName)))
                    return "本机预设已保存，EQ 未启用。";
                WriteManaged(directory, text);
                if (!IsLinked(directory)) return "已生成 FerrisPulse.txt。请在「配置说明」页点击「备份并接入 Equalizer APO」。";
                return profile.Enabled ? "已写入 EQ 配置。请确认设备选择器已启用目标端点。" : "已关闭 FerrisPulse EQ，其他配置保留。";
            }
        }

        // Called by the existing game monitor. No process enumeration unless explicitly enabled.
        public static void Tick()
        {
            if (HardwareCommandBus.IsHardwareSandboxActive || stopped || DateTime.UtcNow.Ticks < nextCheck) return;
            nextCheck = DateTime.UtcNow.AddSeconds(3).Ticks;
            if (loaded && (active == null || !active.Enabled || !active.Automatic || active.Output == Guid.Empty)) return;
            if (Interlocked.Exchange(ref busy, 1) != 0) return;
            ThreadPool.QueueUserWorkItem(delegate {
                try
                {
                    HeadsetProfile p;
                    lock (Sync)
                    {
                        if (!loaded) { loaded = true; active = Load(); lastIndex = -2; }
                        p = active;
                        if (stopped || p == null || !p.Enabled || !p.Automatic || p.Output == Guid.Empty) return;
                    }
                    HashSet<string> running = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (Process proc in Process.GetProcesses())
                    {
                        using (proc)
                        {
                            try { running.Add(proc.ProcessName); }
                            catch (InvalidOperationException) { }
                            catch (System.ComponentModel.Win32Exception) { }
                        }
                    }
                    int index = p.SelectPreset(running);
                    lock (Sync)
                    {
                        if (stopped || active != p || index == lastIndex) return;
                        string directory = ConfigDirectory;
                        if (!IsLinked(directory)) return;
                        WriteManaged(directory, p.Render(index));
                        lastIndex = index;
                        LastError = null;
                    }
                }
                catch (Exception ex) { LastError = ex.Message; }
                finally { Interlocked.Exchange(ref busy, 0); }
            });
        }

        public static void Stop()
        {
            lock (Sync)
            {
                stopped = true;
                if (lastIndex < 0 || active == null) return;
                try { WriteManaged(ConfigDirectory, active.Render(-1)); }
                catch (Exception ex) { LastError = ex.Message; }
            }
        }
    }
}
