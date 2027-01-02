// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️
// Only the pinned mono VST2 from werman v1.22 is allowed. No profile-supplied paths.
using System;
using System.IO;
using System.Security.Cryptography;
using Microsoft.Win32;

namespace RazerBatteryTray
{
    internal static class RnNoise
    {
        internal const int Mode=7; // 4..6 were old presets.
        internal const string FileName="FerrisPulse_RNNoise_mono_1_22.dll";
        private const string Digest="02A4717D1D1B5140A7B1ED4D64D2FBED4AF8838249F6777DB5DF183511928CB6";
        internal static string Destination()
        {
            if (!Environment.Is64BitProcess) throw new InvalidOperationException("RNNoise 需要 64 位程序。");
            string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"EqualizerAPO");
            string installed=Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\EqualizerAPO","InstallPath",null) as string;
            if (String.IsNullOrEmpty(installed) || !String.Equals(root,installed.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("RNNoise 需要默认目录的 64 位 Equalizer APO。");
            return Path.Combine(root,"VSTPlugins",FileName);
        }

        internal static bool IsPlugin(Stream stream)
        {
            using (var hash=SHA256.Create())
                return stream.Length==5076480 && BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","")==Digest;
        }

        internal static string VerifiedPath()
        {
            string path=Destination();
            if (!File.Exists(path)) throw new FileNotFoundException("未安装 RNNoise v1.22，请查看说明或关闭降噪。");
            using (var stream=File.OpenRead(path))
            {
                if (!IsPlugin(stream))
                    throw new InvalidDataException("RNNoise 文件校验失败，未加载。");
            }
            return path;
        }

        internal static bool Available()
        {
            try { VerifiedPath(); return true; }
            catch (Exception) { return false; }
        }

        internal static string Directive()
        {
            VerifiedPath();
            return "VSTPlugin: Library "+FileName+"\r\n";
        }
    }
}
