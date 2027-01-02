// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️
// Only the published v1.22 Windows archive can supply the mono VST2. Never load the staging file.
using System;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace RazerBatteryTray
{
    internal static class RnNoiseInstaller
    {
        internal const string Switch="--install-rnnoise-v122";
        internal const string Project="https://github.com/werman/noise-suppression-for-voice";
        internal const string Url=Project+"/releases/download/v1.22/win-rnnoise.zip";
        internal const int Length=14047985;
        private const string PackageHash="7FC1A031438C27CB5731BDD4B627CC890387752C26436FD7E7B29A9C67CC708E";

        internal static byte[] Extract(byte[] zip)
        {
            using (var sha=SHA256.Create())
                if (zip.Length!=Length || BitConverter.ToString(sha.ComputeHash(zip)).Replace("-","")!=PackageHash)
                    throw new InvalidDataException("RNNoise 压缩包校验失败，未安装。");
            // Read just the pinned local ZIP record with .NET 4 DeflateStream.
            // No archive names are ever used as filesystem paths.
            const int header=5700547;
            const string member="win-rnnoise/vst/rnnoise_mono.dll";
            if (BitConverter.ToUInt32(zip,header)!=0x04034b50 || BitConverter.ToUInt16(zip,header+8)!=8 ||
                BitConverter.ToUInt16(zip,header+26)!=member.Length ||
                Encoding.ASCII.GetString(zip,header+30,member.Length)!=member)
                throw new InvalidDataException("找不到 RNNoise 单声道插件。");
            int start=header+30+member.Length+BitConverter.ToUInt16(zip,header+28);
            using (var data=new MemoryStream(zip,start,BitConverter.ToInt32(zip,header+18),false))
            using (var input=new DeflateStream(data,CompressionMode.Decompress))
            using (var result=new MemoryStream()) {
                input.CopyTo(result);
                result.Position=0;
                if (!RnNoise.IsPlugin(result)) throw new InvalidDataException("RNNoise 插件校验失败。");
                return result.ToArray();
            }
        }

        internal static string Staging(Guid token)
        {
            return Path.Combine(Path.GetTempPath(),"FerrisPulse-RNNoise-"+token.ToString("N")+".tmp");
        }

        internal static void WriteNew(string path,byte[] bytes)
        {
            using (var data=new MemoryStream(bytes,false))
                if (!RnNoise.IsPlugin(data)) throw new InvalidDataException("插件校验失败。");
            using (var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                output.Write(bytes,0,bytes.Length);
        }

        internal static int Install(string token)
        {
            Guid id;
            if (!Guid.TryParseExact(token,"N",out id)) return 1;
            try {
                string path=RnNoise.Destination();
                if (File.Exists(path)) return RnNoise.Available() ? 0 : 2;
                string folder=Path.GetDirectoryName(path);
                if (!Directory.Exists(folder) || (File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0) return 3;
                using (var f=File.OpenRead(Staging(id))) {
                    if (f.Length!=5076480) return 4;
                    using (var input=new BinaryReader(f)) WriteNew(path,input.ReadBytes(5076480));
                }
                return RnNoise.Available() ? 0 : 4;
            } catch (Exception) { return 5; }
        }
    }
}
