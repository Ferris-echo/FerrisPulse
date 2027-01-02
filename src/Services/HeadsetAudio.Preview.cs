// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️
// 试听仅临时替换受管文件，不改主配置或用户 XML。保留当前游戏曲线和未编辑的端点。
using System;
using System.IO;

namespace RazerBatteryTray
{
    public static partial class HeadsetAudio
    {
        private static PreviewSession preview;

        internal sealed class PreviewSession
        {
            readonly string directory, path, original;
            string last;

            internal PreviewSession(string folder)
            {
                directory = folder;
                path = Path.Combine(folder, FileName);
                if (!File.Exists(path)) throw new IOException("请先保存一次 EQ 设置。");
                original = last = ReadConfig(path);
                if (!Managed(original))
                    throw new IOException("配置来源未知，未开始试听。");
            }

            internal void Check()
            {
                if (!File.Exists(path) || ReadConfig(path) != last)
                    throw new IOException("配置已被其他程序修改，已停止试听。");
            }

            internal void Write(Guid output, AudioCurve play, Guid input, AudioCurve mic, int noiseMode, bool compare)
            {
                Check();
                if (!IsLinked(directory)) throw new IOException("请先接入 Equalizer APO。");
                string next = original.Replace("\r\n","\n").Replace("\n","\r\n");
                if (play != null) next = ReplaceBand(next, output, play, 0, compare);
                if (mic != null) next = ReplaceBand(next, input, mic, noiseMode, false);
                if (next!=last) Atomic(path,next,last);
                last = next;
                // Verify exactly what reached the managed file, not just the dropdown.
                // This does not assert that a running capture stream has reloaded it.
                Check();
            }

            private static string ReplaceBand(string text, Guid id, AudioCurve curve, int noiseMode, bool compare)
            {
                string rule = "\r\n" + HeadsetProfile.Route(id) + "\r\nChannel: all\r\n";
                int index = text.IndexOf(rule, StringComparison.Ordinal);
                if (id == Guid.Empty || index < 0) throw new IOException("设备已变更或 EQ 尚未启用，请先保存设置。");
                int start = index + rule.Length;
                int end = text.IndexOf("Device: ", start, StringComparison.Ordinal);
                string body = curve.Render();
                // Keep attenuation during A/B so that bypassing a boosted curve cannot remove its headroom.
                if (compare) body = curve.Headroom || curve.Preamp < 0 ? body.Substring(0, body.IndexOf('\r')) + "\r\n" : "Preamp: 0 dB\r\n";
                return text.Substring(0,start) + HeadsetProfile.NoiseFilters(noiseMode) +
                    body + (end < 0 ? "" : text.Substring(end));
            }

            internal void Restore()
            {
                Check();
                if (original != last) Atomic(path,original,last);
                last = original;
            }
        }

        internal static void Listen(Guid output, AudioCurve play, Guid input, AudioCurve mic, int noiseMode, bool compare)
        {
            if (HardwareCommandBus.IsHardwareSandboxActive) throw new InvalidOperationException("测试环境禁止试听。");
            lock (Sync)
            {
                if (stopped) return;
                var session = preview ?? new PreviewSession(ConfigDirectory);
                session.Write(output,play,input,mic,noiseMode,compare);
                preview = session;
            }
        }

        internal static void CancelPreview()
        {
            lock (Sync)
            {
                if (preview == null) return;
                try { preview.Restore(); }
                catch (BusyConfig) { throw; }
                catch (IOException)
                {
                    // Relinquish ownership if another writer changed the file.
                    try { preview.Check(); } catch (BusyConfig) { throw; } catch (IOException) { preview = null; }
                    throw;
                }
                preview = null;
            }
        }
    }
}
