// ⚠️ AI 维护准则 (AI MAINTENANCE DIRECTIVE - DO NOT REMOVE) ⚠️
// 可选的 Equalizer APO 安装入口。仅在用户确认后下载，校验通过后交给交互式安装向导。
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Windows.Forms;

namespace RazerBatteryTray
{
    public sealed partial class HeadsetAudioForm
    {
        private const string ApoSource = "https://sourceforge.net/projects/equalizerapo/files/1.4.2/";
        private const string Package = "EqualizerAPO-x64-1.4.2.exe";
        private const string Digest = "7403BE7427BBE1936A40DDED082829B6E217FC4F5990FEE5CBA501F0AE055AFA";
        private ModernButton setupAction;
        private WebClient download;

        private static string ApoInstallPath()
        {
            using (var root = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine,
                Environment.Is64BitOperatingSystem ? Microsoft.Win32.RegistryView.Registry64 : Microsoft.Win32.RegistryView.Registry32))
            using (var key = root.OpenSubKey(@"SOFTWARE\EqualizerAPO"))
            {
                string path = key == null ? null : key.GetValue("InstallPath") as string;
                if (!String.IsNullOrWhiteSpace(path) && Path.IsPathRooted(path)) return Path.GetFullPath(path);
            }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"EqualizerAPO");
        }

        internal static ProcessStartInfo SelectorStartInfo(string directory)
        {
            string exe = Path.Combine(directory, "DeviceSelector.exe");
            if (!File.Exists(exe)) throw new FileNotFoundException("未找到 DeviceSelector.exe，请检查 Equalizer APO 安装目录。");
            // Qt looks up the bundled plugins relative to the selector's working directory.
            var start = new ProcessStartInfo(exe) { WorkingDirectory = directory, UseShellExecute = true };
            string plugins = Path.Combine(directory, "qt", "platforms");
            if (Directory.Exists(Path.Combine(directory, "qt")))
            {
                if (!File.Exists(Path.Combine(plugins, "qwindows.dll")))
                    throw new FileNotFoundException(@"设备选择器缺少 qt\platforms\qwindows.dll，请修复 Equalizer APO 安装。");
                start.Arguments = "-platformpluginpath \"" + plugins + "\"";
            }
            return start;
        }

        private void RefreshSetup()
        {
            bool previous = installed, configured = linked;
            UpdateConnection();
            if (previous != installed || configured != linked) notice.Text = ConnectionText(false);
        }

        private static bool VerifiedPackage(Stream file)
        {
            using (var sha = SHA256.Create())
                return file.Length == 11980366 && BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "") == Digest;
        }

        private void InstallApo()
        {
            string arch = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITEW6432") ??
                          Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE");
            if (!String.Equals(arch, "AMD64", StringComparison.OrdinalIgnoreCase))
            {
                notice.Text = "请从左侧官方项目页选择适合此系统的安装包。";
                return;
            }
            if (MessageBox.Show(this, "从 SourceForge 官方项目页下载 Equalizer APO 1.4.2 x64（约 12 MB）并打开安装向导？\r\n\r\n安装需要管理员权限。请选择需要 EQ 的设备，音频可能短暂中断。安装后请按提示重启。",
                "安装 Equalizer APO", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes || installed || IsDisposed) return;

            string dir = Path.Combine(Path.GetTempPath(), "FerrisPulse-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(dir, Package);
            Directory.CreateDirectory(dir);
            var client = new WebClient();
            download = client;
            setupAction.Enabled = false;
            setupAction.Text = "正在下载…";
            notice.Text = "正在从 SourceForge 下载，关闭窗口可取消。";
            client.DownloadFileCompleted += delegate(object sender, System.ComponentModel.AsyncCompletedEventArgs e)
            {
                bool launched = false;
                try
                {
                    if (IsDisposed || Disposing || e.Cancelled) return;
                    if (e.Error != null) { notice.Text = "下载失败，请重试或从官方项目页手动安装。"; return; }
                    using (var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                    {
                        if (!VerifiedPackage(file)) { notice.Text = "安装包校验失败，已阻止运行。请从官方项目页下载。"; return; }
                        if (installed) return;
                        var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, WorkingDirectory = dir });
                        launched = true;
                        if (process != null)
                        {
                            process.Exited += delegate { CleanPackage(path); process.Dispose(); };
                            process.EnableRaisingEvents = true;
                        }
                        notice.Text = "请在安装向导中选择设备，完成后返回接入配置。";
                    }
                }
                catch (System.ComponentModel.Win32Exception ex)
                {
                    notice.Text = ex.NativeErrorCode == 1223 ? "已取消安装。" : "无法打开安装向导，请从官方项目页手动安装。";
                }
                catch (Exception ex) { notice.Text = ex.Message; }
                finally
                {
                    if (!launched) CleanPackage(path);
                    download = null;
                    client.Dispose();
                    if (!IsDisposed && !Disposing) RefreshSetup();
                }
            };
            try
            {
                if (ServicePointManager.SecurityProtocol != 0)
                    ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
                client.Headers[HttpRequestHeader.UserAgent] = "FerrisPulse";
                client.DownloadFileAsync(new Uri("https://downloads.sourceforge.net/project/equalizerapo/1.4.2/" + Package), path);
            }
            catch
            {
                download = null;
                client.Dispose();
                CleanPackage(path);
                UpdateConnection();
                throw;
            }
        }

        private static void CleanPackage(string path)
        {
            try { File.Delete(path); Directory.Delete(Path.GetDirectoryName(path)); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
