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
        public AudioCurve CustomPlayback, CustomRecording, CustomPlayback2, CustomRecording2;
        public bool Enabled, Automatic;
        // Old profile IDs 1..6 are retired. Never opt users into a plugin on upgrade.
        private int noiseMode;
        public int NoiseMode
        {
            get { return noiseMode; }
            set { noiseMode=value==RnNoise.Mode ? RnNoise.Mode : 0; }
        }
        internal static readonly string[] NoiseNames = { "关闭", "AI · RNNoise" };
        internal static int NoiseIndex(int mode) { return mode==RnNoise.Mode ? 1 : 0; }
        internal static string NoiseFilters(int mode)
        {
            return mode==RnNoise.Mode ? RnNoise.Directive() : "";
        }
        public string Rules = "";
        // Keep legacy names and indices so existing game rules keep their original sound.
        public static readonly string[] Presets = { "平直", "音乐", "电影", "FPS", "人声", "均衡", "竞技", "低音", "自定义", "EPOS 平直", "EPOS 音乐", "EPOS 电影", "电竞" };
        public static readonly string[] Styles = { "原声", "均衡", "流行", "影院", "电竞", "人声", "重低音", "柔和", "自定义 1", "自定义 2" };
        internal static readonly int[] StyleIds = { 9,5,10,11,12,4,7,13,8,14 };

        internal static AudioCurve BuiltIn(int index)
        {
            if (index == 13) return new AudioCurve { Gains = new double[] { -3,-2,-1,0,1,0,-1,-3,-4,-4 } };
            return index >= 9 ? EposPresets.Load(false)[index-9].Curve : AudioCurve.Preset(index);
        }

        internal static string DisplayRules(string rules)
        {
            return Regex.Replace(rules ?? "", @"(?im)(=[ \t]*)EPOS[ \t]+(平直|音乐|电影)[ \t]*(?=\r?$)",delegate(Match m) {
                return m.Groups[1].Value + (m.Groups[2].Value=="平直" ? "原声" : m.Groups[2].Value=="音乐" ? "流行" : "影院");
            });
        }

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
                int modern = Array.IndexOf(Styles,parts[1].Trim().Replace("自定义1","自定义 1").Replace("自定义2","自定义 2"));
                if (modern >= 0) index=StyleIds[modern];
                if (index < 0) throw new FormatException("规则支持 " + String.Join("、", Styles));
                if ((index == 8 && CustomPlayback == null) || (index == 14 && CustomPlayback2 == null))
                    throw new FormatException("请先在耳机页设置对应的自定义音效。");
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
                s.Append(Route(Output)).Append("\r\nChannel: all\r\n");
                AudioCurve curve = index < 0 ? Playback : index == 8 ? CustomPlayback :
                    index == 14 ? CustomPlayback2 : BuiltIn(index);
                if (curve == null) throw new FormatException("请先在耳机 EQ 页存为自定义。");
                s.Append(curve.Render());
            }
            if (Input != Guid.Empty)
            {
                s.Append(Route(Input)).Append("\r\nChannel: all\r\n");
                s.Append(NoiseFilters(NoiseMode));
                s.Append(Recording.Render());
            }
            return s.ToString();
        }

        // Equalizer APO matches complete words. The Windows endpoint token includes braces.
        internal static string Route(Guid id)
        {
            return "Device: " + id.ToString("B") + "; " + id.ToString("D");
        }
    }

    public static partial class HeadsetAudio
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
                if (p.CustomPlayback != null) p.CustomPlayback.Render();
                if (p.CustomRecording != null) p.CustomRecording.Render();
                if (p.CustomPlayback2 != null) p.CustomPlayback2.Render();
                if (p.CustomRecording2 != null) p.CustomRecording2.Render();
                p.SelectPreset(null);
                return p;
            }
        }

        internal sealed class BusyConfig : IOException
        {
            internal BusyConfig(string path, IOException cause)
                : base(Path.GetFileName(path)+" 暂被占用，请关闭其他配置编辑器后重试。",cause) { }
        }

        // Only retry Windows sharing/lock violations. Re-read the expected content
        // before replacing a file, including after a temporary lock is released.
        private static T FileAccessRetry<T>(string path, Func<T> action)
        {
            for (int attempt=0;;attempt++)
            {
                try { return action(); }
                catch (IOException ex)
                {
                    int code=System.Runtime.InteropServices.Marshal.GetHRForException(ex) & 65535;
                    if (code!=32 && code!=33) throw;
                    if (attempt==3) throw new BusyConfig(path,ex);
                    Thread.Sleep(12 << attempt);
                }
            }
        }

        private static string ReadConfig(string path)
        {
            return FileAccessRetry(path,delegate {
                using (var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read | FileShare.Delete))
                using (var reader=new StreamReader(stream,Encoding.UTF8,true)) return reader.ReadToEnd();
            });
        }

        private static bool Managed(string text)
        {
            return text.StartsWith(Marker+"\r\n",StringComparison.Ordinal) ||
                text.StartsWith(Marker+"\n",StringComparison.Ordinal);
        }

        private static void Atomic(string path, string text, string expected=null, bool createOnly=false)
        {
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, text, new UTF8Encoding(false));
                FileAccessRetry(path,delegate {
                    if (expected!=null && (!File.Exists(path) || File.ReadAllText(path)!=expected))
                        throw new IOException("配置内容已变化，已保留外部修改。请重新打开音效页。");
                    if (!createOnly && (expected!=null || File.Exists(path))) File.Replace(temp,path,null);
                    else File.Move(temp,path);
                    return true;
                });
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        // Only a single active Include is valid. Do not silently double the gain.
        public static bool IsLinked(string directory)
        {
            string path = Path.Combine(directory, "config.txt");
            if (!File.Exists(path)) return false;
            return ApoDiagnostics.IncludeCount(ReadConfig(path).Split('\n')) == 1;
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
                if (!Managed(ReadConfig(owned)))
                    throw new IOException("FerrisPulse.txt 缺少管理标记，已保留原文件。");
            }
            else WriteManaged(directory, Marker + "\r\n");
            string backup = path + ".before-FerrisPulse." + DateTime.Now.ToString("yyyyMMddHHmmssfff") + ".bak";
            File.Copy(path, backup, false);
            string prefix = text.StartsWith("\uFEFF", StringComparison.Ordinal) ? "\uFEFF" : "";
            Atomic(path, prefix + "Include: FerrisPulse.txt\r\nDevice: all\r\nChannel: all\r\n" + text.Substring(prefix.Length), text.Substring(prefix.Length));
        }

        public static void LinkInstalled()
        {
            if (HardwareCommandBus.IsHardwareSandboxActive) throw new InvalidOperationException("测试环境禁止应用。");
            lock (Sync) Link(ConfigDirectory);
        }

        internal static void WriteManaged(string directory, string text)
        {
            string path = Path.Combine(directory, FileName);
            string existing=null;
            if (File.Exists(path))
            {
                existing = ReadConfig(path);
                if (!Managed(existing))
                    throw new IOException("同名文件来自其他配置，已保留原文件。");
                if (existing == text) return;
            }
            Atomic(path, text, existing, existing==null);
        }

        public static string Apply(HeadsetProfile profile)
        {
            if (HardwareCommandBus.IsHardwareSandboxActive) throw new InvalidOperationException("测试环境禁止应用。");
            profile.SelectPreset(null);
            string text = profile.Render(-1);
            string directory = ConfigDirectory;
            lock (Sync)
            {
                if (preview != null) preview.Check();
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
                preview = null;
                if (ReadConfig(Path.Combine(directory,FileName))!=text)
                    throw new IOException("音效配置与写入值不一致，请检查其他编辑器。");
                if (!IsLinked(directory)) return "已生成音效配置。请在「诊断」页点击「备份并接入」。";
                return profile.Enabled ? "已写入 EQ 配置。请确认设备选择器已启用目标端点。" : "已关闭当前 EQ，其他配置保留。";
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
                        if (stopped || preview != null || active != p || index == lastIndex) return;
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
                try { CancelPreview(); }
                catch (Exception ex) { LastError = ex.Message; return; }
                if (lastIndex < 0 || active == null) return;
                try { WriteManaged(ConfigDirectory, active.Render(-1)); }
                catch (Exception ex) { LastError = ex.Message; }
            }
        }
    }
}
